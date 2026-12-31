using System.Text;
using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.World;
using RageMounts.Core.Driving;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Rdr2;

/// <summary>Small, synthetic regression cases for the tracker changes.</summary>
static class TrackerChecks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "BUG-003 / A single kerb cannot raise the chassis, and a hard hit has a limit", Impact ),
		( "BUG-009 / Texture comparisons use both dimensions and skip broken sizes", Sizes ),
		( "BUG-009 / Nearby components replace the proxy even under reduced detail", Near ),
		( "BUG-012 / GTA IV clothing follows the fragment bone order and bind pose", Pedestrian ),
		( "BUG-013 / A loose chain stays distinct from a face or main skeleton bone", Cloth ),
		( "BUG-014 / The insert owns its fades and clips retain their original start", Insert ),
		( "BUG-017 / Bill takes priority over a named intro or a nearby farewell", Fort ),
		( "SUG-001 / Honor signs exclude backing images and distinguish gain from loss", Honor ),
		( "BUG-013 / An existing beard keeps its own tint and follows the head when a tag is missing", Beard ),
		( "BUG-018 / Available epilogue variants displace matching map groups only", Epilogue ),
		( "BUG-020 / GTA IV clock tags change at section boundaries", LibertyClock ),
		( "BUG-020 / RDR1 accepts fractional hours and ignores invalid clocks", FrontierClock ),
		( "BUG-021 / All top directions select the single right-hand holster", Holsters )
	];

	static void Impact()
	{
		Check.Equal( 0f, CarHandling.ImpactLift( 4, 1, 12 ) );
		Check.Equal( 0f, CarHandling.ImpactLift( 6, 2, 16 ) );
		Check.Equal( 5f, CarHandling.ImpactLift( 4, 2, 10 ) );
		Check.Equal( 8f, CarHandling.ImpactLift( 4, 4, 120 ) );
		Check.Equal( 0f, CarHandling.ImpactLift( 4, 4, float.NaN ) );
	}

	static void Sizes()
	{
		static long Area( int w, int h ) => new RageTexture { Width = w, Height = h }.Area;
		Check.Equal( true, Area( 512, 1024 ) > Area( 1024, 128 ) );
		Check.Equal( 0L, Area( -1, -1 ) );
		Check.Equal( 0L, Area( 2048, 0 ) );
		Check.Equal( 4294967296L, Area( 65536, 65536 ) );
	}

	static void Beard()
	{
		static Piece8 Piece( string model ) => new( RageHash.Of( model ), 123, 0, 0, 0, 0, 0, 0 );
		var chin = Piece( "player_zero_beard_shv_chin_000_03" );
		var outfit = Face8.Finish( "player_zero", new( 1, [Piece( "player_zero_head_000" ), chin], [] ) );
		Check.Equal( 3, outfit.Pieces.Count( Face8.IsBeard ) );
		Check.Equal( chin, outfit.Pieces.Single( x => x.Drawable == chin.Drawable ) );
		var rig = new RageSkeleton { Bones = [new() { Name = "root", Id = 1 }, new() { Name = "SKEL_Head", Id = 2, Parent = 0 }] };
		var mesh = new RageMesh();
		var part = new RageModel { Tags = [1, 999], Lods = [[mesh]] };
		PedParts8.AttachBeard( rig, null, [part] );
		var fitted = PedParts8.Fit( [part], rig, 8 );
		Check.Equal( "SKEL_Head", fitted.Bones[mesh.Bone].Name );
	}

	static void Epilogue()
	{
		static uint H( string name ) => RageHash.Of( name );
		var latest = Start8.Epilogue( [H( "bee_01_house_stage05" ), H( "bee_01_house_stage03" )] );
		Check.Equal( true, latest.Contains( H( "bee_01_house_stage05" ) ) );
		Check.Equal( false, latest.Contains( H( "bee_01_house_stage03" ) ) );
		Check.Equal( false, latest.Contains( H( "bee_01_shack_stage01_lod" ) ) );
		Check.Equal( false, latest.Contains( H( "hso_arthur_mid" ) ) );
		Check.Equal( true, latest.Contains( H( "bra_mansion_01" ) ) );
		Check.Equal( true, Start8.Epilogue( [] ).Contains( H( "bee_01_shack_stage01" ) ) );
		Check.Equal( true, Start8.Pieces.Contains( H( "hso_arthur_mid" ) ) );
	}

	static void LibertyClock()
	{
		var scene = GtaCutReader.Read( Encoding.ASCII.GetBytes( "[CLOCK]\n05:30\n[SECTION_START]\n[DURATION]\n1000\n[SECTION_END]\n[TIME_OF_DAY]\n20,15\n[WEATHER]\nRAIN\n[SECTION_START]\n[SECTION_END]" ), "clock" );
		Check.Equal( ((float?)5.5f, 0u), scene.SkyAt( 0.5f ) );
		Check.Equal( ((float?)20.25f, RageHash.Of( "rain" )), scene.SkyAt( 1 ) );
	}

	static void FrontierClock()
	{
		static CutsceneDescription Read( float hour ) => RdrCutReader.Read( new RbfNode { Children = [new() { Name = "fTimeOfDay", Value = hour }, new() { Name = "cWeather", Value = "CLEAR" }] }, "weather" );
		Check.Equal( ((float?)4.5f, RageHash.Of( "clear" )), Read( 4.5f ).SkyAt( 0 ) );
		Check.Equal( ((float?)null, RageHash.Of( "clear" )), Read( 24 ).SkyAt( 0 ) );
	}

	static void Near()
	{
		var map = new WorldMap
		{
			ZUp = true, Roots = [0],
			Kinds = [new() { Radius = 20, IsFar = true }, new() { Radius = 2 }],
			Nodes = (WorldNode[])[new() { Kind = 0, Radius = 20, Reach = 300, Apart = true, First = 1, Count = 1, Split = 10 },
				new() { Kind = 1, Radius = 2, Middle = new( 18, 0, 0 ), Reach = 12 }]
		}.Sorted();
		var look = new WorldLook( map, frontier: true );
		look.Look( new( 25, 0, 0 ), new( -1, 0, 0 ), 0.5f, [WorldState.Ready, WorldState.Missing] );
		Check.Equal( true, look.Wanted.ContainsKey( 1 ) && look.Shown.Contains( 0 ) );
		look.Look( new( 25, 0, 0 ), new( -1, 0, 0 ), 0.5f, [WorldState.Ready, WorldState.Ready] );
		Check.Equal( true, look.Shown.Contains( 1 ) && !look.Shown.Contains( 0 ) );
	}

	static void Pedestrian()
	{
		var mesh = new RageMesh { Skinned = true, Vertices = (RageVertex[])[new() { Bone0 = 1, Weight0 = 255, Position = new( 1, 0, 0 ) }] };
		var component = new RageSkeleton { Bones = [new() { Name = "Char" }, new() { Name = "Char_Head", Parent = 0, Position = new( 1, 0, 0 ) }] };
		var wearer = new RageSkeleton { Bones = [new() { Name = "Char" }, new() { Name = "Char_Spine", Parent = 0 }, new() { Name = "Char_Head", Parent = 1, Position = new( 0, 0, 2 ) }] };
		PedParts.Fit( new RageModel { Skeleton = component, Lods = [[mesh]] }, wearer );
		Check.Equal( (byte)2, mesh.Vertices[0].Bone0 );
		Check.Equal( new RVec3( 0, 0, 2 ), mesh.Vertices[0].Position );
	}

	static void Cloth()
	{
		Check.Equal( true, PedParts8.Loose( "coat_tail" ) > 0 && PedParts8.Loose( "satchel" ) > 0 );
		Check.Equal( 0f, PedParts8.Loose( "FACIAL_beard" ) );
		Check.Equal( 0f, PedParts8.Loose( "SKEL_Spine1" ) );
	}

	static void Insert()
	{
		var scene = new CutsceneDescription { Sections = [new() { Duration = 2 }, new() { Start = 2, Duration = 2 }], Fades = [new( 1, 0, true ), new( 2, 0, false )] };
		scene.Insert( new() { Sections = [new() { Duration = 3 }], Fades = [new( 2, 0, true )] }, 1 );
		Check.Equal( 0f, scene.Darkness( 3 ) );
		Check.Equal( 1f, scene.Darkness( 4.5f ) );
		Check.Equal( 0f, scene.Darkness( 5 ) );
		var part = scene.Sections[2];
		part.ContinuousCues = true;
		var clips = CutsceneTimeline.Resolve( [new RageClip { Name = "move", Hash = RageHash.Of( "move" ) }], "move", [new( 4, "move", 6 )], part );
		Check.Equal( -1f, clips.Single().Start );
	}

	static void Fort()
	{
		var gate = new RVec3( 200, 0, 0 );
		static CutsceneDescription Read( string name ) => new() { Sections = [new() { Offset = new( 200, 0, 0 ), Actors = [new() { Model = name == "intro_final" ? "cs_billwilliamson" : "jake" }] }] };
		Check.Equal( "intro_final", RdrCutReader.Confrontation( ["intro_b_seq", "intro01_cs02", "intro_final"], Read, gate ) );
		Check.Equal( true, RdrCutReader.Confrontation( ["intro01_cs02"], Read, gate ) is null );
	}

	static void Honor()
	{
		Check.Equal( RedDial.HonorUp, RedDial.HonorPart( "hud_honor_positive" ) );
		Check.Equal( RedDial.HonorDown, RedDial.HonorPart( "HONOUR_LOSS" ) );
		Check.Equal( true, RedDial.HonorPart( "honor_high_bar" ) is null );
	}

	static void Holsters()
	{
		Check.Equal( RedDial.Hip, RedDial.Towards( 0, -1 ) );
		Check.Equal( RedDial.Hip, RedDial.Towards( -1, -1 ) );
		Check.Equal( RedDial.Hip, RedDial.Towards( 1, -1 ) );
		Check.Equal( 6, Enumerable.Range( 0, RedDial.Slots ).Select( i => RedDial.Part( i ).Name ).Distinct().Count() );
	}
}
