using System.Runtime.CompilerServices;
using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;
using RageMounts.Mounting;

namespace RageMounts.Rdr2;

public sealed partial class Rdr2Mount
{
	/// <summary>What the game says about one of its people.</summary>
	/// <param name="Body">The bones they have.</param>
	/// <param name="Face">Which set of rules moves their face.</param>
	/// <param name="Voice">Whose voice they have.</param>
	sealed record Person( string Name, uint Body, uint Face, uint Voice, string Kind );

	/// <summary>By the hash of what they're called.</summary>
	readonly Dictionary<uint, Person> people = [];
	/// <summary>What the two leads have on unless a scene says otherwise. Everybody else has the first there is.</summary>
	static readonly Dictionary<string, uint> usual = new( StringComparer.OrdinalIgnoreCase ) { ["player_zero"] = RageHash.Of( "meta_outfit_cool_weather" ), ["player_three"] = RageHash.Of( "meta_outfit_gunslinger" ) };

	void ReadPeople()
	{
		// The first is what an update has
		if ( (store.Find( "x64/packs/base/data/metapeds", "ymt" ) ?? store.Find( "packs/base/data/metapeds", "ymt" )) is not { } file ) { Warn( "the list of people wasn't found" ); return; }
		Try( file.Name, () =>
		{
			foreach ( var one in new PsoFile( file.Read() ).Root.Items( "InitDatas" ) )
				if ( one.Text( "Name" ) is { Length: > 0 } name ) people[RageHash.Of( name )] = new( name.ToLowerInvariant(), one.Hashed( "0x93124ebd" ), one.Hashed( "ExpressionSetName" ), one.Hashed( "PedVoiceGroup" ), one.Text( "Pedtype" ) ?? "" );
			return true;
		} );
		foreach ( var person in people.Values )
			if ( !person.Name.StartsWith( "mp_" ) && !person.Name.Contains( "_mp_" ) && AssetOf( person ) is { } asset ) Models[person.Name] = asset;
	}

	ModelAsset AssetOf( Person person )
	{
		if ( store.Find( person.Body, "yft" ) is not { } body || store.Find( person.Name, "ymt" ) is not { } clothes ) return null;
		return new( AssetKind.Character, person.Name, clothes, null, body ) { Tame = person.Name.StartsWith( "a_c_" ) };
	}

	internal override ModelAsset FindActor( CutsceneDescription scene, string name )
	{
		if ( Models.GetValueOrDefault( name ) is { } known ) return known;
		var hash = name.StartsWith( "0x" ) ? Convert.ToUInt32( name[2..], 16 ) : RageHash.Of( name );
		if ( people.GetValueOrDefault( hash ) is { } person ) return AssetOf( person );
		var file = store.Find( hash, "yft" ) ?? store.Find( hash, "ydr" );
		return file is null ? null : new( AssetKind.Character, name, file, store.Find( hash, "ytd" ), null ) { Prop = true };
	}

	// ---- What they're dyed with

	readonly object dyeLock = new();
	Dictionary<uint, RageTexture> palettes;
	HashSet<uint> dyed, listed;

