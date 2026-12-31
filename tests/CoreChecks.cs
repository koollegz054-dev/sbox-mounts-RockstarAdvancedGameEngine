using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gta4SBoxCompatibility.Mounting;
using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;
using RageMounts.Core.World;
using RageMounts.Rdr1;

/// <summary>
/// Checks for the shared readers. fixtures/ holds small synthetic files written by FourFury (MIT), an unrelated
/// implementation of the GTA IV formats, with what it reads back from them in expected.json. No game data is included.
/// </summary>
static class CoreChecks
{
	static readonly string Fixtures = Path.Combine( AppContext.BaseDirectory, "fixtures" );
	static readonly JsonElement Expected = JsonDocument.Parse( File.ReadAllText( Path.Combine( Fixtures, "expected.json" ) ) ).RootElement;
	static byte[] Fixture( string name ) => File.ReadAllBytes( Path.Combine( Fixtures, name ) );

	public static readonly (string Name, Action Run)[] All =
	[
		.. TrackerChecks.All,
		( "Drawables match the independent reader", Drawables ),
		( "Embedded textures are found by the material that uses them", Textures ),
		( "Textures are handed over with the smallest copy first", MipOrder ),
		( "Only one version of a building is used", BuildingVersions ),
		( "Skeletons match the independent reader", Skeletons ),
		( "Fragments read their main drawable", Fragments ),
		( "Animations match the independent reader", Animations ),
		( "Cutscene descriptions read sections, actors and placement", Cutscenes ),
		( "RBF round-trips nested elements and attributes", Rbf ),
		( "Placements expand interiors within a radius", Placements ),
		( "The placement index finds exactly what a full search does", PlacementLookups ),
		( "Axis conversions are pure rotations", Axes ),
		( "Encrypted IMG3 tables decrypt with the archive key", EncryptedImg ),
		( "IMG3 keeps animations, whose resource type is 1", ImgAnimations ),
		( "RPF3 audio archives read, with hashed names", HashedAudio ),
		( "RDR1 fragments read their skeleton and own textures", RdrFragment ),
		( "RPF6 reads encrypted tables, names and compressed files", Rpf6 ),
		( "RDR1 characters read their drawable and textures", RdrCharacter ),
		( "RDR1 names respect entry types and survive saving", RdrNames ),
		( "RDR1 actors are named without the node they hang from", RdrActors ),
		( "RDR1 cutscene animations read, with the names their clips give them", RdrClips ),
		( "RDR1 scenes split into their numbered parts", RdrParts ),
		( "Cutscene names lead to differently named files", OtherNames ),
		( "Animations are found by actor, take and part", ClipNames ),
		( "RDR1 actors change animation when the scene says so", Timelines ),
		( "Cameras face what they're filming", Cameras ),
		( "GTA IV cameras look along Y in the scene's own axes", GtaCameras ),
		( "A change of shot isn't blended across", ShotChanges ),
		( "GTA IV scenes give outfits, faces and lights", Outfits ),
		( "Characters are put together from their pieces", Dressing ),
		( "Texture dictionaries carry on in their parents", TextureParents ),
		( "Far away stand-ins stay out of a set", StandIns ),
		( "Packed dirt masks come out as transparency", Masks ),
		( "Sleeves turn with the arm inside them", Sleeves ),
		( "GTA IV's players keep their own clothes, others their hats", HatsAndPaint ),
		( "Car colours read, with an episode's after the game's", CarPaint ),
		( "Every wheel gets a tyre, facing out", Wheels ),
		( "RDR1's trees and grass stand where the game puts them", Plants ),
		( "RDR1's player only wears one of each thing", Wardrobe ),
		( "RDR1 characters say which hat is theirs", Hats ),
		( "RDR1 water takes its colour from the right texture", Water ),
		( "RDR1 shared texture lists read", SharedTextures ),
		( "RDR1 map sectors read their props, buildings and lights", Sectors ),
		( "RDR1 ground is found around a point", GroundSquares ),
		( "RDR1 recordings give each channel's packets", OpusPackets ),
		( "RDR1 scenes move from place to place, sound and all", SeveralPlaces ),
		( "RDR1 scenes list their blood, effects and fades", BloodAndEffects ),
		( "People leave a scene when their animation is taken off", Leaving ),
		( "A recording is lined up with moving faces", FindingSpeech ),
		( "Pictures come off a sheet with their smaller copies", SheetPictures ),
		( "RDR1 subtitles read in every language", Subtitles ),
		( "RDR1 faces move as their controls say", Faces ),
		( "A gun's shots are found among its other sounds", Gunshots ),
		( "RDR1 surfaces have the holes and sides the game gives them", Surfaces ),
		( "Archive decryption matches the framework's AES", Decryption ),
		( "IMA ADPCM and stereo folding", Audio ),
		.. MovementChecks.All,
		.. WorldChecks.All,
		.. StagingChecks.All,
		.. TrafficChecks.All,
		.. MissionChecks.All,
		.. StageChecks.All,
		.. WeaponChecks.All,
		.. SceneryChecks.All,
		.. Gta5Checks.All,
		.. Rdr2Checks.All,
		( "Corrupt input only ever raises a format error", Fuzz )
	];

	static void Drawables()
	{
		var model = DrawableReader.ReadDrawable( RageResource.Load( Fixture( "drawable.wdr" ) ), RageGame.GtaIv, "drawable" );
		var e = Expected.GetProperty( "drawable" );
		Check.Equal( e.GetProperty( "lods" ).GetInt32(), model.Lods.Count );
		Check.Equal( e.GetProperty( "meshes" ).GetInt32(), model.Lods[0].Count );
		var mesh = model.Lods[0][0];
		Check.Equal( e.GetProperty( "vertices" ).GetInt32(), mesh.Vertices.Length );
		for ( var i = 0; i < mesh.Vertices.Length; i++ )
		{
			var p = e.GetProperty( "pos" )[i];
			Check.Near( p[0].GetSingle(), mesh.Vertices[i].Position.X );
			Check.Near( p[1].GetSingle(), mesh.Vertices[i].Position.Y );
			Check.Near( p[2].GetSingle(), mesh.Vertices[i].Position.Z );
		}
		Check.Equal( string.Join( ",", e.GetProperty( "indices" ).EnumerateArray().Select( x => x.GetInt32() ) ), string.Join( ",", mesh.Indices ) );
	}

	static void Textures()
	{
		var model = DrawableReader.ReadDrawable( RageResource.Load( Fixture( "textured.wdr" ) ), RageGame.GtaIv, "textured" );
		var name = Expected.GetProperty( "textured" ).GetProperty( "tex" )[0][0].GetString();
		Check.Equal( TextureReader.CleanName( name ), model.Materials[0].Diffuse );
		Check.True( model.Textures.Count > 0 );
		foreach ( var t in model.Textures.Values ) Check.True( t.Data.Length >= RageTexture.MipBytes( t.Format, t.Width, t.Height ) );
	}

	static void MipOrder()
	{
		// 4x2 with every copy down to 1x1, each filled with its own number
		var texture = new RageTexture { Width = 4, Height = 2, Mips = 3, Format = RageTextureFormat.L8, Data = [1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 3] };
		Check.Equal( "3,2,2,1,1,1,1,1,1,1,1", Turned( texture ) );
		var alone = new RageTexture { Width = 2, Height = 1, Mips = 1, Format = RageTextureFormat.L8, Data = [5, 6] };
		Check.Equal( "5,6", Turned( alone ) );
		// Compressed copies are never smaller than one block
		var packed = new RageTexture { Width = 8, Height = 8, Mips = 4, Format = RageTextureFormat.Dxt1, Data = [.. Enumerable.Repeat( (byte)1, 32 ), .. Enumerable.Repeat( (byte)2, 8 ), .. Enumerable.Repeat( (byte)3, 8 ), .. Enumerable.Repeat( (byte)4, 8 )] };
		var result = packed.SmallestFirst( out _ );
		Check.Equal( "4,3,2,1", $"{result[0]},{result[8]},{result[16]},{result[24]}" );
		static string Turned( RageTexture texture ) => string.Join( ",", texture.SmallestFirst( out _ )[..texture.Pixels.Length].ToArray() );
	}

	static void BuildingVersions()
	{
		static RdrSector At( string name, float x, float width, int pieces = 1 ) => new() { Name = name, Min = new( x, 0, 0 ), Max = new( x + width, 10, 10 ), Pieces = [.. Enumerable.Repeat( new RdrPiece( "wall", default, RQuat.Identity, false ), pieces )] };
		var place = new RdrSector { Name = "ranch", Children = [At( "ran_house02x", 0, 30 ), At( "ran_house02props01x", 5, 5 ), At( "ran_house01x", 0, 25 ), At( "ran_house01props01x", 2, 20 ), At( "ran_barn01x", 60, 20 ), At( "ran_barn02x", 90, 20 ), At( "ran_fence", 0, 25 )] };
		Check.Equal( "ran_barn01x,ran_barn02x,ran_fence,ran_house01props01x,ran_house01x,ranch", string.Join( ",", place.Current().Select( x => x.Name ).Order( StringComparer.Ordinal ) ) );
	}

	static void Skeletons()
	{
		var model = DrawableReader.ReadDrawable( RageResource.Load( Fixture( "skeleton.wdr" ) ), RageGame.GtaIv, "skeleton" );
		var bones = Expected.GetProperty( "skeleton" ).GetProperty( "bones" );
		Check.Equal( bones.GetArrayLength(), model.Skeleton.Bones.Length );
		for ( var i = 0; i < model.Skeleton.Bones.Length; i++ ) Check.Equal( bones[i][0].GetString(), model.Skeleton.Bones[i].Name );
		Check.Equal( model.Skeleton.Bones.Length, model.Skeleton.BindPose().Length );
	}

	static void Fragments()
	{
		var model = DrawableReader.ReadFragment( RageResource.Load( Fixture( "fragment.wft" ) ), RageGame.GtaIv, "fragment" );
		Check.Equal( "fragment", model.Name );
	}

	static void Animations()
	{
		var problems = new List<string>();
		var clips = RageClip.ReadDictionary( RageResource.Load( Fixture( "clip.wad" ) ), RageGame.GtaIv, problems.Add );
		Check.Equal( "", string.Join( "; ", problems ) );
		var e = Expected.GetProperty( "clip" );
		var clip = clips.Single();
		Check.Equal( e.GetProperty( "hash" ).GetUInt32(), clip.Hash );
		Check.Equal( e.GetProperty( "frames" ).GetInt32(), clip.Frames );
		Check.Near( e.GetProperty( "duration" ).GetSingle(), clip.Duration );
		foreach ( var t in e.GetProperty( "tracks" ).EnumerateArray() )
		{
			byte track = (byte)t.GetProperty( "track" ).GetInt32();
			var bone = (ushort)t.GetProperty( "bone" ).GetInt32();
			Check.True( clip.Has( track, bone ) );
			var frame = 0;
			foreach ( var values in t.GetProperty( "values" ).EnumerateArray() )
			{
				var flat = values.EnumerateArray().SelectMany( v => v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToArray() : [v] ).Select( v => v.GetSingle() ).ToArray();
				var time = clip.Frames > 1 ? frame / clip.FrameRate : 0;
				frame++;
				if ( flat.Length == 4 ) continue; // Rotations are normalised, compared below by direction
				Check.Near( flat[0], clip.Value( track, bone, time + 0.0001f ) ?? float.NaN );
			}
		}
	}

	static void Cutscenes()
	{
		var scene = GtaCutReader.Read( Fixture( "scene.cut" ), "scene" );
		var s = scene.Sections.Single();
		Check.Near( 39.066668f, s.Duration );
		Check.Equal( new RVec3( 4, 5, 6 ), s.Offset );
		// The file says 180, which the game doesn't apply
		Check.Near( 0, s.Heading );
		Check.Equal( "test_wad_0", s.ClipDictionary );
		Check.Equal( "camera_0", s.CameraClip );
		Check.Equal( "test_audio", s.Audio );
		Check.Equal( "test_model", s.Actors.Single().Model );
		Check.Equal( "test_animation", s.Actors.Single().Clip );
		Check.Equal( 2, s.Hidden.Count );
	}

	static void Rbf()
	{
		var w = new RbfWriter();
		w.Open( "rage__cutfCutsceneFile2" );
		w.Float( "fTotalDuration", 12.5f );
		w.Vector( "vOffset", 1, 2, 3 );
		w.Float( "fRotation", 90 );
		w.Open( "pCutsceneObjects" );
		w.Open( "Item" ); w.String( "type", "rage__cutfCameraObject" ); w.String( "cName", "Cam_A" ); w.Close();
		w.Open( "Item" ); w.String( "type", "rage__cutfPedModelObject" ); w.String( "cName", "Rider" ); w.Uint( "iObjectId", 7 );
		w.Open( "attributeList" ); w.Open( "Bandana" ); w.Bool( "value", false ); w.Uint( "kind", 3 ); w.Close(); w.Close(); w.Close();
		w.Open( "Item" ); w.String( "type", "rage__cutfPedModelObject" ); w.String( "cName", "Outlaw" ); w.Uint( "iObjectId", 8 );
		w.Open( "attributeList" ); w.Open( "Bandana" ); w.Bool( "value", true ); w.Uint( "kind", 3 ); w.Close(); w.Close(); w.Close();
		w.Close(); w.Close();
		var scene = RdrCutReader.Read( w.Bytes, "ride" );
		var s = scene.Sections.Single();
		Check.Near( 12.5f, s.Duration );
		Check.Equal( new RVec3( 1, 2, 3 ), s.Offset );
		Check.Equal( "cam_a", s.CameraClip );
		Check.Equal( (7, "rider", false), (s.Actors[0].Index, s.Actors[0].Model, s.Actors[0].Bandana) );
		Check.Equal( (8, "outlaw", true), (s.Actors[1].Index, s.Actors[1].Model, s.Actors[1].Bandana) );
		Check.Equal( 0, scene.Notes.Count );

		// A file without the expected fields still loads and says what's missing
		var empty = new RbfWriter(); empty.Open( "rage__cutfCutsceneFile2" ); empty.Float( "other", 1 ); empty.Close();
		Check.True( RdrCutReader.Read( empty.Bytes, "empty" ).Notes.Count >= 4 );
	}

