using RageMounts.Core.Graphics;

namespace RageMounts.Mounting;

/// <summary>
/// The models of people, animals and vehicles that are about. They're read on other threads and handed to the graphics card a
/// little each frame, so one turning up while playing isn't noticed, and are kept for a while in case another is wanted.
/// </summary>
internal sealed class ModelShelf( RageGameMount mount )
{
	sealed class Item
	{
		public Task<Model> Coming;
		public Model Made;
		/// <summary>The simple one to show in its place from further away, for vehicles that have one.</summary>
		public Model Far;
		public double Used;
	}

	/// <summary>How many to keep that nothing needs right now, and how many to read at once.</summary>
	const int Spare = 14, AtOnce = 2;

	readonly Dictionary<string, Item> items = new( StringComparer.OrdinalIgnoreCase );
	int reading;

	/// <summary>How many it has or is getting.</summary>
	public int Count => items.Count;
	public int Reading => reading;
	public void Clear() => items.Clear();
	public static string PathOf( RageGameMount mount, string name ) => $"{mount.Ident}/cast/{name}.vmdl";

	/// <summary>The name to ask for a horse by that isn't saddled.</summary>
	public static string With( string horse, Tack tack ) => tack == Tack.Saddle ? horse : $"{horse}@{tack.ToString().ToLowerInvariant()}";

	/// <summary>What the game calls a model, without what <see cref="With"/> puts after it.</summary>
	public static string NameOf( string name ) => name.Split( '@' )[0];

	ModelAsset Find( string name )
	{
		var plain = NameOf( name );
		var asset = mount.Models.GetValueOrDefault( plain ) ?? mount.FindExtra( plain );
		return asset is null || plain.Length == name.Length ? asset : asset with { Tack = name.EndsWith( "harness" ) ? Tack.Harness : Tack.Bare };
	}

	/// <summary>A model that's ready, or null. Doesn't go and get it.</summary>
	public Model Ready( string name )
	{
		if ( !items.TryGetValue( name, out var item ) || item.Made is null ) return null;
		item.Used = RealTime.Now;
		return item.Made;
	}

	/// <summary>Whether it was asked for and there turned out to be nothing to show.</summary>
	public bool Failed( string name ) => items.TryGetValue( name, out var item ) && item.Made is null && item.Coming is { IsCompleted: true };

	/// <summary>What stands in for a vehicle that <see cref="Fetch"/> got, further away, or null.</summary>
	public Model Distant( string name ) => items.GetValueOrDefault( name )?.Far;

	/// <summary>Gets a model by its name in the game, or null if there isn't one. Main thread only.</summary>
	public Task<Model> Fetch( string name )
	{
		if ( !items.TryGetValue( name, out var item ) )
		{
			if ( Find( name ) is not { } asset ) return Task.FromResult<Model>( null );
			items[name] = item = new Item();
			item.Coming = Make( asset, name, item );
		}
		item.Used = RealTime.Now;
		return item.Coming;
	}

	async Task<Model> Make( ModelAsset asset, string name, Item item )
	{
		while ( reading >= AtOnce ) await GameTask.DelayRealtime( 15 );
		reading++;
		try
		{
			var before = mount.Shortages;
			var (ready, distant) = await GameTask.RunInThreadAsync( () => mount.Try( asset.Name, () =>
			{
				var made = RageModelLoader.Prepare( mount, asset, PathOf( mount, name ), null );
				var far = made is { IsVehicle: true } ? made.Distant() : null;
				if ( made is { IsVehicle: true } ) made.Best();
				return (made?.Send(), far?.Send());
			} ) );
			if ( ready is null )
			{
				// There may be room for it the next time somebody asks
				if ( mount.Shortages != before && items.GetValueOrDefault( name ) == item ) items.Remove( name );
				return null;
			}
			foreach ( var step in ready.BuildSlowly() )
			{
				if ( step is null ) { await GameTask.DelayRealtime( 1 ); continue; }
				item.Made = step;
			}
			if ( distant is not null ) { await GameTask.DelayRealtime( 1 ); item.Far = distant.Build(); }
			mount.Forget( asset );
			Tidy();
			return item.Made;
		}
		finally { reading--; }
	}

	/// <summary>Lets go of the ones that were asked for longest ago. Anything still showing one keeps it.</summary>
	public void Tidy()
	{
		var (idle, keep) = mount.LowMemory ? (5, 0) : (45, Spare);
		foreach ( var (name, item) in items.Where( x => x.Value.Made is not null && RealTime.Now - x.Value.Used > idle ).OrderByDescending( x => x.Value.Used ).Skip( keep ).ToArray() ) items.Remove( name );
	}
}
