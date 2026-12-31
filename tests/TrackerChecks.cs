using System.Text;
using RageMounts.Core;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Driving;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Rdr2;

/// <summary>Small, synthetic regression cases for the v40 tracker changes.</summary>
static class TrackerChecks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "BUG-003 / A single kerb cannot raise the chassis, and a hard hit has a limit", Impact ),
		( "BUG-009 / Texture comparisons use both dimensions and skip broken sizes", Sizes ),
		( "BUG-013 / An existing beard keeps its own tint and follows the head when a tag is missing", Beard ),
		( "BUG-018 / Available epilogue variants displace matching map groups only", Epilogue ),
		( "BUG-020 / GTA IV clock tags change at section boundaries", LibertyClock ),
		( "BUG-020 / RDR1 accepts fractional hours and ignores invalid clocks", FrontierClock ),
		( "BUG-021 / Pair, left and right are distinct directions", Holsters )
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
		Check.Equal( 1, outfit.Pieces.Count( Face8.IsBeard ) );
		Check.Equal( chin, outfit.Pieces.Single( Face8.IsBeard ) );
		var rig = new RageSkeleton { Bones = [new() { Name = "root", Id = 1 }, new() { Name = "SKEL_Head", Id = 2, Parent = 0 }] };
		var mesh = new RageMesh();
		var part = new RageModel { FallbackBone = 2, Tags = [999], Lods = [[mesh]] };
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

	static void Holsters()
	{
		Check.Equal( RedDial.Pair, RedDial.Towards( 0, -1 ) );
		Check.Equal( RedDial.OffHand, RedDial.Towards( -1, -1 ) );
		Check.Equal( RedDial.Hip, RedDial.Towards( 1, -1 ) );
		Check.Equal( 8, Enumerable.Range( 0, RedDial.Slots ).Select( i => RedDial.Part( i ).Name ).Distinct().Count() );
	}
}