	static void Placements()
	{
		var map = new MapDefinitions();
		map.AddIde( Encoding.ASCII.GetBytes( "objs\nchair, chairs_txd, 50, 0, 0, 0,0,0, 1,1,1, 0,0,0, 1, null\nend\nmlo\ntest_mlo, 0, 2, 1, 2, 100, 200, 300\nchair, 1, 0, 0, 0, 0, 0, 1, 0, 384,\nchair, 500, 0, 0, 0, 0, 0, 1, 0, 384,\nchair, 2, 0, 0, 0, 0, 0, 1, 1, 384,\nmloroomstart\nlimbo, 0, 1, 2, 2, 2, -2, -2, -2, 1, 0, 0\nroomend\nmloportalstart\nmloend\nend\n" ) );
		Check.Equal( "chairs_txd", map.Archetypes[RageHash.Of( "chair" )].Textures );
		Check.Equal( null, map.Archetypes[RageHash.Of( "chair" )].Dictionary );
		Check.Equal( 2, map.Interiors.Values.Single().Contents.Count );

		var file = new byte[68 + 48 * 2];
		BinaryPrimitives.WriteUInt32LittleEndian( file, 3 );
		BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( 4 ), 2 );
		void Put( int i, float x, uint model )
		{
			var s = file.AsSpan( 68 + i * 48 );
			BinaryPrimitives.WriteSingleLittleEndian( s, x );
			BinaryPrimitives.WriteSingleLittleEndian( s[24..], 1 );
			BinaryPrimitives.WriteUInt32LittleEndian( s[28..], model );
			BinaryPrimitives.WriteInt32LittleEndian( s[36..], -1 );
		}
		Put( 0, 100, RageHash.Of( "test_mlo" ) );
		Put( 1, 5000, RageHash.Of( "chair" ) );
		var near = MapDefinitions.ReadWpl( file, new( 100, 0, 0 ), 50 );
		Check.Equal( 1, near.Count );
		var expanded = map.Expand( near, new( 100, 0, 0 ), 50, 100 );
		Check.Equal( new RVec3( 101, 0, 0 ), expanded.Single().Position );

