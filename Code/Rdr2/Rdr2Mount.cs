using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Driving;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Io;
using RageMounts.Core.Weapons;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Rdr2;

/// <summary>
/// Red Dead Redemption 2: Arthur, John and everyone else, what they fight with and the cutscenes, from the user's own install.
/// Its map is in Rdr2World.cs.
/// </summary>
public sealed partial class Rdr2Mount : MountRung
{
	const int AppId = 1174180;
	const string Executable = "RDR2.exe";

	public override string Ident => "rdr2";
	public override string Title => "Red Dead Redemption 2";
	public override long? SteamAppId => AppId;
	internal override RageGame Game => RageGame.Rdr2;
	internal override RageAxes Axes => RageAxes.ZUp;
	internal override string[] DefaultCharacters => ["player_zero", "player_three"];

	Rpf8Keys keys;
	Rpf8Store store;
	/// <summary>The archives of sounds, each only opened once something in it is wanted.</summary>
	Rpf8Store sounds;
	/// <summary>Which file each model and texture is in, for all that share one with others.</summary>
	readonly Dictionary<uint, uint> places = [];

	protected override void Initialize( InitializeContext context )
	{
		var files = context.GetFileSystem( AppId );
		IsInstalled = files is { IsValid: true } && files.FileExists( Executable ) && files.FileExists( "packs_1.rpf" );
		Storage = IsInstalled ? new MountStorage( files, "" ) : null;
	}

	protected override Task Mount( MountContext context )
	{
		var times = new LoadTimes();
		keys = times.Measure( "keys", Unlock );
		if ( keys is null ) return Task.CompletedTask;
		(store, sounds) = (new( Storage, keys ), new( Storage, keys ));
		foreach ( var (path, rank) in Archives() ) times.Measure( "archives", () => Try( path, () => { store.Add( path, rank, Matters ); return true; } ) );
		foreach ( var problem in store.Problems.Take( 6 ) ) Warn( problem );

		times.Measure( "lists", () => { ReadPlaces( 0 ); ReadPeople(); ReadWeapons(); return true; } );
		Cutscenes.AddRange( Scenes8.All.Where( x => store.Has( $"cutscene@{x}", "yas" ) ) );
		Register( context );

		int Count( AssetKind kind ) => Models.Values.Count( x => x.Kind == kind );
		Say( $"{store.Archives} archives with {store.Count} files, {Weapons.Count} weapons, {Count( AssetKind.Character )} characters, {Cutscenes.Count} cutscenes. Nothing was copied from the game" );
		Say( $"v42 mounted in {times}" );
		IsMounted = Models.Count > 0;
		if ( !IsMounted ) Warn( "no models were found" );
		return Task.CompletedTask;
	}

	Rpf8Keys Unlock()
	{
		byte[] main = null;
		using ( var exe = Storage.Open( Executable ) ) main = Try( Executable, () => ExecutableKey.Rdr2.Find( exe ) );
		if ( main is null ) { Warn( $"the archive key wasn't found in {Executable}, so nothing in this game can be read. An update may have moved it" ); return null; }
		if ( Rpf8Locked.Data.Length == 0 ) { Warn( "the file with this game's other keys isn't here. Run Install RAGE again while you're online" ); return null; }
		return Try( "the other keys", () => new Rpf8Keys( main, Convert.FromBase64String( Rpf8Locked.Data ) ) );
	}