	/// <summary>One of the pictures of colours, which are all in one file with sixty megabytes of other things. They're a megabyte together, so they stay.</summary>
	RageTexture PaletteOf( string name )
	{
		lock ( dyeLock )
		{
			if ( palettes is null )
			{
				palettes = [];
				if ( store.Find( "textures/graphics", "ytd" ) is { } file )
					Try( file.Name, () => file.Take( r =>
					{
						foreach ( var one in TextureReader.ReadDictionary( r, Game, null, copy: false ).Values )
							if ( one.Name.Contains( "_tint_", StringComparison.OrdinalIgnoreCase ) && one.Size <= 1 << 18 )
								palettes[RageHash.Of( one.Name )] = new() { Name = one.Name, Width = one.Width, Height = one.Height, Mips = 1, Format = one.Format, Size = one.Width * one.Height * 4, Data = r.Slice( one.Pointer, one.Width * one.Height * 4, "palette" ).ToArray() };
						return true;
					} ) );
				if ( palettes.Count == 0 ) Warn( "the colours of hair and clothes weren't found, so some will look odd" );
			}
			if ( palettes.TryGetValue( HashOf( name ), out var known ) ) return known;
			// What wood comes in is a file of its own
			RageTexture found = null;
			foreach ( var file in name is null ? [] : TexturesOf( HashOf( name ) ) )
				if ( found is null ) Try( file.Name, () => file.Take( r =>
				{
					found = TextureReader.ReadDictionary( r, Game, null, copy: false ).Values.Where( x => RageHash.Of( x.Name ) == HashOf( name ) && (x.Format is RageTextureFormat.Rgba8 or RageTextureFormat.Bgra8) && x.Size <= 1 << 18 ).Select( x => new RageTexture()
						{ Name = x.Name, Width = x.Width, Height = x.Height, Mips = 1, Format = x.Format, Size = x.Width * x.Height * 4, Data = r.Slice( x.Pointer, x.Width * x.Height * 4, "palette" ).ToArray() } ).FirstOrDefault();
					return true;
				} ) );
			return palettes[HashOf( name )] = found;
		}
	}

	static uint HashOf( string name ) => name.StartsWith( "0x", StringComparison.Ordinal ) && uint.TryParse( name.AsSpan( 2 ), System.Globalization.NumberStyles.HexNumber, null, out var hash ) ? hash : RageHash.Of( name );

	/// <summary>Whether the game dyes a texture. Null for one it doesn't say that of, which is what horses have.</summary>
	bool? IsDyed( uint texture )
	{
		lock ( dyeLock )
		{
			if ( dyed is null )
			{
				(dyed, listed) = ([], []);
				if ( (store.Find( "x64/packs/base/data/metapeds/assets_albedo", "ymt" ) ?? store.Find( "packs/base/data/metapeds/assets_albedo", "ymt" )) is { } file )
					(dyed, listed) = Try( file.Name, () => Outfits8.ReadDyed( file.Read() ), (dyed, listed) );
			}
			return dyed.Contains( texture ) ? true : listed.Contains( texture ) ? false : null;
		}
	}

	/// <summary>What textures have become once dyed, for as long as those are around themselves.</summary>
	readonly ConditionalWeakTable<RageTexture, Dictionary<(uint, (byte, byte, byte)), PreparedTexture>> made = new();

	/// <summary>How dark steel is once it has been blued, which every gun is until somebody pays for something else.</summary>
	PreparedTexture steel;

	internal override PreparedTexture Dyed( RageMaterial material, RageModel model, IReadOnlyList<RageFile> dictionaries )
	{
		if ( material.Palette == Shaders8.Steel ) return steel ??= new( new RageTexture { Name = "steel", Width = 4, Height = 4, Mips = 1, Format = RageTextureFormat.Rgba8, Size = 64, Data = [.. Enumerable.Repeat( new byte[] { 93, 93, 98, 255 }, 16 ).SelectMany( x => x )] } );
		if ( material.Rows is not { } rows || PaletteOf( material.Palette ) is not { } palette ) return null;
		return Look( material.Diffuse, model, dictionaries, ( grey, pixels ) =>
		{
			var known = made.GetOrCreateValue( grey );
			lock ( known )
			{
				if ( known.TryGetValue( (HashOf( material.Palette ), rows), out var before ) ) return before;
				// Nothing says of a horse's whether they are, but it shows
				var result = IsDyed( RageHash.Of( grey.Name ) ) ?? Palettes8.IsMask( grey, pixels ) ? Palettes8.Dye( grey, pixels, palette, palette.Data, rows ) : null;
				return known[(HashOf( material.Palette ), rows)] = result is null ? null : new( result );
			}
		} );
	}

	void Forget() { lock ( dyeLock ) (palettes, dyed, listed, rules, steel) = (null, null, null, null, null); people.Clear(); }

	// ---- What they have on

	readonly Dictionary<string, List<Outfit8>> outfits = new( StringComparer.OrdinalIgnoreCase );

