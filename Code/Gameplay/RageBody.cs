using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Something from one of the games that's out in the world. It only says which game and which model, and puts the rest
/// together when it turns up: menus and saves don't have to load anything that way, and one being spawned doesn't stop the
/// game while its model is read.
/// </summary>
public abstract class RageBody : Rung5
{
	/// <summary>The mount it's from, "gtaiv" or "rdr1".</summary>
	[Property] public string Mount { get; set; }
	/// <summary>What its game calls it.</summary>
	[Property] public string Named { get; set; }

	internal RageGameMount Source { get; private set; }
	internal SkinnedModelRenderer Renderer { get; private set; }
	internal RageRig Rig { get; private set; }
	/// <summary>Whether it's all there.</summary>
	internal bool Ready { get; private set; }

	/// <summary>The model to ask the <see cref="ModelShelf"/> for.</summary>
	private protected virtual string Wanted => Named;
	/// <summary>What's drawn can be an object of its own, for what isn't placed by its middle.</summary>
	private protected virtual bool Apart => false;

	protected override void OnStart() => _ = Come();

	/// <summary>Nobody waits for it, so nobody else would say what went wrong.</summary>
	async Task Come()
	{
		try { await Arrive(); }
		catch ( Exception e ) when ( e is not TaskCanceledException )
		{
			Log.Warning( e, $"'{Named}' of '{Mount}' couldn't be put together: {e.Message}" );
			if ( this.IsValid() && !Ready ) GameObject.Destroy();
		}
	}

	async Task Arrive()
	{
		if ( await Sandbox.Mounting.Directory.Mount( Mount ) is not RageGameMount { IsMounted: true } source || !await source.PrepareAsync() )
		{
			Log.Warning( $"'{Mount}' isn't installed, so '{Named}' can't be shown" );
			return;
		}
		if ( !this.IsValid() ) return;
		Source = source;
		var model = await source.Shelf.Fetch( Wanted );
		if ( !this.IsValid() ) return;
		var rig = RageRig.For( model )?.Instance();
		if ( model is not { IsError: false } || rig is null )
		{
			source.Warn( $"'{Named}' couldn't be loaded, so it's gone again" );
			GameObject.Destroy();
			return;
		}
		if ( !await Learn( model, rig ) || !this.IsValid() ) return;
		Rig = rig;
		Renderer = (Apart ? Part( "Body" ) : GameObject).AddComponent<SkinnedModelRenderer>( false );
		Mark( Renderer );
		Renderer.UseAnimGraph = false;
		Renderer.Model = model;
		Assemble( model );
		Renderer.Enabled = true;
		Ready = true;
		Shown();
	}

	/// <summary>Reads whatever else it needs, before anything is put together. False if it's no use without.</summary>
	private protected virtual Task<bool> Learn( Model model, RageRig rig ) => Task.FromResult( true );

	/// <summary>Adds everything else it's made of. <see cref="Renderer"/> and <see cref="Rig"/> are there by now.</summary>
	private protected abstract void Assemble( Model model );

	/// <summary>Called once it can be seen.</summary>
	private protected virtual void Shown() { }

	/// <summary>An object that's only here while playing, and isn't saved or sent to anyone.</summary>
	private protected GameObject Part( string name, GameObject under = null )
	{
		var part = new GameObject( under ?? GameObject, true, name );
		part.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		return part;
	}

	private protected T Add<T>() where T : Component, new()
	{
		var made = GameObject.AddComponent<T>( false );
		Mark( made );
		return made;
	}

	static void Mark( Component component ) => component.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;

	/// <summary>Whether there's anything to stand on here. The maps bring in their ground as someone gets near it.</summary>
	private protected bool Solid => RageWorld.Current is not { } world || !world.IsValid() || world.IsSolidAt( WorldPosition );

	/// <summary>The player at this PC, if it's them in a seat.</summary>
	private protected static PlayerController Local( BaseChair chair ) => chair.IsValid() && chair.GetOccupant() is { IsProxy: false } player && player.IsValid() ? player : null;
}