	/// <summary>Every archive on disk that has something for this, and how much its files count for. Updates win over what they update. Nothing that's only for playing online is among them.</summary>
	IEnumerable<(string Path, int Rank)> Archives()
	{
		foreach ( var name in new[] { "common_0", "data_0", "anim_0", "packs_0", "packs_1", "textures_0", "textures_1", "hd_0" } ) if ( Storage.FileExists( $"{name}.rpf" ) ) yield return ($"{name}.rpf", 10);
		foreach ( var name in new[] { "dlc_content_extra", "opt001" } ) if ( $"x64/dlcpacks/{name}/dlc.rpf" is var path && Storage.FileExists( path ) ) yield return (path, 20);
		if ( Storage.FileExists( "appdata0_update.rpf" ) ) yield return ("appdata0_update.rpf", 30);
		for ( var i = 1; i <= 9; i++ ) if ( Storage.FileExists( $"update_{i}.rpf" ) ) yield return ($"update_{i}.rpf", 30 + i);
		for ( var i = 1; i <= 40; i++ ) if ( $"x64/dlcpacks/patchpack{i:000}/dlc.rpf" is var path && Storage.FileExists( path ) ) yield return (path, 50 + i);
	}

	static readonly HashSet<uint> american = [.. new[] { "x64/data/lang/american_rel", "data/lang/american_rel" }.Select( RageHash.Of )];
	static readonly byte texts = Rpf8Archive.KindOf( "yldb" );
	static readonly HashSet<byte> kinds = [.. new[] { "ydd", "ydr", "yft", "ytd", "ycd", "yad", "yas", "yed", "ymt", "ymf", "yldb", "gfx" }.Select( x => Rpf8Archive.KindOf( x ) ), 0xFF];
	/// <summary>Which files are of any use here. There are half a million others: the map, how animals decide what to do, and every text in twelve more languages.</summary>
	static bool Matters( uint archive, byte kind ) => kinds.Contains( kind ) && (kind != texts || american.Contains( archive ));

	/// <summary>Takes in the lists that every archive has of what's in its files. The game goes by these too.</summary>
	/// <param name="from">How many of them have been read.</param>
	void ReadPlaces( int from )
	{
		var lists = store.Every( RageHash.Of( "_manifest" ), "ymf" );
		var read = new Dictionary<uint, uint>[lists.Count];
		SideBySide( lists.Count - from, i => Try( lists[from + i].Name, () => { Outfits8.ReadPlaces( lists[from + i].Read(), read[from + i] = [] ); return true; } ) );
		// Those of updates come last
		lock ( places ) foreach ( var some in read ) if ( some is not null ) foreach ( var (name, file) in some ) places[name] = file;
	}

	/// <summary>The files one of the game's textures can be in, the finest first.</summary>
	IEnumerable<RageFile> TexturesOf( uint name, bool includeFine = true )
	{
		// Many have another version of themselves in a file of its own
		if ( includeFine && store.Find( RageHash.Then( name, "+hi" ), "ytd" ) is { } fine ) yield return fine;
		uint place;
		lock ( places ) places.TryGetValue( name, out place );
		if ( store.Find( place, "ytd" ) is { } shared ) yield return shared;
		if ( store.Find( name, "ytd" ) is { } own ) yield return own;
	}

	/// <summary>What there is to fight with. Each is a few models: the gun and what's on it.</summary>
	void ReadWeapons()
	{
		if ( store.Find( RedWeapons.List, "ymt" ) is not { } list ) { Warn( "its list of weapons wasn't found" ); return; }
		foreach ( var spec in Try( "its list of weapons", () => RedWeapons.Read( list.Read(), x => GunFile( x ) is not null ).ToList(), [] ) )
		{
			Weapons[spec.Model] = spec;
			// Most of its textures are ones that others like it have too
			var family = RedWeapons.FamilyOf( spec.Model );
			var shared = new[] { $"{family}+hi", family, spec.Gun ? null : "small_melee", spec.Gun ? null : "large_melee", "weapon_shared", spec.Carry == Carry.Long ? "weapon_large" : "weapon_small", spec.Carry == Carry.Long ? "weapon_small" : "weapon_large" }
				.Where( x => x is not null ).Select( x => store.Find( x, "ytd" ) ).OfType<RageFile>().ToArray();
			Models[spec.Model] = Gun( spec.Model ) with { Shared = shared, Attached = [.. spec.Attached.Select( x => (x.Bone, Gun( x.Model )) )] };
		}
	}
	RageFile GunFile( string model ) => store.Find( model, "ydr" ) ?? store.Find( model, "yft" );
	ModelAsset Gun( string model ) => new( AssetKind.Weapon, model, GunFile( model ), store.Find( model, "ytd" ), null );