	Outfit8 OutfitOf( ModelAsset asset, uint wanted, uint face = 0 )
	{
		List<Outfit8> all;
		lock ( outfits )
			if ( !outfits.TryGetValue( asset.Name, out all ) ) outfits[asset.Name] = all = Try( asset.File.Name, () => Outfits8.Read( asset.File.Read() ), [] );
		Outfit8 By( uint name ) => name == 0 ? null : all.Find( x => x.Name == name );
		return Face8.Finish( asset.Name, By( wanted ) ?? By( usual.GetValueOrDefault( asset.Name ) ) ?? all.FirstOrDefault( x => x.Pieces.Length > 0 ), face );
	}

	/// <summary>Puts somebody together from everything they have on, with their head and hands among it.</summary>
	internal override PreparedModel ReadBody( ModelAsset asset, string path, bool forScene, CutsceneActor actor )
	{
		var body = Try( asset.Skeleton.Name, () => asset.Skeleton.Take( r => DrawableReader.ReadFragment( r, Game, asset.Name ) ) )?.Skeleton;
		if ( body is null || OutfitOf( asset, actor?.Wears ?? 0, actor?.Face ?? 0 ) is not { } outfit ) return null;

		// Each piece is a file of its own and so is nearly every texture, which is a hundred of them. They're read several at once.
		var parts = new RageModel[outfit.Pieces.Length];
		SideBySide( parts.Length, i =>
		{
			var piece = outfit.Pieces[i];
			if ( DrawableOf( piece.Drawable ) is { } file )
				parts[i] = Try( file.Name, () => file.Take( r => DrawableReader.ReadDictionary( r, Game, asset.Name, Warn, new HashSet<uint> { piece.Drawable } ).Select( x => x.Model ).FirstOrDefault() ) );
			else SayOnce( $"'{piece.Drawable:x8}' that '{asset.Name}' has on wasn't found" );
		} );
		var worn = Enumerable.Range( 0, parts.Length ).Where( i => parts[i] is { Lods.Count: > 0 } ).ToArray();
		if ( worn.Length == 0 ) return null;

		var wanted = new HashSet<uint>();
		foreach ( var i in worn )
		{
			var piece = outfit.Pieces[i];
			foreach ( var name in new[] { piece.Albedo, piece.Normal, Surface( piece.Material ) } ) wanted.Add( name );
			foreach ( var material in parts[i].Materials ) foreach ( var name in new[] { material.Diffuse, material.Normal, material.Specular } ) if ( name is not null ) wanted.Add( RageHash.Of( name ) );
		}
		wanted.Remove( 0 );
		var files = Load( wanted, out var names );
		foreach ( var i in worn ) Dress( parts[i], outfit.Pieces[i], names );

		RageModel[] pieces = [.. worn.Select( i => parts[i] )];
		var whole = PedParts8.Whole( body, pieces );
		var beard = worn.Where( i => Face8.IsBeard( outfit.Pieces[i] ) ).Select( i => parts[i] ).ToArray();
		if ( beard.Length > 0 )
			PedParts8.AttachBeard( whole, worn.Where( i => Face8.IsHead( asset.Name, outfit.Pieces[i] ) ).Select( i => parts[i] ).FirstOrDefault(), beard );
		var rules = Try( "what's worked out about bodies", () => RulesOf( asset, outfit, worn.Select( i => outfit.Pieces[i].Drawable ) ) );
		if ( rules is not null ) PedParts8.Settle( whole, pieces, rules );
		var skeleton = PedParts8.Fit( pieces, whole, RageModelLoader.MostBones );
		// All of them have to change at the same distance, or there'd be gaps between
		var most = forScene ? 1 : pieces.Max( x => x.Lods.Count );
		foreach ( var part in pieces ) while ( part.Lods.Count < most ) part.Lods.Add( part.Lods[^1] );
		var made = ModelFactory.Prepare( this, path, pieces, skeleton, files, Outline.None, forScene );
		if ( made is not null ) made.Expressions = rules;
		return made;
	}

	Rules8 rules;