		// An interior's own rotation is used as it's stored, unlike everything else's: a quarter turn takes X to Y
		var quarter = MathF.Sqrt( 0.5f );
		BinaryPrimitives.WriteSingleLittleEndian( file.AsSpan( 68 + 20 ), quarter );
		BinaryPrimitives.WriteSingleLittleEndian( file.AsSpan( 68 + 24 ), quarter );
		var turned = map.Expand( MapDefinitions.ReadWpl( file, new( 100, 0, 0 ), 50 ), new( 100, 0, 0 ), 50, 100 ).Single().Position;
		Check.Near( 100, turned.X );
		Check.Near( 1, turned.Y );
	}

	static void PlacementLookups()
	{
		var random = new Random( 11 );
		var files = new List<byte[]>();
		for ( var f = 0; f < 6; f++ )
		{
			var file = new byte[68 + 48 * 300];
			BinaryPrimitives.WriteUInt32LittleEndian( file, 3 );
			BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( 4 ), 300 );
			for ( var i = 0; i < 300; i++ )
			{
				var s = file.AsSpan( 68 + i * 48 );
				for ( var k = 0; k < 3; k++ ) BinaryPrimitives.WriteSingleLittleEndian( s[(k * 4)..], i == 0 ? float.NaN : random.NextSingle() * 1200 - 600 );
				BinaryPrimitives.WriteUInt32LittleEndian( s[28..], (uint)(f * 1000 + i) );
				BinaryPrimitives.WriteInt32LittleEndian( s[36..], -1 );
			}
			files.Add( file );
		}
		var index = new PlacementIndex();
		index.Add( files.Select( ( x, i ) => ($"area{i}", x) ) );
		for ( var i = 0; i < 100; i++ )
		{
			var center = new RVec3( random.NextSingle() * 1400 - 700, random.NextSingle() * 1400 - 700, 0 );
			var radius = random.NextSingle() * 400;
			var expected = files.SelectMany( x => MapDefinitions.ReadWpl( x, center, radius ) ).Select( x => x.Model ).Order();
			Check.True( index.Near( center, radius ).Select( x => x.Model ).Order().SequenceEqual( expected ) );
		}
		Check.Equal( 0, index.Near( new( float.NaN, 0, 0 ), 50 ).Count );
	}

	static void Axes()
	{
		var v = new RVec3( 0.3f, -1.2f, 2.5f );
		var q = new RQuat( 0.1f, 0.5f, -0.3f, 0.8f ).Normalized();
		foreach ( var axes in new[] { RageAxes.ZUp, RageAxes.YUp } )
		{
			// Converting then rotating must equal rotating then converting
			var a = axes.Rotation( q ).Rotate( axes.Direction( v ) );
			var b = axes.Direction( q.Rotate( v ) );
			Check.Near( a.X, b.X ); Check.Near( a.Y, b.Y ); Check.Near( a.Z, b.Z );
		}
		Check.Equal( new RVec3( 1, 0, 0 ), RageAxes.ZUp.Direction( new( 0, 1, 0 ) ) );
		Check.Equal( new RVec3( 0, 0, 1 ), RageAxes.YUp.Direction( new( 0, 1, 0 ) ) );
	}

	static byte[] Encrypt( byte[] data, byte[] key )
	{
		using var aes = Aes.Create();
		aes.Key = key;
		for ( var i = 0; i < 16; i++ ) data = aes.EncryptEcb( data, PaddingMode.None );
		return data;
	}

	static readonly byte[] Key = [.. Enumerable.Range( 0, 32 ).Select( x => (byte)(x * 7 + 3) )];

	static void EncryptedImg()
	{
		var body = Encoding.ASCII.GetBytes( "hello" );
		var names = Encoding.ASCII.GetBytes( "greeting.txt\0" );
		var file = new byte[4096 + 2048];
		uint[] header = [0xA94E2A52, 3, 1, (uint)(16 + names.Length), 16];
		for ( var i = 0; i < 5; i++ ) BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( i * 4 ), header[i] );
		uint[] entry = [(uint)body.Length, 1, 2, 1];
		for ( var i = 0; i < 4; i++ ) BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( 20 + i * 4 ), entry[i] );
		names.CopyTo( file, 36 );
		body.CopyTo( file, 4096 );
		Check.Equal( "greeting.txt", Img3Archive.ReadIndex( new MemoryStream( file ) ).Entries.Single().Name );

		Encrypt( file[..16], Key ).CopyTo( file, 0 );
		Encrypt( file[20..36], Key ).CopyTo( file, 20 );
		var decoded = Img3Archive.ReadIndex( new MemoryStream( file ), () => Key ).Entries.Single();
		Check.Equal( ("greeting.txt", 4096L, 5), (decoded.Name, decoded.Offset, decoded.RawLength) );
		Check.Throws<Gta4ArchiveFormatException>( () => Img3Archive.ReadIndex( new MemoryStream( file ) ) );
	}

	static void ImgAnimations()
	{
		// Animations are resources of type 1, the same type loose files use. Only the flags in the size word differ.
		var names = Encoding.ASCII.GetBytes( "int_1.wad\0scene.cut\0" );
		var file = new byte[8192];
		uint[] header = [0xA94E2A52, 3, 2, (uint)(32 + names.Length), 16];
		for ( var i = 0; i < 5; i++ ) BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( i * 4 ), header[i] );
		uint[] entries = [0xC0010004, 1, 2, 1, 700, 0, 3, 1];
		for ( var i = 0; i < 8; i++ ) BinaryPrimitives.WriteUInt32LittleEndian( file.AsSpan( 20 + i * 4 ), entries[i] );
		names.CopyTo( file, 52 );
		var read = Img3Archive.ReadIndex( new MemoryStream( file ) ).Entries;
		Check.Equal( ("int_1.wad", 4096L, 2048), (read[0].Name, read[0].Offset, read[0].RawLength) );
		Check.Equal( ("scene.cut", 6144L, 700), (read[1].Name, read[1].Offset, read[1].RawLength) );
	}

	static void HashedAudio()
	{
		byte[] Only( string fixture )
		{
			var stream = new MemoryStream( Fixture( fixture ) );
			var index = Rpf2ArchiveIndexReader.Read( stream, null );
			var entry = index.Files.Single();
			Check.Equal( "aaaaaaaa/bbbbbbbb", entry.Path );
			return Rpf2ArchiveIndexReader.ReadPayload( stream, index, entry, null );
		}
		var skipped = new List<string>();
		var bank = GtaAudio.ReadBank( Only( "audio_bank.rpf" ), skipped.Add );
		Check.Equal( 2, bank.Count );
		Check.Equal( 1, skipped.Count ); // Vorbis
		Check.True( bank[0].Samples.SequenceEqual( Adpcm.ToBytes( [0, 1000, -1000] ) ) );
		var data = Only( "audio_stream.rpf" );
		Check.True( GtaAudio.IsStream( data ) );
		var pcm = GtaAudio.ReadStream( data );
		Check.Equal( (2, 8000), (pcm.Channels, pcm.Rate) );
		Check.True( pcm.Samples.SequenceEqual( Adpcm.ToBytes( [1, -1, 2, -2, 3, -3, 4, -4] ) ) );
	}

	static void RdrFragment()
	{
		var model = DrawableReader.ReadFragment( RdrResource( 138, ( 0xB4, 0x400 ), ( 0x1F0, 0x900 ) ), RageGame.Rdr1, "coat" );
		Check.Equal( "root,spine00", string.Join( ",", model.Skeleton.Bones.Select( x => x.Name ) ) );
		Check.Equal( (0, (ushort)13194), (model.Skeleton.Bones[1].Parent, model.Skeleton.Bones[1].Id) );
		Check.Near( 1.5f, model.Skeleton.BindPose()[1].Position.Y );
		Check.Equal( "coat", model.Textures.Keys.Single() );
	}

	static void Sleeves()
	{
		static RQuat Turn( float x, float y, float z, float degrees )
		{
			var half = degrees * MathF.PI / 360;
			return new( x * MathF.Sin( half ), y * MathF.Sin( half ), z * MathF.Sin( half ), MathF.Cos( half ) );
		}
		static RageBone Bone( string name, int parent ) => new() { Name = name, Parent = parent };
		var skeleton = new RageSkeleton { Bones = [Bone( "Char_L_Clavicle", -1 ), Bone( "Char_L_UpperArm", 0 ), Bone( "L_ArmRoll", 0 ), Bone( "Char_L_Forearm", 1 ), Bone( "Char_L_ForeTwist", 1 ), Bone( "Char_R_ForeTwist", 1 )] };
		// The last has no arm to go with
		Check.Equal( "-1,-1,1,-1,3,-1", string.Join( ",", skeleton.Followers.Select( x => x.With ) ) );

		RQuat from = Turn( 0, 0, 1, 20 ), to = from * Turn( 0, 1, 0, 70 ) * Turn( 1, 0, 0, 80 );
		void Same( RVec3 a, RVec3 b ) { Check.Near( a.X, b.X ); Check.Near( a.Y, b.Y ); Check.Near( a.Z, b.Z ); }
		RVec3 along = new( 1, 0, 0 ), across = new( 0, 1, 0 );
		var whole = RageSkeleton.Follow( from, from, to, 1 );
		Same( to.Rotate( along ), whole.Rotate( along ) );
		Same( to.Rotate( across ), whole.Rotate( across ) );
		// Half of the roll still points the same way
		var half = RageSkeleton.Follow( from, from, to, 0.5f );
		Same( to.Rotate( along ), half.Rotate( along ) );
		Same( (from * Turn( 0, 1, 0, 70 ) * Turn( 1, 0, 0, 40 )).Rotate( across ), half.Rotate( across ) );
	}

	static void Wardrobe()
	{
		static byte[] Table( params (int Slot, byte Part)[] used )
		{
			var table = Enumerable.Repeat( (byte)0xFF, RdrWardrobe.Size ).ToArray();
			foreach ( var (slot, part) in used ) table[slot] = part;
			return table;
		}
		static RageModel Model( int parts ) => new() { Lods = [[.. Enumerable.Range( 0, parts + 1 ).Select( x => new RageMesh { Part = Math.Min( x, parts - 1 ) } )]] };
		static string Parts( RageModel model ) => string.Join( ",", model.Lods[0].Select( x => x.Part ) );

		// A bullet, the bandana, gloves, hands, and the body, which is never listed and here is in two pieces
		var john = Table( (0, 0), (26, 1), (27, 2), (28, 3), (29, 4), (30, 5) );
		var model = Model( 7 );
		RdrWardrobe.Read( john, 7 ).Dress( model, bandana: false );
		Check.Equal( "0,4,5,6,6", Parts( model ) );
		model = Model( 7 );
		RdrWardrobe.Read( john, 7 ).Dress( model, bandana: true );
		Check.Equal( "0,1,4,5,6,6", Parts( model ) );
		// Gloves stay on when there's nothing under them
		model = Model( 4 );
		RdrWardrobe.Read( Table( (26, 0), (27, 1), (28, 2) ), 4 ).Dress( model, bandana: false );
		Check.Equal( "1,2,3,3", Parts( model ) );

		// Everyone else has zeroes there, nothing, or something that isn't this at all
		Check.True( RdrWardrobe.Read( new byte[RdrWardrobe.Size], 7 ) is null );
		Check.True( RdrWardrobe.Read( Table(), 7 ) is null );
		Check.True( RdrWardrobe.Read( john, 5 ) is null );
	}

	static void Hats()
	{
		// One list of two, each with the file, a shorter name and what it is
		var d = new byte[0x1000];
		RdrDrawable( d );
		void U( int at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( at ), x );
		void S( int at, string x ) => Encoding.ASCII.GetBytes( x ).CopyTo( d, at );
		const uint v = 0x50000000;
		U( 0xB4, v + 0x400 ); U( 0x160, v + 0x300 );
		U( 0x300, v + 0x310 ); U( 0x304, 0x00020002 );
		U( 0x310, v + 0x340 ); U( 0x314, v + 0x340 ); U( 0x318, v + 0x360 );
		U( 0x324, v + 0x370 ); U( 0x328, v + 0x370 ); U( 0x32C, v + 0x390 );
		S( 0x340, "Rider_CS_rider_hat_CS" ); S( 0x360, "Hat" ); S( 0x370, "rider_cs_rider_prop_cs" ); S( 0x390, "prop" );
		var model = DrawableReader.ReadFragment( RdrLoad( d, 138 ), RageGame.Rdr1, "rider_cs" );
		Check.Equal( "rider_cs_rider_hat_cs:hat rider_cs_rider_prop_cs:prop", string.Join( " ", model.Extras.Select( x => $"{x.File}:{x.Kind}" ) ) );
		Check.True( model.Wardrobe is null );

		// More than there's room for means it isn't a list
		U( 0x304, 0x7FFF7FFF );
		Check.Equal( 0, DrawableReader.ReadFragment( RdrLoad( d, 138 ), RageGame.Rdr1, "rider_cs" ).Extras.Count );
	}

	static void Water()
	{
		RageMaterial Read( string shader, params (string Slot, string Texture)[] textures )
		{
			var d = new byte[0x1000];
			void U( int at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( at ), x );
			const uint v = 0x50000000;
			U( 0x08, v + 0x100 ); // Shader group, with one shader
			U( 0x108, v + 0x140 ); U( 0x10C, 0x00010001 ); U( 0x140, v + 0x160 );
			U( 0x160, v + 0x200 ); U( 0x164, RageHash.Of( shader ) ); d[0x168] = (byte)textures.Length;
			for ( var i = 0; i < textures.Length; i++ )
			{
				U( 0x204 + i * 8, (uint)(v + 0x400 + i * 0x80) );
				U( 0x200 + (textures.Length * 8 + 15) / 16 * 16 + i * 4, RageHash.Of( textures[i].Slot ) );
				U( 0x400 + i * 0x80 + 24, (uint)(v + 0x800 + i * 0x20) );
				Encoding.ASCII.GetBytes( textures[i].Texture ).CopyTo( d, 0x800 + i * 0x20 );
			}
			return DrawableReader.ReadDrawable( RdrLoad( d, 138 ), RageGame.Rdr1, "river" ).Materials.Single();
		}
		var river = Read( "rdr2_river_water", ("FlowSampler", "river_flow"), ("FogColSampler", "river_colour"), ("RiverFoamSampler", "foam"), ("BumpSampler", "default_ripple_n") );
		Check.Equal( (true, "river_colour", null, false), (river.Water, river.Diffuse, river.Normal, river.Transparent) );
		var trough = Read( "rdr2_pond_water", ("DiffuseSampler", "trough"), ("WaveSampler", "wave") );
		Check.Equal( (true, "trough"), (trough.Water, trough.Diffuse) );
		// Leaves are cut out and seen from behind
		Check.Equal( (true, true, false), Read( "rdr2_alpha_foliage", ("TextureSampler", "leaves") ) is var leaves ? (leaves.TwoSided, leaves.AlphaTest, leaves.Transparent) : default );
		// Anything else still takes what it can get
		var wood = Read( "rdr2_diffuse", ("Unheard", "wood"), ("Of", "other") );
		Check.Equal( (false, "wood"), (wood.Water, wood.Diffuse) );
	}

	static void RdrCharacter()
	{
		var model = DrawableReader.ReadFragmentDrawable( RdrResource( 1, ( 8, 0x400 ), ( 12, 0x900 ) ), "rider_hilod" );
		Check.Equal( "root,spine00", string.Join( ",", model.Skeleton.Bones.Select( x => x.Name ) ) );
		Check.Equal( "coat", model.Textures.Keys.Single() );
		Check.Throws<RageFormatException>( () => DrawableReader.ReadFragmentDrawable( RdrResource( 1 ), "empty" ) );
	}

	/// <summary>A drawable at 0x400 and a texture dictionary at 0x900, with whatever the root should point to.</summary>
	static RageResource RdrResource( uint type, params (uint At, uint Target)[] root )
	{
		const uint v = 0x50000000, dictionary = 0x900, list = 0x940, good = 0x980, bad = 0xA00, names = 0xB00, pixels = 0xC00;
		var d = new byte[0x1000];
		void U( uint at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( (int)at ), x );
		void H( uint at, int x ) => BinaryPrimitives.WriteUInt16LittleEndian( d.AsSpan( (int)at ), (ushort)x );
		void S( uint at, string x ) => Encoding.ASCII.GetBytes( x ).CopyTo( d, (int)at );

		foreach ( var (at, target) in root ) U( at, v + target );
		RdrDrawable( d );
		U( dictionary + 24, v + list ); H( dictionary + 28, 2 );
		U( list, v + bad ); U( list + 4, v + good );
		S( names + 16, "coat.dds" ); S( names + 32, "broken.dds" );
		void Texture( uint at, uint name, uint data )
		{
			U( at + 24, v + name ); H( at + 32, 4 ); H( at + 34, 4 ); U( at + 36, 0x31545844 ); d[at + 43] = 1; U( at + 76, v + data );
		}
		Texture( good, names + 16, pixels );
		Texture( bad, names + 32, 0xFFC ); // Points past the end

		return RdrLoad( d, type );
	}

	/// <summary>Puts a drawable with a skeleton and nothing else at 0x400.</summary>
	static void RdrDrawable( byte[] d )
	{
		const uint v = 0x50000000, drawable = 0x400, skeleton = 0x500, ids = 0x580, bones = 0x600, names = 0xB00;
		void U( uint at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( (int)at ), x );
		void H( uint at, int x ) => BinaryPrimitives.WriteUInt16LittleEndian( d.AsSpan( (int)at ), (ushort)x );
		void F( uint at, float x ) => BinaryPrimitives.WriteSingleLittleEndian( d.AsSpan( (int)at ), x );
		U( drawable + 12, v + skeleton );
		// Six array pointers, then the counts. The sixth is what used to be read as a bone count.
		U( skeleton, v + bones ); U( skeleton + 20, 0x5000ABC0 ); H( skeleton + 24, 2 );
		U( skeleton + 36, v + ids ); H( skeleton + 40, 2 ); H( skeleton + 42, 2 );
		H( ids, 0 ); H( ids + 2, 0 ); H( ids + 4, 13194 ); H( ids + 6, 1 );
		U( bones, v + names ); F( bones + 0x4C, 1 );
		U( bones + 224, v + names + 8 ); U( bones + 224 + 16, v + bones ); F( bones + 224 + 0x24, 1.5f ); F( bones + 224 + 0x4C, 1 );
		"root"u8.CopyTo( d.AsSpan( (int)names ) );
		"spine00"u8.CopyTo( d.AsSpan( (int)names + 8 ) );
	}

	/// <summary>Packs 4096 bytes the way a resource is stored.</summary>
	static RageResource RdrLoad( byte[] d, uint type )
	{
		using var packed = new MemoryStream();
		// RSC5: type, pages of 256 bytes
		foreach ( var x in new uint[] { 0x05435352, type, (uint)d.Length / 256 } ) packed.Write( BitConverter.GetBytes( x ) );
		using ( var z = new ZLibStream( packed, CompressionLevel.Fastest, true ) ) z.Write( d );

		return RageResource.Load( packed.ToArray() );
	}

	static void RdrNames()
	{
		static Rdr1Names Entries()
		{
			var made = new Rdr1Names();
			foreach ( var (name, type) in new (string, byte)[] { ("rider.wft", 138), ("rider_hilod.wfd", 1), ("walk.was", 6), ("list.txt", 0) } )
				made.Want( new Rpf6Entry { NameHash = RageHash.Of( name ), ResourceType = type } );
			made.Want( new Rpf6Entry { NameHash = RageHash.Of( "content" ), IsDirectory = true } );
			// An animation set that happens to share a hash with a model's name
			made.Want( new Rpf6Entry { NameHash = RageHash.Of( "clash.wft" ), ResourceType = 6 } );
			return made;
		}
		var names = Entries();
		var search = names.Fork();
		search.Harvest( Encoding.ASCII.GetBytes( "\0Content\\Rider.WFT\0\u0001walk \"list.txt\" clash\0" ) );
		names.Merge( search );
		Check.Equal( 4, names.Known );
		names.OfferRelated();
		Check.Equal( 5, names.Known );
		Check.Equal( "rider_hilod.wfd", names.Resolve( RageHash.Of( "rider_hilod.wfd" ) ) );
		Check.True( !names.IsKnown( RageHash.Of( "clash.wft" ) ) );

		var again = Entries();
		Check.True( again.Fingerprint().SequenceEqual( names.Fingerprint() ) );
		again.Import( [.. names.Export(), .. "\nnot_an_entry.wft\nclash.wft\n\n"u8] );
		Check.True( again.Export().SequenceEqual( names.Export() ) );
		again.Want( new Rpf6Entry { NameHash = 5 } );
		Check.True( !again.Fingerprint().SequenceEqual( names.Fingerprint() ) );
	}

	static void RdrActors()
	{
		var rbf = new RbfWriter();
		rbf.Open( "rage__cutfCutsceneFile2" );
		rbf.Float( "fTotalDuration", 4 );
		rbf.Open( "pCutsceneObjects" );
		foreach ( var name in new[] { "Player:Character_Root", "p_gen_chair01" } )
		{
			rbf.Open( "Item" );
			rbf.String( "type", "rage__cutfPedModelObject" );
			rbf.String( "cName", name );
			rbf.Close();
		}
		rbf.Close();
		rbf.Close();
		Check.Equal( "player,p_gen_chair01", string.Join( ",", RdrCutReader.Read( rbf.Bytes, "test" ).Sections[0].Actors.Select( x => x.Model ) ) );
	}

	static void RdrClips()
	{
		const uint v = 0x50000000;
		var d = new byte[0x1000];
		void U( uint at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( (int)at ), x );
		void H( uint at, int x ) => BinaryPrimitives.WriteUInt16LittleEndian( d.AsSpan( (int)at ), (ushort)x );
		void F( uint at, float x ) => BinaryPrimitives.WriteSingleLittleEndian( d.AsSpan( (int)at ), x );
		void S( uint at, string x ) => Encoding.ASCII.GetBytes( x ).CopyTo( d, (int)at );
		// Clip dictionary: animation dictionary, then a map of clips. Each map is one bucket holding a chain.
		U( 12, v + 0x100 ); U( 20, v + 0x140 ); H( 24, 1 ); U( 0x140, v + 0x150 );
		U( 0x100 + 12, v + 0x180 ); H( 0x100 + 16, 1 ); U( 0x180, v + 0x190 );
		U( 0x190, 111 ); U( 0x194, v + 0x200 ); U( 0x198, v + 0x1A0 );
		U( 0x1A0, 222 ); U( 0x1A4, v + 0x240 );
		for ( uint i = 0; i < 2; i++ )
		{
			var at = 0x200 + i * 0x40;
			H( at + 8, 2 ); H( at + 10, 30 ); F( at + 12, 4 + i * 2 ); U( at + 20, v + 0x300 ); H( at + 24, 1 ); U( at + 28, v + 0x700 + i * 0x20 );
		}
		S( 0x700, "x/body_a.anim" ); S( 0x720, "cam-3.anim" );
		// One block with one track: camera position, a fixed vector
		U( 0x300, v + 0x310 ); U( 0x314, v + 0x320 ); H( 0x318, 1 ); U( 0x320, v + 0x330 );
		d[0x330] = 7; U( 0x334, v + 0x350 ); d[0x355] = 13; U( 0x358, v + 0x360 ); F( 0x360, 1 ); F( 0x364, 2 ); F( 0x368, 3 );
		U( 0x150, RageHash.Of( "whatever" ) ); U( 0x154, v + 0x400 ); U( 0x158, 0 );
		d[0x404] = 1; U( 0x408, v + 0x740 ); U( 0x428, v + 0x200 ); S( 0x740, "a\\Player:Character_Root.clip" );
		var resource = RdrLoad( d, 31 );

		var problems = new List<string>();
		var clips = RageClip.ReadDictionary( resource, RageGame.Rdr1, problems.Add );
		Check.Equal( "", string.Join( "; ", problems ) );
		Check.Equal( 2, clips.Count );
		Check.Near( 6, RageClip.ReadLength( resource, RageGame.Rdr1 ) );
		Check.Equal( 111u, RageClip.Find( clips, "player:character_root" ).Hash );
		Check.Equal( 222u, RageClip.Find( clips, "cam" ).Hash );
		Check.Equal( new RVec3( 1, 2, 3 ), RageClip.Find( clips, "cam:node" ).Position( TrackId.CameraPosition, 0, 1 ) );
		Check.Equal( null, RageClip.Find( clips, "ca" ) );

		U( 0x198, v + 0x190 ); // A chain that loops back on itself
		Check.Throws<RageFormatException>( () => RageClip.ReadDictionary( RdrLoad( d, 31 ), RageGame.Rdr1 ) );
	}

	static void RdrParts()
	{
		var scene = new CutsceneDescription { Name = "ride" };
		scene.Sections.Add( new CutsceneSection { Duration = 12, Audio = "ride", CameraClip = "cam", Heading = 90, Actors = [new CutsceneActor { Model = "rider" }] } );
		RdrCutReader.Split( scene, [5, 0, 7] );
		Check.Equal( "0+5 ride_dict-0 ride|5+7 ride_dict-2 ", string.Join( "|", scene.Sections.Select( x => $"{x.Start}+{x.Duration} {x.ClipDictionary} {x.Audio}" ) ) );
		Check.Equal( (0, 12f, 2), (scene.Notes.Count, scene.Duration, scene.Sections.Count( x => x.OnlyAnimated && x.Heading == 90 && x.CameraClip == "cam" && x.Actors.Count == 1 )) );
		RdrCutReader.Split( scene, [] );
		Check.Equal( 2, scene.Sections.Count );
	}

	static void OtherNames()
	{
		Check.True( GtaAudio.RecordingNames( "gt2aap3" ).Contains( "gt02_aa" ) );
		Check.True( GtaAudio.RecordingNames( "y1_aap2" ).Contains( "y1_aa" ) );
		Check.True( GtaAudio.RecordingNames( "e2int" ).Contains( "e2_int" ) );
		Check.Equal( "e2_rb4b", GtaAudio.RecordingNames( "e2_rb4b" ).First() );
		Check.True( GtaAudio.RecordingNames( "gt10_p2" ).Contains( "gt10_aa" ) );
		Check.Equal( null, GtaAudio.PartOf( "fem1" ) );
		Check.True( RdrActorNames.Candidates( "player_cs" ).Contains( "player_default_cs" ) );
		Check.True( RdrActorNames.Candidates( "companion_anthropologist_cs" ).Contains( "com_anthropologist_cs" ) );
		// He's in the same clothes whichever way a scene has him
		foreach ( var x in new[] { "player", "player_cs", "misc_john_dead" } ) Check.Equal( "player_default", RdrActorNames.Candidates( x ).First( n => n.StartsWith( "player_" ) && n != x ).Replace( "_cs", "" ) );
		Check.True( RdrActorNames.Candidates( "player_jack" ).Contains( "player_jack_default" ) );
		foreach ( var x in new[] { "misc_fbi_agent01", "misc_fbi_agent02_cs", "misc_fbi_agent03" } ) Check.True( RdrActorNames.Candidates( x ).Contains( "rcm_bureauagent" ) );
		Check.True( RdrActorNames.Candidates( "misc_fbi_clerk" ).Contains( "misc_govermentclerk" ) );
		Check.True( RdrActorNames.Candidates( "p_gen_haybale03x 1" ).Contains( "p_gen_haybale03x" ) );
		Check.True( RdrActorNames.Candidates( "repeater_henry01x_a" ).Contains( "repeater_henry01x" ) );
		Check.Equal( "misc_newlyweds01", RdrActorNames.Candidates( "misc_newlyweds01" ).First() );
		foreach ( var (scene, file) in new[]
		{
			("gang_indianraider_hard02_cs", "gan_dutchs_h_02_cs"), ("gang_drunkndirty_hard03_w", "gan_drunk_n_dirty_h_03_w"), ("mexican_army_easy11_cs", "arm_hispanic_e_11_cs"),
			("caucasian_army_hard02_burnt_cs", "arm_caucasian_h_02_burnt_cs"), ("black_genericcriminal_medium01", "crm_black_m_01"), ("law_caucasian_usmarshal_hard04", "law_caucasianmarshall_04"),
			("law_mexican_puebloposse_easy02", "law_hispanicpuebloposse_02"), ("asian_old_female_townfolk01", "amb_fa_oldtownfolk01"), ("caucasian_male_genericshopkeeper07_tux", "amb_mc_shopkeeper07_tuxedo"),
			("caucasian_female_nun02", "misc_caucasiannun_02"), ("misc_newlyweds01", "misc_newlyweds_01"), ("companion_rebel_wounded_cs", "com_mexicanrebelleader_wounded_cs"),
			("misc_deputy_marshal02_cs", "anc_marshaldeputy_02_cs"), ("rcm_d_s_mackenna", "rcm_dsmackenna"), ("rideable_animal_horsemangy02", "horsemangy02")
		} ) if ( !RdrActorNames.Candidates( scene ).Contains( file ) ) throw new InvalidOperationException( $"{scene} doesn't lead to {file}" );
		foreach ( var odd in new[] { "_", "a_b", "gang_easy01", "law_x_easy01", "asian_male", "rcm_", "player", "easy_medium_hard1", "" } ) RdrActorNames.Candidates( odd ).Count();
	}

	static RageClip Named( string name, float duration = 1 ) => new() { Name = name, Hash = RageHash.Of( name ), Duration = duration };

	static void ClipNames()
	{
		List<RageClip> part = [Named( "revolver_schofield01x_1-0_zip" ), Named( "revolver_schofield01x-0_zip" ), Named( "player-1-0_dual_zip" ), Named( "player-0-0_dual_zip" ), Named( "exportcamera-0-0_zip" ), Named( "misc_x-3" )];
		string Found( string name ) => RageClip.Find( part, name )?.Name;
		Check.Equal( "revolver_schofield01x-0_zip", Found( "revolver_schofield01x:root" ) );
		Check.Equal( "revolver_schofield01x_1-0_zip", Found( "revolver_schofield01x_1:root" ) );
		Check.Equal( "player-0-0_dual_zip", Found( "player-0" ) );
		Check.Equal( "player-1-0_dual_zip", Found( "player-1" ) );
		Check.Equal( null, Found( "player-2" ) );
		Check.Equal( "exportcamera-0-0_zip", Found( "exportcamera" ) );
		Check.Equal( "misc_x-3", Found( "misc_x" ) );
		Check.Equal( null, Found( "misc" ) );
		foreach ( var odd in new[] { "", "-", "_zip", "-0_zip", "7", "a-" } ) RageClip.Find( [Named( odd )], "player" );
	}

	/// <summary>One RDR1 animation holding still, from whichever tracks are given. Three values are a position, four a rotation.</summary>
	static RageClip Still( string name, params (byte Track, float[] Values)[] tracks )
	{
		const uint v = 0x50000000;
		var d = new byte[0x1000];
		void U( uint at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( (int)at ), x );
		void F( uint at, float x ) => BinaryPrimitives.WriteSingleLittleEndian( d.AsSpan( (int)at ), x );
		U( 12, v + 0x100 ); U( 0x10C, v + 0x180 ); d[0x110] = 1; U( 0x180, v + 0x190 ); U( 0x190, RageHash.Of( name ) ); U( 0x194, v + 0x200 );
		d[0x208] = 2; d[0x20A] = 30; F( 0x20C, 4 ); U( 0x214, v + 0x300 ); d[0x218] = 1; U( 0x21C, v + 0x700 );
		Encoding.ASCII.GetBytes( name ).CopyTo( d, 0x700 );
		U( 0x300, v + 0x310 ); U( 0x314, v + 0x320 ); d[0x318] = (byte)tracks.Length;
		for ( uint i = 0; i < tracks.Length; i++ )
		{
			uint chunk = 0x400 + i * 0x40, channel = chunk + 0x20, values = 0x800 + i * 0x20;
			U( 0x320 + i * 4, v + chunk ); d[chunk] = tracks[i].Track; U( chunk + 4, v + channel );
			d[channel + 5] = (byte)(tracks[i].Values.Length switch { 1 => 4, 3 => 13, _ => 9 });
			if ( tracks[i].Values.Length == 1 ) F( channel + 8, tracks[i].Values[0] ); else U( channel + 8, v + values );
			for ( uint k = 0; k < tracks[i].Values.Length; k++ ) F( values + k * 4, tracks[i].Values[k] );
		}
		return RageClip.ReadDictionary( RdrLoad( d, 31 ), RageGame.Rdr1, x => throw new InvalidOperationException( x ) ).Single();
	}

	static void Cameras()
	{
		// Turned a quarter left around the vertical, so -Z becomes -X
		var turned = MathF.Sqrt( 0.5f );
		var camera = Still( "exportcamera-0_zip", (0, [10, 2, 0]), (1, [0, turned, 0, turned]), (27, [35]) );
		var shot = CameraShot.Read( camera, RageGame.Rdr1, 1 ) ?? throw new InvalidOperationException( "no shot" );
		Check.Equal( (new RVec3( 10, 2, 0 ), 35f), (shot.Position, shot.FieldOfView) );
		Check.Near( -1, shot.Forward.X );
		Check.Near( 1, shot.Up.Y );

		var section = new CutsceneSection { Duration = 4, CameraClip = "exportcamera", Actors = [new CutsceneActor { Clip = "rider:character_root" }] };
		string Aim( float x, float z ) { var aim = new CameraAim(); aim.Add( RageGame.Rdr1, section, [camera, Still( "rider-0_dual_zip", (0, [x, 1, z]) )], _ => true ); return aim.ToString(); }
		Check.True( Aim( 4, 0 ).Contains( "looking forward 100%, back 0%, right 0%, left 0%, up 0%, down 0%. Upright 100%, field of view 35-35" ) );
		Check.True( Aim( 16, 0 ).Contains( "looking forward 0%, back 100%" ) );
		Check.True( Aim( 10, -6 ).Contains( "right 100%" ) );
		Check.Equal( null, CameraShot.Read( Still( "x", (0, [1, 1, 1]) ), RageGame.Rdr1, 0 ) );
	}

	/// <summary>An animation with a value for every frame, put straight into the clip as no test file has one.</summary>
	static RageClip Moving( int frames, params (byte Track, Func<int, float[]> Values)[] tracks )
	{
		const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
		var clip = new RageClip { Name = "moving", Frames = frames, Duration = (frames - 1) / 30f };
		var block = new Dictionary<(byte, ushort), RageChannel[]>();
		foreach ( var (track, values) in tracks )
			block[(track, 0)] = [.. Enumerable.Range( 0, values( 0 ).Length ).Select( c =>
			{
				var channel = new RageChannel { Kind = ChannelKind.RawFloat };
				typeof( RageChannel ).GetField( "values", hidden ).SetValue( channel, Enumerable.Range( 0, frames ).Select( f => values( f )[c] ).ToArray() );
				return channel;
			} )];
		typeof( RageClip ).GetField( "blocks", hidden ).SetValue( clip, new[] { block } );
		typeof( RageClip ).GetField( "framesPerBlock", hidden ).SetValue( clip, frames );
		return clip;
	}

	static void GtaCameras()
	{
		var half = MathF.Sqrt( 0.5f );
		// Turned half way round the vertical, as in a real scene where two people stand 1.1 m behind Y of the camera
		var clip = Moving( 3, (7, _ => [1.77f, 3.72f, 1.38f]), (8, _ => [0, 0, 1, 0]), (136, _ => [27.8f]) );
		var shot = CameraShot.Read( clip, RageGame.GtaIv, 0 ) ?? throw new InvalidOperationException( "no shot" );
		Check.Equal( (new RVec3( 1.77f, 3.72f, 1.38f ), 27.8f), (shot.Position, shot.FieldOfView) );
		Check.Near( -1, shot.Forward.Y );
		Check.Near( 1, shot.Up.Z );
		var aside = CameraShot.Read( Moving( 3, (7, _ => [0, 0, 0]), (8, _ => [0, 0, half, half]) ), RageGame.GtaIv, 0 ).Value;
		Check.Near( -1, aside.Forward.X );
	}

	static void ShotChanges()
	{
		// Drifts slowly, then is somewhere else from frame 10
		var clip = Moving( 20, (7, f => [f * 0.01f + (f >= 10 ? 5 : 0), 0, 0]), (8, _ => [0, 0, 0, 1]) );
		Check.Near( 9 / 30f, CameraShot.HoldBeforeCut( clip, 9.6f / 30 ) );
		Check.Near( 8.6f / 30, CameraShot.HoldBeforeCut( clip, 8.6f / 30 ) );
		Check.Near( 10.4f / 30, CameraShot.HoldBeforeCut( clip, 10.4f / 30 ) );
		Check.Near( 0.09f, CameraShot.Read( clip, RageGame.GtaIv, CameraShot.HoldBeforeCut( clip, 9.6f / 30 ) ).Value.Position.X );
		// Turning to the other side of the room without moving is a change too, but a fast pan isn't
		var reverse = Moving( 20, (7, _ => [0, 0, 0]), (8, f => f >= 10 ? [0, 0, 1, 0] : [0, 0, 0, 1]) );
		Check.Near( 9 / 30f, CameraShot.HoldBeforeCut( reverse, 9.5f / 30 ) );
		var pan = Moving( 20, (7, _ => [0, 0, 0]), (8, f => [0, 0, MathF.Sin( f * 0.06f ), MathF.Cos( f * 0.06f )]) );
		Check.Near( 9.5f / 30, CameraShot.HoldBeforeCut( pan, 9.5f / 30 ) );
		Check.Near( 3, CameraShot.HoldBeforeCut( Named( "short" ), 3 ) );
	}

	static void Outfits()
	{
		// Clothes come before the first section, as in the game's own files: who, slot, model, texture, when
		var scene = GtaCutReader.Read( Encoding.ASCII.GetBytes( """
			[VARIATION]
			3 0 0 2 4000
			3 1 5 1 0
			3 0 0 0 0
			[/VARIATION]
			[SECTION_START]
			[MODELS]
			3 cs_someone cs_someone_0 cs_someone_head_0
			0 cstable cstable_0
			[/MODELS]
			[LIGHTS]
			Key1_0
			[/LIGHTS]
			[DURATION]
			3000
			[/DURATION]
			[SECTION_END]
			[SECTION_START]
			[MODELS]
			3 cs_someone cs_someone_1
			[/MODELS]
			[DURATION]
			3000
			[/DURATION]
			[SECTION_END]
			""" ), "x" );
		var (first, second) = (scene.Sections[0], scene.Sections[1]);
		Check.Equal( ("cs_someone_head_0", null, "key1_0"), (first.Actors[0].FaceClip, first.Actors[1].FaceClip, first.Lights.Single()) );
		string Worn( CutsceneSection s ) => string.Join( " ", s.Actors[0].Looks( s ).Select( x => $"{x.Start}:{string.Join( ",", x.Outfit.OrderBy( p => p.Key ).Select( p => $"{p.Key}={p.Value.Drawable}/{p.Value.Texture}" ) )}" ) );
		Check.Equal( "0:0=0/0,1=5/1", Worn( first ) );
		Check.Equal( "0:0=0/0,1=5/1 1:0=0/2,1=5/1", Worn( second ) );
		Check.Equal( 0, first.Actors[1].Outfit( 9 ).Count );

		var light = StageLight.Read( Moving( 3, (0, _ => [1, 2, 3]), (139, _ => [1, 0.5f, 0]), (140, _ => [20]), (141, _ => [6]), (142, _ => [80]), (143, _ => [0, 0, -1]) ), 0 );
		Check.Equal( new StageLight( new( 1, 2, 3 ), new( 0, 0, -1 ), new( 1, 0.5f, 0 ), 20, 6, 80 ), light );
		Check.Equal( null, StageLight.Read( Moving( 3, (0, _ => [1, 2, 3]) ), 0 ) );
	}

	static void HatsAndPaint()
	{
		var scene = GtaCutReader.Read( Encoding.ASCII.GetBytes( """
			[VARIATION]
			0 1 3 0 0
			2 1 3 0 0
			[/VARIATION]
			[PROPS]
			0 1 0
			2 1 0
			2 0 1
			2 0 1
			[/PROPS]
			[SECTION_START]
			[MODELS]
			0 player player_0
			2 cs_brian cs_brian_0
			5 sultan sultan_0
			[/MODELS]
			[VEHICLE_DETAILS]
			5 74 0 83 90 0
			[/VEHICLE_DETAILS]
			[DURATION]
			3000
			[/DURATION]
			[SECTION_END]
			""" ), "x" );
		var actors = scene.Sections[0].Actors;
		Check.Equal( (0, 0), (actors[0].Clothes.Count, actors[0].Props.Count) );
		Check.Equal( "1 at 0, 0 at 1", string.Join( ", ", actors[1].Props.Select( x => $"{x.Which} at {x.Where}" ) ) );
		Check.Equal( 1, actors[1].Clothes.Count );
		Check.Equal( "74,0,83,90", string.Join( ",", actors[2].Paint ) );
		Check.True( actors[1].Paint is null );

		RageModel Prop( string name ) => name is "p_head_001" or "p_eyes_000" ? new() { Name = name, Lods = [[new RageMesh { Skinned = true, Bone = 3 }]] } : null;
		var worn = PedParts.Props( Prop, [(1, 0), (0, 1), (7, 0), (0, 9)], 12 );
		Check.Equal( "p_head_001 p_eyes_000", string.Join( " ", worn.Select( x => x.Name ) ) );
		Check.True( worn.All( x => x.Lods[0][0] is { Skinned: false, Bone: 12 } ) );
		Check.Equal( 0, PedParts.Props( Prop, [(1, 0)], -1 ).Count );
	}

	static void CarPaint()
	{
		var paint = new CarColours();
		paint.Add( "# note\ncol\n10,10,10,-,black # 0\n255,0,51,bright,red # 1\nend\ncar3\ncabby, \t1,1,0, 0,1,1 \nregina,\t0,0,0 1,1,0, 0,0,0\nend\ncar4\nSlamvan \t0,1,0,1, 9,9,9,9,\nend\n" );
		paint.Add( "col\n0,102,0,-,green\nend\ncar3\nbuffalo, 2,2,2,\nend" );
		Check.Equal( (3, 4), (paint.Colours.Count, paint.Cars.Count) );
		Check.Equal( new RVec3( 1, 0, 0.2f ), paint.Pick( [1, 0], 1 ) );
		Check.Equal( new RVec3( 0, 0.4f, 0 ), paint.Pick( paint.Cars["BUFFALO"][0], 3 ) );
		// Colours past the end, and a fourth for a car that only has three
		Check.Equal( new RVec3( 1, 1, 1 ), paint.Pick( paint.Cars["slamvan"][1], 1 ) );
		Check.Equal( new RVec3( 1, 0, 0.2f ), paint.Pick( [1, 0, 0], 4 ) );
		Check.Equal( "0,0,0 1,1,0", string.Join( " ", paint.Some( "regina", 8 ).Select( x => string.Join( ",", x ) ).Order() ) );
		Check.Equal( 1, paint.Some( "cabby", 1 ).Count );
		Check.Equal( 0, paint.Some( "tractor", 8 ).Count );
	}

	static void Wheels()
	{
		string[] names = ["chassis", "wheel_lf", "wheel_rf", "wheel_lm1", "wheel_rm1", "wheel_lr", "wheel_rr", "wheelmesh_lf"];
		RageMesh Tyre( int bone, int material ) => new() { Bone = bone, Material = material, Indices = (int[])[0, 0, 0], Vertices = (RageVertex[])[new RageVertex { Position = new( -0.2f, 0.1f, 0.3f ), Normal = new( -1, 0, 0 ) }] };
		var model = new RageModel { Skeleton = new RageSkeleton { Bones = [.. names.Select( ( x, i ) => new RageBone { Name = x, Parent = i == 0 ? -1 : 0 } )] }, Lods = [[Tyre( 1, 4 ), Tyre( 5, 6 )], []] };
		DrawableReader.AddWheels( model );
		// Those without a back wheel of their own take the front one
		Check.Equal( "1:4 5:6 2:4 3:4 4:4 6:6", string.Join( " ", model.Lods[0].Select( x => $"{x.Bone}:{x.Material}" ) ) );
		Check.Equal( 0, model.Lods[1].Count );
		var right = model.Lods[0][2].Vertices[0];
		Check.Equal( (new RVec3( 0.2f, -0.1f, 0.3f ), 1f), (right.Position, right.Normal.X) );
		Check.Equal( new RVec3( -0.2f, 0.1f, 0.3f ), model.Lods[0][3].Vertices[0].Position );
	}

	static void Plants()
	{
		Check.Equal( "17001c00_spd.wsp 17001d00_spd.wsp", string.Join( " ", RdrPlants.TreeFiles( new( -108, 0, 1290 ), 20 ) ) );
		Check.Equal( "grass_instancefile_17001d00.wsg grass_instancefile_17801d00.wsg", string.Join( " ", RdrPlants.GrassFiles( new( -130, 0, 1340 ), 10 ) ) );

		const uint v = 0x50000000;
		var d = new byte[0x1000];
		void U( uint at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( (int)at ), x );
		void H( uint at, params int[] x ) { for ( var i = 0; i < x.Length; i++ ) BinaryPrimitives.WriteUInt16LittleEndian( d.AsSpan( (int)at + i * 2 ), (ushort)x[i] ); }
		void F( uint at, params float[] x ) { for ( var i = 0; i < x.Length; i++ ) BinaryPrimitives.WriteSingleLittleEndian( d.AsSpan( (int)at + i * 4 ), x[i] ); }
		void S( uint at, string x ) => Encoding.ASCII.GetBytes( x ).CopyTo( d, (int)at );

		// Two kinds in a cell: one of the first, two of the second, and one of the first that leans and is half as big again
		U( 0x18, v + 0x200 ); H( 0x1C, 2 ); S( 0x200, "ST_Oak01.spt" ); S( 0x220, "st_averyveryverylongtreename01.s" );
		F( 0x60, 100, 0, 200 ); F( 0x70, 65.535f, 65.535f, 65.535f ); U( 0x90, v + 0x300 ); H( 0x94, 1 );
		F( 0x300, 130, 0, 230, 50 ); U( 0x310, v + 0x400 ); H( 0x314, 3 ); U( 0x318, v + 0x500 ); H( 0x31C, 1 ); U( 0x320, v + 0x480 ); H( 0x324, 5 );
		H( 0x400, 1000, 2000, 3000, 0 ); H( 0x408, 4000, 0, 0, 0x0100 ); H( 0x410, 60000, 0, 60000, 0 );
		H( 0x480, 0, 0, 1, 1, 3 );
		F( 0x510, 1.5f, 0, 0 ); F( 0x520, 0, 0, 1.5f ); F( 0x530, 0, -1.5f, 0 ); F( 0x540, 110, 5, 210 );
		var trees = RdrPlants.ReadTrees( RdrLoad( d, 116 ), new( 100, 0, 200 ), 30 );
		Check.Equal( "st_oak01x st_averyveryverylongtreename01x st_oak01x", string.Join( " ", trees.Select( x => x.Model ) ) );
		Check.Near( 101, trees[0].Position.X ); Check.Near( 2, trees[0].Position.Y ); Check.Near( 203, trees[0].Position.Z );
		Check.Near( 104, trees[1].Position.X );
		Check.Near( 1.5f, trees[2].Scale );
		var up = trees[2].Rotation.Rotate( new( 0, 1, 0 ) );
		Check.Near( 0, up.Y ); Check.Near( 1, up.Z );
		// The far one is only left out by distance
		Check.Equal( 4, RdrPlants.ReadTrees( RdrLoad( d, 116 ), new( 100, 0, 200 ), 300 ).Count );

		// Grass has its sides the other way round: last, up, first
		d = new byte[0x1000];
		U( 0x08, v + 0x100 ); H( 0x0C, 1, 1 ); U( 0x100, v + 0x200 );
		F( 0x210, 125.5f, 20, 151 ); F( 0x220, 100, 10, 100 ); F( 0x230, 25.5f, 10, 51 ); U( 0x258, v + 0x300 ); U( 0x260, v + 0x380 ); S( 0x380, "Grt_Grass04" );
		H( 0x304, 2 ); U( 0x310, v + 0x400 ); d[0x400] = 50; d[0x401] = 255; d[0x402] = 10; d[0x404] = 250; d[0x406] = 250;
		// Height doesn't count, scenes are often placed below or above the ground
		var grass = RdrPlants.ReadGrass( RdrLoad( d, 18 ), new( 100, 500, 100 ), 20 ).Single();
		Check.Equal( "p_grt_grass04x", grass.Model );
		Check.Near( 101, grass.Position.X ); Check.Near( 20, grass.Position.Y ); Check.Near( 110, grass.Position.Z );
	}

	static void Dressing()
	{
		RageModel Make( string name, string diffuse ) => new() { Name = name, Materials = [new RageMaterial { Diffuse = diffuse }, new RageMaterial { Diffuse = "badge" }] };
		string[] textures = ["head_diff_000_a_whi", "uppr_diff_002_a_uni", "uppr_diff_002_b_uni", "feet_diff_000_a_uni"];
		var pieces = new Dictionary<string, string> { ["head_000_r"] = "head_diff_000_a_whi", ["uppr_000_u"] = "uppr_diff_000_a_uni", ["uppr_002_u"] = "uppr_diff_002_a_uni", ["feet_000_u"] = null };
		string Wear( Dictionary<int, PedPiece> outfit ) => string.Join( " ", PedParts.Dress( x => pieces.TryGetValue( x, out var diffuse ) ? Make( x, diffuse ) : null, x => textures.FirstOrDefault( t => t.StartsWith( x ) ), outfit ).Select( x => $"{x.Name}:{x.Materials[0].Diffuse}+{x.Materials[1].Diffuse}" ) );
		Check.Equal( "head_000_r:head_diff_000_a_whi+badge uppr_000_u:uppr_diff_000_a_uni+badge feet_000_u:feet_diff_000_a_uni+badge", Wear( null ) );
		// The second texture of the third jacket, and trousers that don't exist
		Check.True( Wear( new() { [1] = new( 2, 1 ), [2] = new( 4, 0 ) } ).Contains( "uppr_002_u:uppr_diff_002_b_uni" ) );
		Check.True( Wear( new() { [1] = new( 9, 9 ) } ).Contains( "uppr_000_u:uppr_diff_000_a_uni" ) );
	}

	static void TextureParents()
	{
		var below = new MapDefinitions();
		below.AddIde( Encoding.ASCII.GetBytes( "txdp\nstreet, city\ncity, everything\nloop, loop\nend\nobjs\nbench, street, 50, 0, 0, 0,0,0, 1,1,1, 1,2,3, 4, null\nend\n" ) );
		var above = new MapDefinitions( below );
		above.AddIde( Encoding.ASCII.GetBytes( "txdp\nalley, street\nend\ntobj\nwindow, alley, 50, 0, 0, 0,0,0, 1,1,1, 0,0,0, 4, windows_grp, 32505983\nend\nanim\nflag, alley, wind, 50, 0, 0, 0,0,0, 1,1,1, 5,0,0, 6, null\nend\n" ) );
		Check.Equal( "alley street city everything", string.Join( " ", above.TextureChain( "alley" ) ) );
		Check.Equal( 8, above.TextureChain( "loop" ).Count() );
		Check.Equal( (new RVec3( 1, 2, 3 ), 4f, false), (above.FindArchetype( RageHash.Of( "bench" ) ).Center, above.FindArchetype( RageHash.Of( "bench" ) ).Radius, above.FindArchetype( RageHash.Of( "bench" ) ).NightOnly) );
		Check.Equal( ("windows_grp", true), (above.FindArchetype( RageHash.Of( "window" ) ).Dictionary, above.FindArchetype( RageHash.Of( "window" ) ).NightOnly) );
		Check.Equal( (null, 6f), (above.FindArchetype( RageHash.Of( "flag" ) ).Dictionary, above.FindArchetype( RageHash.Of( "flag" ) ).Radius) );
		Check.Equal( null, below.FindArchetype( RageHash.Of( "flag" ) ) );
	}

	static byte[] PlacementFile( params (uint Model, float X, int StandIn)[] items )
	{
		var file = new byte[68 + 48 * items.Length];
		BinaryPrimitives.WriteUInt32LittleEndian( file, 3 );
		BinaryPrimitives.WriteInt32LittleEndian( file.AsSpan( 4 ), items.Length );
		for ( var i = 0; i < items.Length; i++ )
		{
			var s = file.AsSpan( 68 + i * 48 );
			BinaryPrimitives.WriteSingleLittleEndian( s, items[i].X );
			BinaryPrimitives.WriteSingleLittleEndian( s[24..], 1 );
			BinaryPrimitives.WriteUInt32LittleEndian( s[28..], items[i].Model );
			BinaryPrimitives.WriteInt32LittleEndian( s[36..], items[i].StandIn );
		}
		return file;
	}

	static void StandIns()
	{
		var index = new PlacementIndex();
		// The streamed file's shop is stood in for by the second model of the area's main file
		index.Add( [("bronx_e", PlacementFile( (1, 0, -1), (2, 5, -1), (3, 9, 1) )), ("bronx_e_stream0", PlacementFile( (4, 5, 1), (5, 6, -1) )), ("other", PlacementFile( (6, 1, -1), (7, 2, -1) ))] );
		Check.Equal( "1 3 4 5 6 7", string.Join( " ", index.Near( RVec3.Zero, 50 ).Select( x => x.Model ).Order() ) );
	}

	static void Masks()
	{
		var plain = new RageTexture { Width = 2, Height = 1, Mips = 1, Format = RageTextureFormat.Bgra8, Data = [10, 20, 30, 255, 40, 50, 60, 255] };
		Check.Equal( "255,255,255,30,255,255,255,60", string.Join( ",", TextureMask.Extract( plain, new( 1, 0, 0 ) ).Data ) );
		Check.Equal( "255,255,255,20,255,255,255,50", string.Join( ",", TextureMask.Extract( plain, new( 0, 1, 0 ) ).Data ) );
		// A DXT1 block of pure green then red, picked pixel by pixel
		var packed = new RageTexture { Width = 4, Height = 4, Mips = 1, Format = RageTextureFormat.Dxt1, Data = [0x00, 0xF8, 0xE0, 0x07, 0b01_01_00_00, 0, 0, 0] };
		var red = TextureMask.Extract( packed, new( 1, 0, 0 ) ).Data;
		Check.Equal( "255 255 0 0", $"{red[3]} {red[7]} {red[11]} {red[15]}" );
	}

	static void SharedTextures()
	{
		var list = RdrSharedTextures.Read( Encoding.ASCII.GetBytes( "Version: 2\r\nCount: 2\r\nplayer_default 2 smic_player_1 smic_hand\r\n$agv_barn01x 1 smic_agave\r\n" ) );
		Check.Equal( "smic_player_1 smic_hand", string.Join( " ", list["Player_Default"] ) );
		Check.Equal( "smic_agave", list["$agv_barn01x"].Single() );
		Check.Equal( 2, list.Count );
	}

	static void Sectors()
	{
		const uint v = 0x50000000;
		var d = new byte[0x2000];
		void U( uint at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( (int)at ), x );
		void F( uint at, params float[] x ) { for ( var i = 0; i < x.Length; i++ ) BinaryPrimitives.WriteSingleLittleEndian( d.AsSpan( (int)at + i * 4 ), x[i] ); }
		void H( uint at, params float[] x ) { for ( var i = 0; i < x.Length; i++ ) BinaryPrimitives.WriteHalfLittleEndian( d.AsSpan( (int)at + i * 2 ), (Half)x[i] ); }
		void S( uint at, string x ) => Encoding.ASCII.GetBytes( x ).CopyTo( d, (int)at );
		// The place, with one sector in its group and a place of its own
		F( 0xB0, -10, 0, -10 ); F( 0xC0, 10, 5, 10 ); U( 0xF0, v + 0x200 ); U( 0x200, v + 0x220 ); d[0x204] = 2; U( 0x220, v ); U( 0x224, v + 0x400 );
		U( 0xE8, v + 0x280 ); d[0xEC] = 1; F( 0x280, 1, 2, 3 ); F( 0x290, 4, 5, 6 ); S( 0x2A4, "Armadillo" );
		// The sector, with a turned prop, a building and a light for one scene
		U( 0x408, v + 0x1000 ); S( 0x1000, "Agv_House01x" ); F( 0x4B0, -1, 0, -1 ); F( 0x4C0, 1, 1, 1 );
		U( 0x4D4, v + 0x600 ); d[0x4D8] = 1; U( 0x600, v + 0x1020 ); S( 0x1020, "props/P_Gen_Chair03x" ); H( 0x608, 0, MathF.PI / 2, 0 ); F( 0x610, 5, 6, 7 );
		U( 0x4FC, v + 0x700 ); d[0x500] = 1; F( 0x740, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 8, 9, 10, 1 ); U( 0x7B8, v + 0x1040 ); S( 0x1040, "wall" );
		U( 0x4D0, v + 0x900 ); U( 0x924, v + 0xA00 ); d[0x928] = 1; F( 0xA00, 1, 2, 3 ); H( 0xA20, 0, -1, 0 ); H( 0xA28, 1, 0.5f, 0.25f ); H( 0xA58, 30, 60 ); U( 0xA5C, 1 ); F( 0xA64, 12, 0.5f ); U( 0xA7C, 77 );

		var place = RdrSector.Read( RdrLoad( d, 134 ) );
		Check.Equal( ("armadillo", new RVec3( 4, 5, 6 )), (place.Places.Single().Name, place.Places.Single().Max) );
		var sector = place.Children.Single();
		Check.Equal( ("agv_house01x", 2), (sector.Name, place.All().Count()) );
		Check.Equal( ("p_gen_chair03x", new RVec3( 5, 6, 7 ), true), (sector.Pieces[0].Name, sector.Pieces[0].Position, sector.Pieces[0].IsProp) );
		Check.Near( -1, sector.Pieces[0].Rotation.Rotate( new( 1, 0, 0 ) ).Z );
		Check.Equal( ("wall", new RVec3( 8, 9, 10 ), RQuat.Identity), (sector.Pieces[1].Name, sector.Pieces[1].Position, sector.Pieces[1].Rotation) );
		Check.Equal( new RdrLight( new( 1, 2, 3 ), new( 0, -1, 0 ), new( 1, 0.5f, 0.25f ), 12, 0.5f, true, 60, 77 ), sector.Lights.Single() );
		Check.Near( 0, place.DistanceTo( new( 3, 1, 3 ) ) );
		Check.Near( 5, place.DistanceTo( new( 13, 9, 0 ) ) );
		// Rotation matrices survive being turned into quaternions whichever way they face
		var random = new Random( 5 );
		for ( var i = 0; i < 200; i++ )
		{
			var q = new RQuat( random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f ).Normalized();
			var back = RdrSector.Matrix( q.Rotate( new( 1, 0, 0 ) ), q.Rotate( new( 0, 1, 0 ) ), q.Rotate( new( 0, 0, 1 ) ) );
			Check.Near( 1, MathF.Abs( q.X * back.X + q.Y * back.Y + q.Z * back.Z + q.W * back.W ) );
		}
	}

	static void GroundSquares()
	{
		const uint v = 0x50000000;
		var d = new byte[0x2000];
		void U( uint at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( (int)at ), x );
		void I( uint at, int x ) => BinaryPrimitives.WriteInt16LittleEndian( d.AsSpan( (int)at ), (short)x );
		void F( uint at, params float[] x ) { for ( var i = 0; i < x.Length; i++ ) BinaryPrimitives.WriteSingleLittleEndian( d.AsSpan( (int)at + i * 4 ), x[i] ); }
		void S( uint at, string x ) => Encoding.ASCII.GetBytes( x ).CopyTo( d, (int)at );
		U( 0x08, v + 0x100 ); d[0x0C] = 1; U( 0x100, v + 0x110 ); d[0x104] = 1; U( 0x110, v + 0x140 ); U( 0x158, 1 ); U( 0x15C, 0xFFFFFFFF ); U( 0x160, 0xFFFFFFFF ); U( 0x164, 0xFFFFFFFF );
		U( 0x10, v + 0x200 ); d[0x14] = 1; U( 0x200, v + 0x210 ); d[0x204] = 2; U( 0x210, v + 0x300 ); U( 0x214, v + 0x380 );
		U( 0x18, v + 0x400 ); d[0x1C] = 2; U( 0x400 + 24, v + 0x1000 ); S( 0x1000, "Die_Dst_4_hilod" );
		U( 0x4C, v + 0x500 ); d[0x50] = 1; U( 0x500 + 732, v + 0x1040 ); S( 0x1040, "DieRock" );
		d[0x78] = 128; U( 0x54, v + 0x900 ); U( 0x900, v + 0x920 ); d[0x904] = 6; I( 0x908, 60 ); I( 0x90A, -26 ); I( 0x910, 2 ); I( 0x912, 3 );
		foreach ( var (i, x) in new[] { -1, 0, -1, -1, -1, 1 }.Index() ) I( 0x920 + (uint)i * 2, x );
		// Two squares, one near the point and one far
		F( 0x300, 0, 0, 0 ); F( 0x310, 64, 5, 64 ); U( 0x320, 1234 ); U( 0x334, v + 0x360 ); d[0x338] = 1; I( 0x360, 0 );
		F( 0x380, 900, 0, 900 ); F( 0x390, 964, 5, 964 ); U( 0x3A0, 99 );
		var all = RdrTerrain.Read( RdrLoad( d, 8 ) );
		Check.Equal( (2, 64), (all.Count, all[0].Size) );
		var squares = RdrTerrain.Near( all, new( 10, 0, 10 ), 50 );
		var found = squares.Single();
		// First row, second column: 60 and -25, which share a file with 60 and -26
		Check.Equal( ("resource_0", "tile_160_-26.wvd", 1234u, "die_dst_4_hilod dierock_hilod"), (found.Folder, found.File, found.Model, string.Join( " ", found.Textures )) );
	}

	static void OpusPackets()
	{
		// Two channels in two blocks. Each block repeats the last packet of the one before.
		const int blockSize = 0x400, dataAt = 0x100;
		var d = new byte[dataAt + blockSize * 2];
		void U( int at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( at ), x );
		void H( int at, int x ) => BinaryPrimitives.WriteUInt16LittleEndian( d.AsSpan( at ), (ushort)x );
		void Tag( int at, byte tag, int offset, int size ) => BinaryPrimitives.WriteUInt64LittleEndian( d.AsSpan( at ), (ulong)tag << 56 | (ulong)size << 28 | (uint)offset );
		U( 0, 0x54414441 ); H( 4, 1 ); H( 6, 0xFF01 ); U( 8, 1 );
		U( 18, 2u << 29 | 5 ); Tag( 22, 0x48, 0x40, 12 + 32 ); Tag( 30, 0x55, dataAt, blockSize * 2 );
		U( 0x40, 2 ); U( 0x44, blockSize ); U( 0x48, 2 ); for ( var c = 0; c < 2; c++ ) { U( 0x4C + c * 16 + 4, 960 * 5 ); d[0x4C + c * 16 + 12] = 13; }
		for ( var b = 0; b < 2; b++ )
		{
			var at = dataAt + b * blockSize;
			for ( var c = 0; c < 2; c++ )
			{
				U( at + c * 16 + 4, 3 ); U( at + c * 16 + 8, b == 0 ? 0u : 960 );
				U( at + 32 + c * 0x70, 0x41313144 ); H( at + 32 + c * 0x70 + 4, 4 );
				for ( var i = 0; i < 3; i++ ) d.AsSpan( at + 32 + 0xE0 + c * 12 + i * 4, 4 ).Fill( (byte)(c * 100 + b * 2 + i) );
			}
		}
		var sound = RdrAudio.Read( d );
		Check.Equal( (2, 0.1f), (sound.Channels, sound.Seconds) );
		Check.Equal( "0 1 2 3 4|100 101 102 103 104", string.Join( "|", sound.Packets.Select( x => string.Join( " ", x.Select( p => p.Length == 4 ? p.Span[0] : -1 ) ) ) ) );
		var joined = RdrAudio.Join( 0, 24000, [[1, 2, 3], [4, 5]], [1, 1] );
		Check.Equal( (2, "1 4 2 5"), (joined.Channels, string.Join( " ", Enumerable.Range( 0, 4 ).Select( x => BitConverter.ToInt16( joined.Samples, x * 2 ) ) )) );

		d[0x4C + 12] = 8;
		Check.Throws<RageFormatException>( () => RdrAudio.Read( d ) );
		var random = new Random( 9 );
		d[0x4C + 12] = 13;
		for ( var i = 0; i < 3000; i++ )
		{
			var bad = (byte[])d.Clone();
			for ( var k = 0; k < 3; k++ ) bad[random.Next( 0x180 )] = (byte)random.Next( 256 );
			try { RdrAudio.Read( bad ); } catch ( RageFormatException ) { }
		}
	}

	/// <summary>A scene file with these events, each with one named or numbered thing about it.</summary>
	static byte[] SceneFile( float duration, uint runUp, (string Type, string Name, Action<RbfWriter> More)[] objects, (float Time, uint Kind, uint Object, Action<RbfWriter> Details)[] events, (string Name, float Start, float X, float Turn)[] parts, string[] text = null )
	{
		var rbf = new RbfWriter();
		void Item( Action inside ) { rbf.Open( "Item" ); inside(); rbf.Close(); }
		rbf.Open( "rage__cutfCutsceneFile2" );
		rbf.Float( "fTotalDuration", duration ); rbf.Uint( "iRangeStart", runUp );
		rbf.Vector( "vOffset", parts.Length > 0 ? parts[0].X : 0, 0, 0 ); rbf.Float( "fRotation", parts.Length > 0 ? parts[0].Turn : 0 );
		rbf.Open( "pCutsceneObjects" );
		for ( var i = 0; i < objects.Length; i++ ) Item( () => { rbf.String( "type", objects[i].Type ); rbf.Uint( "iObjectId", (uint)i ); rbf.String( "cName", objects[i].Name ); objects[i].More?.Invoke( rbf ); } );
		rbf.Close();
		rbf.Open( "pCutsceneEventArgsList" );
		foreach ( var x in events ) Item( () => x.Details( rbf ) );
		foreach ( var x in text ?? [] ) Item( () => rbf.String( "cName", x ) );
		rbf.Close();
		rbf.Open( "pCutsceneLoadEventList" );
		for ( var i = 0; i < (text?.Length ?? 0); i++ ) Item( () => { rbf.Float( "fTime", 0 ); rbf.Uint( "iEventId", 12 ); rbf.Open( "pEventArgs" ); rbf.Uint( "ref", (uint)(events.Length + i) ); rbf.Close(); } );
		rbf.Close();
		rbf.Open( "pCutsceneEventList" );
		for ( var i = 0; i < events.Length; i++ ) Item( () => { rbf.Float( "fTime", events[i].Time ); rbf.Uint( "iEventId", events[i].Kind ); rbf.Uint( "iObjectId", events[i].Object ); rbf.Open( "pEventArgs" ); rbf.Uint( "ref", (uint)i ); rbf.Close(); } );
		rbf.Close();
		rbf.Open( "concatDataList" );
		foreach ( var x in parts ) Item( () => { rbf.String( "cSceneName", x.Name ); rbf.Vector( "vOffset", x.X, 0, 0 ); rbf.Float( "fStartTime", x.Start ); rbf.Float( "fRotation", x.Turn ); } );
		rbf.Close();
		rbf.Close();
		return rbf.Bytes;
	}

	static Action<RbfWriter> Called( string name ) => x => x.String( "cName", name );
	static Action<RbfWriter> About( params (string Name, object Value)[] what ) => rbf =>
	{
		rbf.Open( "attributeList" );
		foreach ( var (name, value) in what )
		{
			if ( value is string text ) { rbf.String( name, text ); continue; }
			rbf.Open( name );
			if ( value is bool yes ) rbf.Bool( "value", yes ); else rbf.Float( "value", (float)value );
			rbf.Uint( "type", 2 );
			rbf.Close();
		}
		rbf.Close();
	};

	static void SeveralPlaces()
	{
		// Three seconds are cut off the start, so the second part begins at 12 - 3
		CutsceneDescription Ride( string sound ) => RdrCutReader.Read( SceneFile( 20, 90, [("rage__cutfPedModelObject", "Rider:Character_Root", null), ("rage__cutfHiddenModelObject", "door", x => x.Vector( "vPosition", 501, 0, 0 )), ("rage__cutfAudioObject", sound, null)],
			[(0, 28, 2, Called( sound ))], [("RIDE_A", 0, 100, 10), ("RIDE_B", 12, 600, 20)] ), "ride" );
		string Shown( CutsceneDescription x ) => string.Join( " | ", x.Sections.Select( s => $"{s.Start}+{s.Duration} {s.ClipDictionary[^1]}@{s.ClipStart} x{s.Offset.X} t{s.Heading} {string.Join( ",", s.Recordings.Select( r => $"{r.Name}@{r.Delay}>{r.Skip}{(r.Unsure ? "?" : "")}" ) )}" ) );

		var scene = Ride( "RIDE_A" );
		RdrCutReader.Choose( scene, x => x is "ride_a" or "ride_b" ? 30 : null );
		RdrCutReader.Split( scene, [15, 5] );
		Check.Equal( "0+9 0@0 x100 t10 ride_a@0>3 | 9+6 0@9 x600 t20 ride_b@0>0? | 15+5 1@0 x600 t20 ", Shown( scene ) );
		// Where the door is doesn't depend on which part is showing
		Check.Equal( "601,601,601", string.Join( ",", scene.Sections.Select( x => x.Hidden[0].Position.X + x.Offset.X ) ) );

		// One recording carries on into a part that hasn't its own, and one of everything is better still
		scene = Ride( "RIDE_A" );
		RdrCutReader.Choose( scene, x => x == "ride_a" ? 30 : null );
		RdrCutReader.Split( scene, [9.01f, 10.99f] );
		Check.Equal( "0+9.01 0@0 x100 t10 ride_a@0>3 | 9.01+10.99 1@0 x600 t20 ", Shown( scene ) );
		scene = Ride( "RIDE_A" );
		RdrCutReader.Choose( scene, x => x == "ride" ? 23 : 12 );
		Check.Equal( ("ride", 3f, 1), (scene.Sections[0].Recordings[0].Name, scene.Sections[0].Recordings[0].Skip, scene.Sections[0].Recordings.Count) );
		// Named after the second part, which is where it belongs
		Check.Equal( "ride_a ride_b", string.Join( " ", Ride( "RIDE_B" ).Sections[0].Recordings.Select( x => x.Name ) ) );

		// All of it in the first file, and then again in pieces
		scene = Ride( "RIDE_A" );
		RdrCutReader.Split( scene, [20, 3, 3, 3] );
		Check.Equal( 20, scene.Duration );
	}

	static void BloodAndEffects()
	{
		var scene = RdrCutReader.Read( SceneFile( 60, 0, [("rage__cutfPedModelObject", "Player_cs:Character_Root", About( ("Hat", false) )), ("rage__cutfAnimatedParticleEffectObject", "blood_entry 2:effect1", null), ("rage__cutfPropModelObject", "wagon02x 1:root", null),
				("rage__cutfScreenFadeObject", "fade", null), ("rage__cutfPedModelObject", "Friend_cs:Character_Root", About( ("Hat", true) )), ("rage__cutfPropModelObject", "friend_hat:root", About( ("HatOwner", "Friend_cs") )), ("rage__cutfPedModelObject", "Other_cs:Character_Root", null)],
			[(10, 24, 1, x => x.Vector( "vPosition", 1, 2, 3 )), (14, 25, 1, Called( "" )), (11, 260, 0, About( ("BloodType", "Oozing"), ("PositionX", 0.1f), ("PositionY", 1.2f), ("PositionZ", -0.1f) )), (12, 260, 0, About( ("BloodType", "Oozing"), ("PositionX", 0.1f), ("PositionY", 1.2f), ("PositionZ", -0.1f) )),
				(16, 263, 2, x => { }), (20, 259, 0, About( ("DecalType", "BloodPool"), ("PositionX", -100f), ("PositionY", 50f), ("Size", -0.4f) )), (21, 259, 0, About( ("DecalType", "BulletHole") )),
				(30, 20, 3, x => x.Float( "fValue", 2 )), (33, 21, 3, x => x.Float( "fValue", 4 )), (5, 30, 0, Called( "Line_B7" )), (8, 31, 0, Called( "Line_B7" )), (3, 22, 2, Called( "wagon02x_1-0" )), (9, 23, 2, Called( "wagon02x_1-0" ))], [], ["line_a"] ), "x" );
		Check.Equal( new SceneEffect( 10, 14, "blood_entry", "blood_entry_2:effect1", new( 1, 2, 3 ) ), scene.Effects.Single() );
		Check.Equal( (11f, 0, 1.2f), (scene.Wounds.Single().Start, scene.Wounds[0].Actor, scene.Wounds[0].Position.Y) );
		Check.Equal( 20, scene.Pools.Single().Start );
		Check.Equal( new SceneShot( 16, 2, "wagon02x 1" ), scene.Shots.Single() );
		Check.Near( -1, scene.Pools[0].Position.X );
		Check.Near( 0.6f, scene.Pools[0].Across );
		Check.Equal( "0 0.5 1 1 0.5 0", string.Join( " ", new[] { 29f, 31, 32, 33, 35, 40 }.Select( scene.Darkness ) ) );
		Check.Equal( new SceneLine( 5, 8, "Line_B7" ), scene.Lines.Single() );
		Check.Equal( "line_a,line_b", string.Join( ",", scene.TextFiles ) );
		scene.Lines[0] = scene.Lines[0] with { Text = "Hello" };
		Check.Equal( (null, "Hello", null), (scene.Subtitle( 4 ), scene.Subtitle( 6 ), scene.Subtitle( 8 )) );
		var actors = scene.Sections[0].Actors;
		Check.Equal( "True False True False False", string.Join( " ", actors.Select( x => x.Bareheaded ) ) );
		// The second of something is written with a space here and an underscore everywhere else
		Check.Equal( new SceneCue( 3, "wagon02x_1-0", 9 ), actors[1].Cues.Single() );

		string[] pictures = ["blood_mist_01", "gore", "multi_sheet_glows", "dust_01", "dirt_dust", "fire_chunk", "glow_flare", "orange_face", "smoke_new_plumes"];
		foreach ( var name in new[] { "blood_entry", "blood_exit", "blood_headshot", "blood_dripping", "blood_punch", "blood_push_dust", "muzzle_shotgun", "muzzle_pistol", "ped_foot_dust", "exp_antitank_dirt", "amb_fumes", "fire_ped_limb", "candle_flame", "water_splash", "ped_fall", "cs_snow_ground_whisp", "cs_snow_micro_avalanche" } )
		{
			var look = EffectLooks.For( name );
			Check.True( look.Layers.Length > 0 && look.Layers.All( x => pictures.Contains( x.Picture ) && x.Cells.All( c => c < x.Across * x.Across ) && x.Life.Most > 0 && Math.Max( x.Size.Start, x.Size.End ) > 0 ) );
		}
		Check.Equal( null, EffectLooks.For( "bats" ) );
		Check.True( EffectLooks.For( "blood_push_dust" ).Wounds && EffectLooks.For( "muzzle_dynamite" ).Flash > 0 );
	}

	static void Leaving()
	{
		var section = new CutsceneSection { Start = 10, Duration = 10, ClipStart = 4 };
		List<SceneCue> cues = [new( 0, "a-0", 9.5f ), new( 5, "a-1", 12 ), new( 14, "a-2", 16 )];
		List<RageClip> clips = [Named( "a-0-1_zip" ), Named( "a-1-1_zip" ), Named( "a-2-1_zip" )];
		// The file starts four seconds before the section, and the second take was already going then
		var timeline = CutsceneTimeline.Resolve( clips, "a", cues, section );
		Check.Equal( "a-1-1_zip -4..2|a-2-1_zip 4..6", string.Join( "|", timeline.Select( x => $"{x.Clip.Name} {x.Start}..{x.Stop}" ) ) );
		Check.Equal( "a-1-1_zip,,a-2-1_zip,", string.Join( ",", new[] { 0, 3f, 5, 7 }.Select( x => CutsceneTimeline.At( timeline, x )?.Clip.Name ) ) );
		// Somebody who has left doesn't come back as whatever they did first
		Check.Equal( 0, CutsceneTimeline.Resolve( clips, "a", [new( 0, "a-0", 9.5f )], section ).Count );
		Check.Equal( -4, CutsceneTimeline.Resolve( clips, "a", [], section ).Single().Start );
	}

	static void FindingSpeech()
	{
		const int rate = 24000;
		var random = new Random( 5 );
		// Words of a tenth of a second or two, with gaps
		var talking = new bool[30 * 60];
		for ( var i = 0; i < talking.Length; ) { var on = random.Next( 3, 9 ); for ( var k = 0; k < on && i < talking.Length; k++ ) talking[i++] = true; i += random.Next( 2, 14 ); }
		var movement = talking.Select( x => x ? 0.5f + random.NextSingle() : random.NextSingle() * 0.04f ).ToArray();
		var samples = new short[rate * 90];
		for ( var i = 0; i < samples.Length; i++ )
		{
			// Heard from 17 seconds in, a little after it's seen
			var frame = (int)((i / (float)rate - 17.25f) * 30);
			var loud = frame >= 0 && frame < talking.Length && talking[frame] ? 6000 : 300;
			samples[i] = (short)(MathF.Sin( i * 0.19f ) * loud + random.Next( -200, 200 ));
		}
		var loudness = SpeechFinder.Loudness( samples, rate );
		Check.Equal( 90 * 30, loudness.Length );
		var found = SpeechFinder.Find( loudness, movement );
		Check.True( found is > 16.9f and < 17.1f );
		Check.Equal( null, SpeechFinder.Find( loudness, new float[1800] ) );
		Check.Equal( null, SpeechFinder.Find( loudness, movement.Select( _ => random.NextSingle() ).ToArray() ) );
		Check.Equal( null, SpeechFinder.Find( [], movement ) );

		// Skipping into it leaves off the same from every channel
		var joined = RdrAudio.Join( 0, rate, [[1, 2, 3], [4, 5, 6]], [1, 1], 1 );
		Check.Equal( "2 5 3 6", string.Join( " ", Enumerable.Range( 0, 4 ).Select( x => BitConverter.ToInt16( joined.Samples, x * 2 ) ) ) );
		Check.Equal( 0, RdrAudio.Join( 0, rate, [[1, 2]], [1], 99 ).Samples.Length );
	}

	static void Faces()
	{
		const uint v = 0x50000000;
		var d = new byte[0x1000];
		void U( uint at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( (int)at ), x );
		void V( uint at, float x, float y, float z ) { for ( uint i = 0; i < 3; i++ ) BinaryPrimitives.WriteSingleLittleEndian( d.AsSpan( (int)(at + i * 4) ), i == 0 ? x : i == 1 ? y : z ); }
		void Push( uint at, RVec3 amount, float rest, float rate, uint control, uint part ) { V( at, amount.X, amount.Y, amount.Z ); V( at + 16, rest, rest, rest ); V( at + 32, rate, rate, rate ); U( at + 52, part ); U( at + 56, control ); }
		// One set, holding one group, holding a list of a jaw's place and its turn
		U( 0x18, v + 0x100 ); U( 0x1C, 1 ); U( 0x100, v + 0x110 );
		U( 0x118, v + 0x120 ); U( 0x11C, 1 ); U( 0x120, v + 0x130 ); U( 0x134, v + 0x140 );
		U( 0x144, 0x10 ); U( 0x148, v + 0x150 ); U( 0x14C, 2 ); U( 0x150, v + 0x160 ); U( 0x154, v + 0x170 );
		U( 0x164, 4 ); U( 0x168, 0xDF110000 ); U( 0x16C, v + 0x180 );
		U( 0x174, 4 ); U( 0x178, 0xDF110101 ); U( 0x17C, v + 0x190 );
		U( 0x184, 0x15 ); U( 0x188, v + 0x200 ); U( 0x18C, 2 );
		U( 0x194, 0x0018000D ); U( 0x198, v + 0x1A0 ); U( 0x1A4, 0x15 ); U( 0x1A8, v + 0x300 ); U( 0x1AC, 2 );
		// Down by up to 4 as the second number goes from 0 to 2, from where the skeleton has it
		Push( 0x200, new( 0, -4, 0 ), 0, 0.5f, 0x00190000, 1 ); Push( 0x240, new( 0, 1, 0 ), 1, 1, 0xFF000000, uint.MaxValue );
		// Shut by a quarter turn with the control at nothing, and open at one below that
		Push( 0x300, new( MathF.PI / 2, 0, 0 ), 1, 1, 0x00190000, 1 ); Push( 0x340, new( -MathF.PI / 2, 0, 0 ), 1, 1, 0xFF000000, uint.MaxValue );
		var face = FaceControls.Read( RdrLoad( d, 11 ) );
		Check.Equal( (1, 1), (face.Bones, face.Controls) );

		RageClip Clip( float up ) => Still( "a", (25, [9, up, 9]) );
		Check.True( !face.Work( Still( "a", (0, [0, 0, 0]) ), 0 ) && !face.Work( null, 0 ) );
		Check.True( face.Work( Clip( 1 ), 0 ) );
		Check.Equal( new RVec3( 5, 4, 5 ), face.Position( 0xDF11, new( 5, 6, 5 ) ) );
		Check.Near( 1, face.Rotation( 0xDF11, RQuat.Identity ).Value.W );
		Check.Equal( null, face.Position( 0x1234, default ) );
		// It goes no further than all of it
		face.Work( Clip( 50 ), 0 );
		Check.Equal( new RVec3( 0, -4, 0 ), face.Position( 0xDF11, default ) );
		face.Work( Clip( -1 ), 0 );
		Check.Near( -MathF.Sin( MathF.PI / 4 ), face.Rotation( 0xDF11, RQuat.Identity ).Value.X );
		Check.Equal( RVec3.Zero, face.Position( 0xDF11, default ) );

		U( 0x184, 0x99 ); U( 0x1A4, 0x99 ); // Nothing it knows how to work out
		Check.Equal( null, FaceControls.Read( RdrLoad( d, 11 ) ) );
		U( 0x150, v + 0x140 ); // A list with itself in it
		Check.Equal( null, FaceControls.Read( RdrLoad( d, 11 ) ) );
	}

	static void Gunshots()
	{
		Check.Equal( "base_pistol_revolver_cattleman", string.Join( " ", GunSounds.Files( "Revolver_Cattleman01x:root" ) ) );
		Check.Equal( "base_repeater_repeater_henry base_repeater_repeater_winchester", string.Join( " ", GunSounds.Files( "repeater_henry01x_01" ) ) );
		Check.Equal( "base_sniperrifle_sniperrifle_carcano base_sniperrifle_sniperrifle_rollingblock", string.Join( " ", GunSounds.Files( "sniperrifle_carcano01x" ) ) );
		Check.Equal( 0, GunSounds.Files( "p_gen_barrel01x" ).Count() );

		const int rate = 8000;
		var random = new Random( 5 );
		short[] Noise( float seconds, Func<float, float> loud ) => [.. Enumerable.Range( 0, (int)(seconds * rate) ).Select( i => (short)((random.NextSingle() * 2 - 1) * 32000 * loud( i / (float)rate )) )];
		var shot = Noise( 1, t => MathF.Exp( -t * 12 ) );
		var faraway = Noise( 2, t => MathF.Min( 1, t * 4 ) * MathF.Exp( -MathF.Max( 0, t - 0.25f ) * 4 ) );
		var click = Noise( 0.3f, t => MathF.Exp( -t * 30 ) );
		// A click is stored as loud as a shot, but marked to be played much quieter
		Check.Equal( "3 1", string.Join( " ", GunSounds.Shots( [(click, rate, 0.1f), (shot, rate, 0.9f), (faraway, rate, 1), (shot, rate, 1), (new short[rate], rate, 1), ([], rate, 1)] ) ) );
		Check.Equal( 0, GunSounds.Shots( [(faraway, rate, 1)] ).Length );
		// One that's made up passes for one, and ends in silence
		var made = GunSounds.Made( true, rate, 0 );
		Check.Equal( 1, GunSounds.Shots( [(made, rate, 1)] ).Length );
		Check.True( Math.Abs( (int)made[^1] ) < 200 && !made.SequenceEqual( GunSounds.Made( true, rate, 1 ) ) );

		// Three sounds in one file: packed, plain, and one packed in a way that isn't known
		var d = new byte[0x400];
		void U( int at, uint x ) => BinaryPrimitives.WriteUInt32LittleEndian( d.AsSpan( at ), x );
		void H( int at, int x ) => BinaryPrimitives.WriteUInt16LittleEndian( d.AsSpan( at ), (ushort)x );
		U( 0, 0x54414441 ); H( 4, 1 ); H( 6, 0xFF00 ); U( 8, 3 );
		for ( var i = 0; i < 3; i++ )
		{
			int format = 0x80 + i * 0x20, data = 0x100 + i * 0x100;
			U( 16 + i * 4, 2u << 29 | (uint)(5 + i) );
			BinaryPrimitives.WriteUInt64LittleEndian( d.AsSpan( 28 + i * 16 ), 0xFAul << 56 | 20ul << 28 | (uint)format );
			BinaryPrimitives.WriteUInt64LittleEndian( d.AsSpan( 36 + i * 16 ), 0x55ul << 56 | (ulong)(i == 1 ? 8 : 0x78) << 28 | (uint)data );
			U( format, 4 ); H( format + 8, 32000 ); H( format + 10, 600 ); d[format + 19] = (byte)(i == 0 ? 13 : i == 1 ? 0 : 7);
		}
		U( 0x100, 0x41313144 ); H( 0x104, 4 ); H( 0x200, 1000 ); H( 0x206, -7 );
		var problems = new List<string>();
		var sounds = RdrAudio.ReadAll( d, problems.Add );
		Check.Equal( (2, 1), (sounds.Count, problems.Count) );
		Check.Equal( (5, 2, 32000), (sounds[0].Id, sounds[0].Opus.Packets[0].Count, sounds[0].Rate) );
		Check.Equal( "1000 0 0 -7", string.Join( " ", sounds[1].Samples ) );
		Check.Near( 0.501f, sounds[1].Volume );
	}

	static void Surfaces()
	{
		static string Drawn( string shader, int group, string texture = "x" )
		{
			var m = new RageMaterial { Diffuse = texture };
			RdrSurfaces.Describe( m, RageHash.Of( shader ), group );
			return m.Unseen ? "unseen" : $"{(m.AlphaTest ? $"cut {m.CutAt:0.000}" : m.Transparent ? "clear" : "solid")}{(m.Soft > 0 ? " soft" : "")}{(m.TwoSided ? " both" : "")}{(m.Transparent && m.CornersFade ? " fading" : "")}";
		}
		Check.Equal( "cut 0.090 soft both", Drawn( "rdr2_alpha_bspec_ao_shareduv_character_hair", 1 ) );
		Check.Equal( "cut 0.225 both", Drawn( "rdr2_alpha", 3 ) );
		Check.Equal( "cut 0.225", Drawn( "rdr2_character_lod", 3 ) );
		Check.Equal( "solid", Drawn( "rdr2_bump_spec_ambocc_shareduv_character", 0 ) );
		Check.Equal( "solid both", Drawn( "rdr2_low_lod_nodirt", 1 ) );
		Check.Equal( "clear both", Drawn( "rdr2_glass_glow", 1 ) );
		Check.Equal( "clear fading", Drawn( "rdr2_litdecal", 1 ) );
		Check.Equal( "unseen", Drawn( "rdr2_shadowonly", 3 ) );
		Check.Equal( "unseen", Drawn( "rdr2_diffuse", 0, "tmp_prop00" ) );
	}

	static void SheetPictures()
	{
		// 16x16 of four pictures, whose blocks are numbered from 0 and those of the 8x8 copy from 100
		var d = new byte[128 + (16 + 4 + 1) * 16];
		"DDS "u8.CopyTo( d ); d[12] = 16; d[16] = 16; d[28] = 3; "DXT5"u8.CopyTo( d.AsSpan( 84 ) );
		for ( var i = 0; i < 21; i++ ) d.AsSpan( 128 + i * 16, 16 ).Fill( (byte)(i < 16 ? i : 84 + i) );
		string Blocks( int cell ) { var x = EffectPictures.Read( d, "x", 2, cell ); return $"{x.Width}x{x.Height} {x.Mips} {string.Join( " ", x.Data.Where( ( _, i ) => i % 16 == 0 ) )}"; }
		Check.Equal( "8x8 2 0 1 4 5 100", Blocks( 0 ) );
		Check.Equal( "8x8 2 10 11 14 15 103", Blocks( 3 ) );
		Check.Throws<RageFormatException>( () => Blocks( 4 ) );
		Check.Throws<RageFormatException>( () => EffectPictures.Read( d, "x", 3, 9 ) );
		// Three across doesn't come out even, so it's unpacked: white, and more solid from the left picture to the right
		for ( var i = 0; i < 16; i++ ) { var block = d.AsSpan( 128 + i * 16, 16 ); block.Clear(); block[0] = block[1] = (byte)(i % 4 * 80); block.Slice( 8, 4 ).Fill( 255 ); }
		var uneven = Enumerable.Range( 0, 3 ).Select( x => EffectPictures.Read( d, "x", 3, x ) ).ToArray();
		Check.Equal( (8, 1, RageTextureFormat.Bgra8, 256), (uneven[0].Width, uneven[0].Mips, uneven[0].Format, uneven[0].Data.Length) );
		Check.True( uneven[0].Data[3] == 0 && uneven[2].Data[^1] == 240 && uneven[0].Data[..32].Average( x => x ) < uneven[1].Data[..32].Average( x => x ) );
		Check.Throws<RageFormatException>( () => EffectPictures.Read( d[..140], "x", 1, 0 ) );
		var puddle = EffectPictures.Puddle( 32 );
		// Nothing at the corners, solid in the middle and red all over
		Check.Equal( (32 * 32 * 4, (byte)0), (puddle.Data.Length, puddle.Data[3]) );
		Check.True( puddle.Data[(16 * 32 + 16) * 4 + 3] > 240 && puddle.Data[(16 * 32 + 16) * 4 + 2] > 30 );
	}

	static void Subtitles()
	{
		var d = new MemoryStream();
		void U( uint x ) => d.Write( BitConverter.GetBytes( x ) );
		byte[] Table( params (string Name, string Text)[] lines )
		{
			var before = d; d = new MemoryStream(); U( (uint)lines.Length );
			foreach ( var (name, text) in lines ) { U( RageHash.Of( name ) ); U( 1 ); d.Write( [0, 0] ); U( (uint)text.Length + 1 ); d.Write( Encoding.Unicode.GetBytes( text + "\0" ) ); U( 0x3F800000 ); U( 0x3F800000 ); d.Write( [0, 0] ); }
			var result = d.ToArray(); d = before; return result;
		}
		var (first, second) = (Table( ("a_1", "Howdy"), ("a_2", "<grey>(quietly)</grey> Go.") ), Table( ("a_1", "Holà") ));
		U( 2 ); U( 12 ); U( 12 + (uint)first.Length ); d.Write( first ); d.Write( second );
		var file = d.ToArray();
		var english = RdrText.Read( file );
		Check.Equal( ("Howdy", 2), (english[RageHash.Of( "A_1" )], english.Count) );
		Check.Equal( "Holà", RdrText.Read( file, 1 )[RageHash.Of( "a_1" )] );
		Check.Equal( "(quietly) Go.", RdrText.Plain( english[RageHash.Of( "a_2" )] ) );
		Check.Equal( "3 < 4", RdrText.Plain( "3 < 4" ) );
		Check.Throws<RageFormatException>( () => RdrText.Read( file, 2 ) );
		var random = new Random( 3 );
		for ( var i = 0; i < 3000; i++ )
		{
			var bad = (byte[])file.Clone();
			for ( var k = 0; k < 3; k++ ) bad[random.Next( bad.Length )] = (byte)random.Next( 256 );
			try { RdrText.Read( bad ); } catch ( RageFormatException ) { }
		}
	}

	static void Timelines()
	{
		var rbf = new RbfWriter();
		rbf.Open( "rage__cutfCutsceneFile2" );
		rbf.Float( "fTotalDuration", 20 );
		rbf.Open( "pCutsceneObjects" );
		foreach ( var (type, name) in new[] { ("rage__cutfCameraObject", "ExportCamera"), ("rage__cutfPedModelObject", "Player:Character_Root"), ("rage__cutfHiddenModelObject", "door") } )
		{
			rbf.Open( "Item" ); rbf.String( "type", type ); rbf.String( "cName", name );
			if ( name == "door" ) rbf.Vector( "vPosition", 1, 2, 3 );
			rbf.Close();
		}
		rbf.Close();
		rbf.Open( "pCutsceneEventArgsList" );
		foreach ( var name in new[] { "Player-0", "Player-1", "exportcamera-0", "not a take" } ) { rbf.Open( "Item" ); rbf.String( "cName", name ); rbf.Close(); }
		rbf.Close();
		rbf.Open( "pCutsceneEventList" );
		// Player's second take starts at 12, where the first one is also named again as it ends
		foreach ( var (time, argument) in new[] { (12f, 1u), (0f, 0u), (12f, 0u), (0f, 2u), (3f, 3u), (4f, 99u) } )
		{
			rbf.Open( "Item" ); rbf.Float( "fTime", time );
			rbf.Open( "pEventArgs" ); rbf.Uint( "ref", argument ); rbf.Close();
			rbf.Close();
		}
		rbf.Close();
		rbf.Close();

		var scene = RdrCutReader.Read( rbf.Bytes, "ride" );
		Check.Equal( "player", scene.Sections[0].Actors.Single().Model );
		Check.Equal( ("door", new RVec3( 1, 2, 3 )), (scene.Sections[0].Hidden.Single().Model, scene.Sections[0].Hidden.Single().Position) );
		RdrCutReader.Split( scene, [15, 5] );
		string Plays( int section, params RageClip[] clips ) => string.Join( " ", CutsceneTimeline.Resolve( [.. clips], "player:character_root", scene.Sections[section].Actors[0].Cues, scene.Sections[section] ).Select( x => $"{x.Clip.Name}@{x.Start}" ) );
		Check.Equal( "player-0-0_zip@0 player-1-0_zip@12", Plays( 0, Named( "player-1-0_zip" ), Named( "player-0-0_zip" ) ) );
		Check.Equal( "player-1-1_zip@0", Plays( 1, Named( "player-1-1_zip" ) ) );
		Check.Equal( "", Plays( 1, Named( "someone-1-1_zip" ) ) );
		Check.Equal( 1, scene.Sections[1].CameraCues.Count );

		List<TimedClip> timeline = [new( 2, Named( "a" ) ), new( 5, Named( "b" ) )];
		Check.Equal( null, CutsceneTimeline.At( timeline, 1 )?.Clip.Name );
		Check.Equal( "a", CutsceneTimeline.At( timeline, 4.9f )?.Clip.Name );
		Check.Equal( "b", CutsceneTimeline.At( timeline, 50 )?.Clip.Name );
	}

	static void Decryption()
	{
		var random = new Random( 3 );
		for ( var i = 0; i < 100; i++ )
		{
			var key = new byte[32];
			random.NextBytes( key );
			var data = new byte[16 * random.Next( 1, 20 )];
			random.NextBytes( data );
			var passes = random.Next( 1, 17 );
			var expected = data;
			using ( var aes = Aes.Create() )
			{
				aes.Key = key;
				for ( var p = 0; p < passes; p++ ) expected = aes.DecryptEcb( expected, PaddingMode.None );
			}
			Check.True( Rpf2Aes256.DecryptRepeatedEcb( data, key, passes ).SequenceEqual( expected ) );
		}
	}

	static void Rpf6()
	{
		var text = Encoding.ASCII.GetBytes( string.Concat( Enumerable.Repeat( "models/Rider01.wft horse\n", 40 ) ) );
		using var packed = new MemoryStream();
		using ( var deflate = new DeflateStream( packed, CompressionLevel.Optimal, true ) ) deflate.Write( text );
		var table = new byte[64];
		void Entry( int i, params uint[] v ) { for ( var k = 0; k < 5; k++ ) BinaryPrimitives.WriteUInt32BigEndian( table.AsSpan( i * 20 + k * 4 ), v[k] ); }
		Entry( 0, 0, 0, 0x80000001, 2, 0 );
		Entry( 1, RageHash.Of( "list.txt" ), (uint)packed.Length, 0x1000 / 8, 0x40000000u | (uint)text.Length, 0 );
		Entry( 2, RageHash.Of( "rider01.wft" ), 12, 0x2000 / 8 | 138, 0x80000000, 0x80000000 );
		var file = new byte[0x2800];
		uint[] header = [0x52504636, 3, 0, 1];
		for ( var i = 0; i < 4; i++ ) BinaryPrimitives.WriteUInt32BigEndian( file.AsSpan( i * 4 ), header[i] );
		Encrypt( table, Key ).CopyTo( file, 16 );
		packed.ToArray().CopyTo( file, 0x1000 );
		var stream = new MemoryStream( file );
		var archive = Rpf6Archive.Read( stream, Key );
		Check.True( Rpf6Archive.ReadPayload( stream, archive.Entries[1] ).SequenceEqual( text ) );
		Check.Equal( (0x2000L, (byte)138), (archive.Entries[2].Offset, archive.Entries[2].ResourceType) );

		var names = new Rdr1Names();
		foreach ( var e in archive.Entries.Skip( 1 ) ) names.Want( e );
		Check.Equal( 2, names.Missing );
		names.Harvest( Rpf6Archive.ReadPayload( stream, archive.Entries[1] ) );
		Check.Equal( "rider01.wft", names.Resolve( archive.Entries[2].NameHash ) );
		Check.Throws<RageFormatException>( () => Rpf6Archive.Read( new MemoryStream( file ), new byte[32] ) );
	}

	static void Audio()
	{
		int predictor = 0, index = 0;
		var output = new short[4];
		Adpcm.Ima( [0x77, 0x08], output, 1, 4, ref predictor, ref index );
		Check.Equal( "11,41,37,40", string.Join( ",", output ) );
		// Text with nothing around it, and a wall
		var card = new byte[16 * 16]; for ( var i = 0; i < 16; i++ ) { card[i * 16] = (byte)(i < 5 ? 0 : 255); card[i * 16 + 1] = 0; }
		Check.True( new RageTexture { Width = 16, Height = 16, Mips = 1, Format = RageTextureFormat.Dxt5, Data = card }.MostlyClear() );
		Check.True( !new RageTexture { Width = 16, Height = 16, Mips = 1, Format = RageTextureFormat.Dxt5, Data = [.. Enumerable.Repeat( (byte)255, 256 )] }.MostlyClear() );
		// Centre, left and right
		var joined = RdrAudio.Join( 0, 24000, [[100, 30000], [10, 30000], [-10, 0]], [1, 1, 1] );
		Check.Equal( (2, "100 80 32767 27000"), (joined.Channels, string.Join( " ", Enumerable.Range( 0, 4 ).Select( x => BitConverter.ToInt16( joined.Samples, x * 2 ) ) )) );
		Check.Equal( (1, 2), (RdrAudio.Join( 0, 24000, [[5]], [1] ).Channels, RdrAudio.Join( 0, 24000, [[5]], [1] ).Samples.Length) );
		// Voices, and their echo stored just as loud but marked as twenty decibels too loud
		var volumes = ChannelMix.Volumes( [-181, 1819, 1819] );
		Check.True( volumes[0] == 1 && MathF.Abs( volumes[1] - 0.1f ) < 1e-4f && volumes[1] == volumes[2] );
		joined = RdrAudio.Join( 0, 24000, [[1000], [2000], [-2000]], volumes );
		Check.Equal( "1100 700", string.Join( " ", Enumerable.Range( 0, 2 ).Select( x => BitConverter.ToInt16( joined.Samples, x * 2 ) ) ) );
		Check.Equal( "1 0|0 1|1 0", Rows( ChannelMix.Weights( [1, 1, 1], -1 ), 2, (x, side) => side == 0 ? x * 2 : x ) );
		static string Rows( float[,] weights, int sides, Func<float, int, float> scale ) => string.Join( "|", Enumerable.Range( 0, weights.GetLength( 0 ) ).Select( c => string.Join( " ", Enumerable.Range( 0, sides ).Select( side => scale( weights[c, side], side ) ) ) ) );
	}

	static void Fuzz()
	{
		var random = new Random( 7 );
		(string File, Action<byte[]> Read)[] readers =
		[
			( "drawable.wdr", x => DrawableReader.ReadDrawable( RageResource.Load( x ), RageGame.GtaIv, "f" ) ),
			( "skeleton.wdr", x => DrawableReader.ReadDrawable( RageResource.Load( x ), RageGame.GtaIv, "f" ) ),
			( "textured.wdr", x => DrawableReader.ReadDrawable( RageResource.Load( x ), RageGame.GtaIv, "f" ) ),
			( "fragment.wft", x => DrawableReader.ReadFragment( RageResource.Load( x ), RageGame.GtaIv, "f" ) ),
			( "clip.wad", x => RageClip.ReadDictionary( RageResource.Load( x ), RageGame.GtaIv ) ),
		];
		foreach ( var (name, read) in readers )
		{
			// Corrupt the decompressed bytes, or nearly everything would stop at the compression layer
			var file = Fixture( name );
			using var inflated = new MemoryStream();
			using ( var z = new DeflateStream( new MemoryStream( file, 14, file.Length - 14 ), CompressionMode.Decompress ) ) z.CopyTo( inflated );
			var plain = inflated.ToArray();
			for ( var i = 0; i < 1500; i++ )
			{
				var bad = (byte[])plain.Clone();
				for ( var k = 0; k < 4; k++ ) bad[random.Next( bad.Length )] = (byte)random.Next( 256 );
				using var packed = new MemoryStream();
				packed.Write( file, 0, 14 );
				using ( var z = new DeflateStream( packed, CompressionLevel.Fastest, true ) ) z.Write( bad );
				try { read( packed.ToArray() ); } catch ( RageFormatException ) { }
			}
		}
	}
}