	/// <summary>Some of the pictures in a file. They're all for the screen, so none has anything smaller than itself in it.</summary>
	IEnumerable<RageTexture> PicturesOf( string file, Func<string, bool> which ) => store.Find( file, "ytd" ) is { } found && Decode( found ) is { } all ? all.Values.Where( x => which( x.Name ) ) : [];
	internal override LetterSheet ReadLetters() => store.Find( "font_lib_efigs", "gfx" ) is { } file ? Try( "its letters", () => LetterSheet.Open( OutlineFont.Open( file.Read(), RedDial.Letters ) ) ) : null;
	internal override RageTexture ReadIcon( string weapon )
	{
		var type = weapon is null ? null : Weapons.GetValueOrDefault( weapon )?.Type;
		if ( weapon is not null && type is null ) return null;
		var drawing = RedDial.Drawing( type );
		return PicturesOf( RedDial.Drawings, x => x == drawing ).FirstOrDefault();
	}
	/// <summary>The parts of its wheel, and all there is of the cores. Pictures in different files have the same name, so theirs start with the file.</summary>
	internal override List<RageTexture> ReadDial()
	{
		var all = new List<RageTexture>();
		foreach ( var file in RedDial.Files )
			foreach ( var picture in PicturesOf( file, _ => true ) )
			{
				if ( file != RedDial.File ) picture.Name = $"{file}/{picture.Name}";
				if ( RedDial.Drawn( picture.Name ) is not null ) all.Add( picture );
			}
		ReadHonor( all );
		return all;
	}

	void ReadHonor( List<RageTexture> all )
	{
		var found = new HashSet<string>();
		string[] dictionaries = ["hud_honor", "honor", "hud_honor_meter", "rpg_honor", "hud_toasts", "hud_textures", "generic_textures", "menu_textures", "honor_positive", "honor_negative"];
		foreach ( var name in dictionaries )
		{
			if ( found.Contains( RedDial.HonorUp ) && found.Contains( RedDial.HonorDown ) ) break;
			if ( store.Find( name, "ytd" ) is not { } file ) continue;
			Try( file.Name, () =>
			{
				using var resource = file.OpenResource();
				foreach ( var picture in ListTextures( file, resource, copy: false ).Values )
				{
					if ( picture.Width < 8 || picture.Height < 8 || picture.Width > picture.Height * 2 || picture.Height > picture.Width * 2 ) continue;
					var key = RedDial.HonorPart( picture.Name );
					if ( key is null && name is "hud_honor" or "honor" or "rpg_honor" ) key = RedDial.HonorPart( $"honor_{picture.Name}" );
					if ( key is null || found.Contains( key ) ) continue;
					var icon = picture.Lend( resource.Slice( picture.Pointer, picture.Size, "honor icon" ) );
					icon.Name = key;
					all.Add( icon );
					found.Add( key );
				}
				return true;
			} );
		}
		SayOnce( found.Count == 0 ? "No honor icons found in the mounted HUD dictionaries. Using the sign fallback." : $"Mounted honor icons: {string.Join( ", ", found )}" );
	}
	internal override List<RageTexture> ReadMarks() => [.. PicturesOf( RedDial.CrossFile, x => x == RedDial.Cross )];

	/// <summary>The file with a model that people have on them.</summary>
	RageFile DrawableOf( uint name )
	{
		uint place;
		lock ( places ) places.TryGetValue( name, out place );
		return store.Find( place, "ydd" ) ?? store.Find( name, "ydd" );
	}

	protected override void Shutdown()
	{
		base.Shutdown();
		store?.Clear();
		sounds?.Clear();
		(store, sounds, keys) = (null, null, null);
		lock ( places ) places.Clear();
		lock ( said ) { said.Clear(); cries = null; }
		CloseMap();
		Forget();
	}
}