	/// <summary>What works out the rest of somebody's body once they've been posed, and their face. Everybody needs their own.</summary>
	Expressions8 RulesOf( ModelAsset asset, Outfit8 outfit, IEnumerable<uint> worn )
	{
		lock ( dyeLock )
			if ( rules is null )
			{
				rules = new();
				// What it's really called isn't known
				if ( store.Find( 0x4858fe74, "" ) is { } sets ) Try( sets.Name, () => { rules.ReadSets( sets.Read() ); return true; } );
				else Warn( "the list of what's worked out about bodies wasn't found, so faces won't move and hats won't sit right" );
				if ( (store.Find( "x64/packs/base/data/metapeds/assets_drawable", "ymt" ) ?? store.Find( "packs/base/data/metapeds/assets_drawable", "ymt" )) is { } list ) Try( list.Name, () => { rules.ReadPieces( list.Read() ); return true; } );
			}
		return people.GetValueOrDefault( RageHash.Of( asset.Name ) ) is { } person ? rules.Of( person.Face, worn, outfit.Says, x => store.Find( x, "yed" ) ) : null;
	}

	/// <summary>The first of the textures that say how something shines, from what all of them together are called.</summary>
	static uint Surface( uint material ) => material == 0 ? 0 : RageHash.Then( material, "a" );

	/// <summary>Reads the files some textures are in, several at once.</summary>
	/// <param name="names">What each is really called, by the hash of that.</param>
	List<RageFile> Load( IReadOnlyCollection<uint> textures, out Dictionary<uint, string> names )
	{
		var files = new List<RageFile>();
		var known = new HashSet<string>();
		var rest = new List<RageFile>();
		foreach ( var one in textures )
		{
			var first = true;
			foreach ( var file in TexturesOf( one ) )
			{
				if ( known.Add( file.Source ) ) (first ? files : rest).Add( file );
				first = false;
			}
		}
		SideBySide( files.Count, i => TextureNames( files[i] ).Any() );
		names = [];
		foreach ( var file in files ) foreach ( var name in TextureNames( file ) ) names.TryAdd( RageHash.Of( name ), name );
		// The others are only for what those turn out not to have
		var found = names;
		if ( textures.Any( x => !found.ContainsKey( x ) ) )
			foreach ( var file in rest )
			{
				files.Add( file );
				foreach ( var name in TextureNames( file ) ) names.TryAdd( RageHash.Of( name ), name );
			}
		return files;
	}

	/// <summary>Gives a piece the textures an outfit has it in, in place of those it was made with.</summary>
	static void Dress( RageModel part, Piece8 piece, Dictionary<uint, string> names )
	{
		// Something can be painted in two ways. The outfit is about the first.
		var own = part.Materials.Select( x => x.Diffuse ).FirstOrDefault( x => x is not null );
		foreach ( var material in part.Materials )
		{
			if ( !string.Equals( material.Diffuse, own, StringComparison.OrdinalIgnoreCase ) && material.Diffuse is not null ) continue;
			if ( names.GetValueOrDefault( piece.Albedo ) is { } colour ) material.Diffuse = colour;
			if ( names.GetValueOrDefault( piece.Normal ) is { } bumps ) material.Normal = bumps;
			if ( names.GetValueOrDefault( Surface( piece.Material ) ) is { } surface ) material.Specular = surface;
			if ( piece.Palette != 0 ) (material.Palette, material.Rows) = ($"0x{piece.Palette:x8}", (piece.First, piece.Second, piece.Third));
		}
	}

	internal override void FindTextures( IReadOnlyList<RageModel> parts, List<RageFile> dictionaries )
	{
		var wanted = parts.SelectMany( x => x.Materials ).SelectMany( x => new[] { x.Diffuse, x.Normal, x.Specular, x.Tints, x.Over?.Colour, x.Over?.Bump, x.Over?.Surface, x.Over?.Mix } ).Where( x => x is not null && !parts.Any( p => p.Textures.ContainsKey( x ) && p.Textures[x].Width > 512 ) ).Select( RageHash.Of ).ToHashSet();
		dictionaries.InsertRange( 0, Load( wanted, out _ ) );
	}
}