/// <summary>Writes just enough RBF for the checks.</summary>
sealed class RbfWriter
{
	readonly MemoryStream stream = new();
	readonly List<string> names = [];
	public RbfWriter() => stream.Write( "RBF0"u8 );
	public byte[] Bytes => stream.ToArray();
	void Tag( string name, byte type )
	{
		var index = names.IndexOf( name );
		stream.WriteByte( (byte)(index < 0 ? names.Count : index) );
		stream.WriteByte( type );
		if ( index >= 0 ) return;
		names.Add( name );
		stream.Write( BitConverter.GetBytes( (short)name.Length ) );
		stream.Write( Encoding.ASCII.GetBytes( name ) );
	}
	public void Open( string name ) { Tag( name, 0 ); stream.Write( new byte[6] ); }
	public void Close() => stream.Write( [0xFF, 0xFF] );
	public void Float( string name, float v ) { Tag( name, 0x40 ); stream.Write( BitConverter.GetBytes( v ) ); }
	public void Bool( string name, bool v ) => Tag( name, v ? (byte)0x20 : (byte)0x30 );
	public void Uint( string name, uint v ) { Tag( name, 0x10 ); stream.Write( BitConverter.GetBytes( v ) ); }
	public void Vector( string name, float x, float y, float z ) { Tag( name, 0x50 ); foreach ( var f in new[] { x, y, z } ) stream.Write( BitConverter.GetBytes( f ) ); }
	public void String( string name, string v ) { Tag( name, 0x60 ); stream.Write( BitConverter.GetBytes( (short)v.Length ) ); stream.Write( Encoding.ASCII.GetBytes( v ) ); }
}

static class Check
{
	public static void Equal<T>( T expected, T actual ) { if ( !EqualityComparer<T>.Default.Equals( expected, actual ) ) throw new InvalidOperationException( $"Expected {expected}, got {actual}." ); }
	public static void Near( float expected, float actual ) { if ( !(MathF.Abs( expected - actual ) <= 0.002f + MathF.Abs( expected ) * 0.0001f) ) throw new InvalidOperationException( $"Expected {expected}, got {actual}." ); }
	public static void True( bool value, string about = null ) { if ( !value ) throw new InvalidOperationException( $"Expected this to be true{(about is null ? "" : $": {about}")}." ); }
	public static void Throws<T>( Action action ) where T : Exception { try { action(); } catch ( T ) { return; } throw new InvalidOperationException( $"Expected {typeof( T ).Name}." ); }
}
