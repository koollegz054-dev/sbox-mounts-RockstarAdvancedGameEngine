using System.Buffers.Binary;
using System.Text;
using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Core.Missions;
using RageMounts.Core.World;

/// <summary>Checks for what the missions are made of: the game's texts, its conversations and the way to somewhere, all made up here.</summary>
static class MissionChecks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "GTA IV's texts are found by their labels", Texts ),
		( "Colours, new lines and buttons are taken out of them", Marks ),
		( "RDR1's own marks read the same as GTA IV's", Tags ),
		( "Words of several colours fit in rows", Rows ),
		( "A conversation knows who says what, and when nobody does", Talks ),
		( "The way there keeps to the lanes and is followed", Routes )
	];

	/// <summary>A file of texts with a few parts, laid out as the game's are.</summary>
	static byte[] Written( params (string Part, (string Label, string Text)[] Texts)[] parts )
	{
		var file = new List<byte>();
		void Number( int value ) { var b = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian( b, value ); file.AddRange( b ); }
		void Name( string text ) => file.AddRange( Encoding.Latin1.GetBytes( text.PadRight( 8, '\0' ) ) );
		file.AddRange( [4, 0, 16, 0] );
		file.AddRange( "TABL"u8.ToArray() );
		Number( parts.Length * 12 );
		var bodies = parts.Select( ( x, i ) =>
		{
			var (keys, data) = (new List<byte>(), new List<byte>());
			foreach ( var (label, text) in x.Texts )
			{
				var b = new byte[8];
				BinaryPrimitives.WriteInt32LittleEndian( b, data.Count );
				BinaryPrimitives.WriteUInt32LittleEndian( b.AsSpan( 4 ), RageHash.Of( label ) );
				keys.AddRange( b );
				data.AddRange( Encoding.Unicode.GetBytes( text + '\0' ) );
			}
			byte[] Size( int n ) { var b = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian( b, n ); return b; }
			byte[] all = [.. "TKEY"u8, .. Size( keys.Count ), .. keys, .. "TDAT"u8, .. Size( data.Count ), .. data];
			// Only the first goes without its name
			return i == 0 ? all : [.. Encoding.Latin1.GetBytes( x.Part.PadRight( 8, '\0' ) ), .. all];
		} ).ToArray();
		var at = 12 + parts.Length * 12;
		for ( var i = 0; i < parts.Length; i++ ) { Name( parts[i].Part ); Number( at ); at += bodies[i].Length; }
		foreach ( var body in bodies ) file.AddRange( body );
		return [.. file];
	}

	static void Texts()
	{
		var file = Written( ("MAIN", [("TITLE", "A drive")]), ("DRIVE", [("GOAL", "Go ~y~home."), ("WHY", "~r~It's gone.")]), ("OTHER", [("SECRET", "Not asked for")]) );
		var texts = new GameTexts( file, "main", "DRIVE" );
		Check.Equal( 3, texts.Count );
		Check.Equal( "A drive", texts["TITLE"] );
		Check.Equal( "Go ~y~home.", texts["goal"] );
		Check.True( texts["SECRET"] is null && texts["NOTHING"] is null, "a text that isn't there came from somewhere" );
		Check.Throws<RageFormatException>( () => new GameTexts( new byte[64], "MAIN" ) );
		for ( var cut = 0; cut < file.Length; cut += 3 ) try { _ = new GameTexts( file[..cut], "MAIN", "DRIVE" ); } catch ( RageFormatException ) { }
	}

	static void Marks()
	{
		var words = Wording.Read( "~s~Drive to ~y~somebody's place.~s~ Now!~n~Please" );
		Check.Equal( "s|Drive to ,y|somebody's place.,s| Now!\nPlease", string.Join( ',', words.Select( x => $"{x.Colour}|{x.Text}" ) ) );
		var button = Wording.Read( "~s~Press ~INPUT_GO~ to go.", x => x == "INPUT_GO" ? "W" : null );
		Check.Equal( "Press W to go.", string.Concat( button.Select( x => x.Text ) ) );
		Check.True( button[1].Colour == 'h', "the button doesn't stand out" );
		Check.True( Wording.Read( "Press ~INPUT_STOP~.", _ => null ) is null, "a text about a button nobody has was kept" );
		Check.Equal( "Hello there, you", Wording.Plain( "~z~Hello  there,~c~ you" ) );
		Check.Equal( "It costs ~5", Wording.Plain( "It costs ~5" ) );
	}

	static void Tags()
	{
		var texts = new GameTexts( new Dictionary<uint, string>
		{
			[RageHash.Of( "GOAL" )] = "Follow <blue>somebody</blue> there.", [RageHash.Of( "HOW" )] = "Tap {@HORSE.GO} to go.", [RageHash.Of( "LESS" )] = "1 < 2 {", [RageHash.Of( "BIG" )] = "<b>Run</b>"
		} );
		Check.Equal( 4, texts.Count );
		Check.Equal( "s|Follow ,b|somebody,s| there.", string.Join( ',', Wording.Read( texts["goal"] ).Select( x => $"{x.Colour}|{x.Text}" ) ) );
		Check.Equal( "Tap W to go.", string.Concat( Wording.Read( texts["HOW"], x => x == "HORSE.GO" ? "W" : null ).Select( x => x.Text ) ) );
		Check.Equal( "1 < 2 {", Wording.Plain( texts["LESS"] ) );
		Check.Equal( "Run", Wording.Plain( texts["BIG"] ) );
	}

	static void Rows()
	{
		// Every letter is as wide as one, and so is a space
		var rows = Wording.Rows( Wording.Read( "~s~Drive to ~y~the red house~s~, then wait.~n~Go" ), x => x.Length, 1, 16 );
		Check.Equal( "Drive to|the red/house|, then/wait./Go", string.Join( '/', rows.Select( r => string.Join( '|', r.Words.Select( x => x.Text ) ) ) ) );
		Check.Near( 9, rows[0].Words[1].At );
		// A comma goes right up to what it belongs to
		Check.Near( 5, rows[1].Words[1].At );
		foreach ( var (_, wide) in rows ) Check.True( wide <= 16, $"a row is {wide} wide" );
		Check.Equal( 0, Wording.Rows( [], x => x.Length, 1, 10 ).Count );
	}

	static void Talks()
	{
		var texts = new GameTexts( Written( ("MAIN", [
			("TALKSL", "010100000"), ("TALK_1A", "T_AA"), ("TALK_1", "~z~Where are we?"), ("TALK_2A", "SFX_PAUSE_1500"), ("TALK_3A", "T_AB"), ("TALK_3", "~z~~c~Nearly there."), ("TALK_5A", "T_AC"),
			("CALLSL", "100"), ("CALLA", "T_BA"), ("CALL_01", "~z~Come back!"), ("CALL_02", "~z~Where are you going?")] ) ), "MAIN" );
		var talk = Dialogue.Read( texts, "TALK" );
		// What comes after a gap isn't part of it
		Check.Equal( 3, talk.Count );
		Check.Equal( new DialogueLine( 0, "T_AA", "Where are we?" ), talk[0] );
		Check.True( talk[1].Sound is null && talk[1].Speaker == 1, "a pause says something" );
		Check.Near( 1.5f, talk[1].Pause );
		Check.Equal( "Nearly there.", talk[2].Text );
		var call = Dialogue.Read( texts, "CALL" );
		Check.True( call is [{ Speaker: 1, Sound: "T_BA", Text: null }], "one with several versions isn't a single line" );
		Check.Equal( "Where are you going?", Dialogue.Version( texts, "CALL", 2 ) );
		Check.Equal( 0, Dialogue.Read( texts, "NOBODY" ).Count );
		Check.True( Dialogue.Takes( "A long line that takes a while to read" ) > Dialogue.Takes( "Short" ), "a long line takes no longer" );
	}

	/// <summary>
	/// Four corners of a block, where one side only goes one way: straight from the first to the second against the traffic
	/// isn't allowed, so it has to be all the way round.
	/// </summary>
	static RoadMap Block() => RoadMap.ReadGta( area => area == 0 ? TrafficChecks.Area( [
		(0, 0, [(0, 1, 0, 1, 0), (0, 3, 1, 1, 0)]), (100, 0, [(0, 0, 1, 0, 0), (0, 2, 1, 1, 0)]),
		(100, 100, [(0, 1, 1, 1, 0), (0, 3, 1, 1, 0)]), (0, 100, [(0, 2, 1, 1, 0), (0, 0, 1, 1, 0)])] ) : null );

	static void Routes()
	{
		var map = Block();
		var there = RoadRoute.Find( map, new( 2, 0, 14 ), (0, 0), new( 104, -3, 14 ) );
		Check.Equal( "0,0 0,100 100,100 100,0 104,-3", string.Join( ' ', there.Points.Select( x => $"{x.X:0},{x.Y:0}" ) ) );
		Check.Near( 305, there.Length );
		// Back is with the traffic, so straight on
		Check.Equal( "100,0 0,0 -4,0", string.Join( ' ', RoadRoute.Find( map, new( 100, 2, 14 ), (0, 0), new( -4, 0, 14 ) ).Points.Select( x => $"{x.X:0},{x.Y:0}" ) ) );
		var rest = new List<(float X, float Y)>();
		Check.Near( 3, there.Follow( 3, 40, rest ) );
		Check.True( rest is [(0, 40), (0, 100), ..], "what's left doesn't start from where they are" );
		Check.Near( 0, there.Follow( 60, 100, rest ) );
		Check.Equal( 4, rest.Count );
		// Halfway along it, on the ground that's there
		Check.Equal( "50,100,14", $"{there.At( 150 ).X:0},{there.At( 150 ).Y:0},{there.At( 150 ).High:0}" );
		// Off to somewhere else altogether
		Check.True( there.Follow( 60, 180, rest ) > 50, "nobody noticed they went another way" );
		Check.True( RoadRoute.Find( RoadMap.ReadGta( _ => null ), default, (0, 0), new( 1, 1, 1 ) ) is null, "there's a way without any roads" );
	}
}
