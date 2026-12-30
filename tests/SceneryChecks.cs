using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using RageMounts.Core;
using RageMounts.Core.Audio;
using RageMounts.Core.Graphics;
using RageMounts.Core.World;

/// <summary>Checks for the sky, the haze, engines and voices, with made up numbers.</summary>
static class SceneryChecks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "Nothing past the haze is shown or loaded, except what stands tall", Haze ),
		( "More is loaded ahead of someone in a hurry", Hurry ),
		( "A city's sky goes round the day without a jump", CityDay ),
		( "A frontier's sky reads from its lists", FrontierDay ),
		( "Weathers blend into each other", Blending ),
		( "Some places have a weather of their own", Local ),
		( "Day, dusk and night come out as bright as they should", Picture ),
		( "Everybody's lines are found by what happens to them", Speech ),
		( "An engine's recordings hand over evenly as it revs", Engine ),
		( "Recordings that go round don't click where they start again", Rounds )
	];

	static WorldNode Far( int kind, float at, float height ) => new() { Kind = kind, Position = new( at, 0, 0 ), Middle = new( at, 0, 0 ), Half = new( 1, 1, height / 2 ), Rotation = RQuat.Identity, Scale = 1, Radius = 10, Reach = 5000, Apart = true };
	static WorldKind Kind( string name ) => new() { Name = name, Hash = RageHash.Of( name ), Radius = 5, IsFar = true };

	static WorldMap Row() => new WorldMap
	{
		ZUp = true, Kinds = [Kind( "near" ), Kind( "low" ), Kind( "tower" ), Kind( "distant" )],
		Nodes = (WorldNode[])[Far( 0, 100, 10 ), Far( 1, 700, 20 ), Far( 2, 700, 160 ), Far( 3, 1200, 160 )], Roots = [0, 1, 2, 3]
	}.Sorted();

	static void Haze()
	{
		var map = Row();
		var look = new WorldLook( map );
		var ready = Enumerable.Repeat( WorldState.Ready, 4 ).ToArray();
		look.Look( default, new( 1, 0, 0 ), 1, ready, 500 );
		Check.Equal( "near tower", string.Join( " ", look.Shown.Select( x => map.Kinds[map.Nodes[x].Kind].Name ) ) );
		look.Look( default, new( 1, 0, 0 ), 1, ready );
		Check.Equal( 4, look.Shown.Count );
		look = new WorldLook( map );
		look.Look( default, new( 1, 0, 0 ), 1, new WorldState[4], 500 );
		Check.Equal( "0 2", string.Join( " ", look.Wanted.Keys.Order() ) );
	}

	static void Hurry()
	{
		var look = new WorldLook( Row() );
		look.Look( default, new( 1, 0, 0 ), 1, new WorldState[4], 600 );
		Check.True( !look.Wanted.ContainsKey( 1 ) );
		look.Look( default, new( 1, 0, 0 ), 1, new WorldState[4], 600, new( 120, 0, 0 ) );
		Check.True( look.Wanted.ContainsKey( 1 ) );
	}

	static IEnumerable<float> Numbers( Mood m )
	{
		foreach ( var c in new[] { m.Zenith, m.Horizon, m.Haze, m.Sun, m.Glow, m.Sunset, m.CloudLit, m.CloudDark, m.Light, m.Above, m.Below } ) { yield return c.X; yield return c.Y; yield return c.Z; }
		foreach ( var x in new[] { m.Rise, m.SunSize, m.Cover, m.Soft, m.CloudSize, m.Moon, m.Stars, m.HazeStart, m.HazeBend, m.HazeMost, m.Saturation, m.Contrast, m.Gamma, m.Exposure, m.White, m.Tint.X, m.Tint.Y, m.Tint.Z } ) yield return x;
	}

	static void Sound( Skies skies )
	{
		foreach ( var weather in skies.Weathers )
			for ( var step = 0; step <= 96; step++ )
			{
				var mood = skies.At( weather, step / 4f );
				Check.True( Numbers( mood ).All( x => float.IsFinite( x ) && x >= 0 ), $"{weather} at {step / 4f}" );
				Check.True( Math.Abs( mood.SunWay.LengthSquared - 1 ) < 0.01f && Math.Abs( mood.LightWay.LengthSquared - 1 ) < 0.01f && mood.LightWay.Z > 0 );
				// Nothing is ever quite black, or it would be no use
				Check.True( mood.Above.LengthSquared > 1e-6f );
			}
		foreach ( var (a, b) in Numbers( skies.At( skies.Usual.Weather, 23.999f ) ).Zip( Numbers( skies.At( skies.Usual.Weather, 0 ) ) ) ) Check.True( Math.Abs( a - b ) < 0.05f + Math.Abs( a ) * 0.05f, $"{a} and {b} either side of midnight" );
		Check.True( skies.At( skies.Usual.Weather, 12 ).Light.LengthSquared > skies.At( skies.Usual.Weather, 0 ).Light.LengthSquared * 4 );
	}

	static void CityDay()
	{
		var text = new StringBuilder( "// made up\n" );
		foreach ( var weather in new[] { "SUNNY", "RAIN" } )
		{
			text.Append( "////////////////////////////// " ).Append( weather ).Append( '\n' );
			for ( var row = 0; row < 11; row++ )
				text.Append( string.Join( ' ', Enumerable.Range( 0, 170 ).Select( x => (x < 45 ? 40 + (x * 37 + row * 11) % 160 : 0.5f + (x * 7 + row) % 5 * 0.3f).ToString( CultureInfo.InvariantCulture ) ) ) ).Append( '\n' );
		}
		var skies = CitySkies.Read( text.ToString() );
		Check.Equal( "SUNNY RAIN", string.Join( " ", skies.Weathers ) );
		Check.Equal( "SUNNY", skies.Usual.Item2 );
		Sound( skies );
		Check.True( CitySkies.Read( "" ) is null && CitySkies.Read( "////////// SUNNY\n1 2 3\n" ) is null );
	}

	static void FrontierDay()
	{
		Check.True( FrontierSkies.Read( _ => null ) is null && FrontierSkies.Read( _ => "<a><b" ) is null );
	}

	static void Blending()
	{
		var a = new Mood { Light = new( 1, 0, 0 ), HazeStart = 100, Zenith = new( 0, 0, 1 ) };
		var b = new Mood { Light = new( 0, 1, 0 ), HazeStart = 300, Zenith = new( 0, 0, 3 ) };
		var half = Mood.Between( a, b, 0.5f );
		Check.True( Math.Abs( half.Light.X - 0.5f ) < 1e-5f && Math.Abs( half.Light.Y - 0.5f ) < 1e-5f && Math.Abs( half.HazeStart - 200 ) < 1e-3f && Math.Abs( half.Zenith.Z - 2 ) < 1e-5f );
	}

	static void Local()
	{
		string Item( string weather, string on, string excludes, float from, float to, float x = 100 ) => $"<Item><OuterSphere x=\"{x}\" y=\"5\" z=\"-200\" w=\"300\" /><InnerRadius value=\"100\" /><Weather value=\"{weather}\" /><StartTime value=\"{from}\" /><EndTime value=\"{to}\" /><IsEnabled value=\"{on}\" /><IsExclusionSphere value=\"{excludes}\" /></Item>";
		var zones = WeatherZone.Read( "<Spheres>" + Item( "5", "true", "false", 0, 24 ) + Item( "14", "true", "false", 18.5f, 5.5f, 5000 ) + Item( "3", "false", "false", 0, 24 ) + Item( "3", "true", "true", 0, 24 ) + Item( "77", "true", "false", 0, 24 ) + "</Spheres>" );
		Check.Equal( "snowy forest", string.Join( " ", zones.Select( x => x.Weather ) ) );
		var snow = zones[0];
		Check.Equal( (1f, 0f), (snow.At( new( 100, 5, -150 ), 3 ), snow.At( new( 100, 5, 200 ), 3 )) );
		Check.Near( 0.5f, snow.At( new( 100, 5, 0 ), 12 ) );
		// The other only at night, on both sides of midnight
		var middle = new RVec3( 5000, 5, -200 );
		Check.Equal( "1 1 0 0", string.Join( " ", new[] { 23f, 2f, 7f, 18f }.Select( x => zones[1].At( middle, x ) ) ) );
		Check.Equal( 0, WeatherZone.Read( null ).Count );
	}

	/// <summary>What the shader makes of it, from 0 for black to 1 for white.</summary>
	static float Shown( Mood m, RVec3 light )
	{
		float One( float v, float tint ) => Math.Clamp( 2 * tint * (v * m.Exposure / m.White + 1) * v * m.Exposure / (v * m.Exposure + 1), 0, 1 );
		return One( light.X, m.Tint.X ) * 0.2125f + One( light.Y, m.Tint.Y ) * 0.7154f + One( light.Z, m.Tint.Z ) * 0.0721f;
	}

	static void Picture()
	{
		// Plain ground, which gives back a fifth of what falls on it
		static RVec3 Ground( Mood m ) => (m.Above + m.Light * MathF.Max( 0, m.LightWay.Z )) * 0.2f;
		var day = new Mood { Above = new( 0.8f, 0.8f, 0.8f ), Light = new( 3, 3, 3 ), LightWay = new( 0, 0, 1 ) };
		Check.True( Shown( day, Ground( day ) ) is > 0.3f and < 0.7f );
		Check.True( Shown( day, new( 0, 0, 0 ) ) == 0 && Shown( day, new( 50, 50, 50 ) ) > 0.999f );
		// More light never makes a darker picture
		var last = -1f;
		for ( var i = 0; i < 60; i++ ) { var now = Shown( day, new RVec3( 1, 1, 1 ) * (i * 0.1f) ); Check.True( now >= last ); last = now; }
	}

	static void Speech()
	{
		// Two lines in one file for one voice, and one in another for the next
		var data = new List<byte>();
		void Number( int x ) { var b = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian( b, x ); data.AddRange( b ); }
		void Line( int bank, string situation, byte count ) { Number( bank ); Number( 0 ); Number( (int)RageHash.Of( situation ) ); data.AddRange( [(byte)0, count] ); }
		void Voice( int first, string name, ushort count ) { Number( first * 14 ); Number( (int)RageHash.Of( name ) ); data.AddRange( [(byte)count, (byte)(count >> 8)] ); }
		Number( 3 ); data.AddRange( [1, 2, 3] );
		Number( 3 ); Line( 1, "GENERIC_HI", 2 ); Line( 1, "BUMP", 1 ); Line( 0, "GENERIC_HI", 3 );
		Number( 2 ); Voice( 0, "M_Y_ONE", 2 ); Voice( 2, "F_Y_TWO", 1 );
		Number( 2 ); Number( 0 ); Number( 8 );
		data.AddRange( Encoding.ASCII.GetBytes( "BANK_00\0BANK_01\0" ) );
		var index = new SpeechIndex( [.. data] );
		Check.Equal( 2, index.Count );
		var hello = index.Lines( RageHash.Of( "M_Y_ONE" ), Topic.Greet, RageGame.GtaIv );
		Check.Equal( 2, hello.Count );
		Check.Equal( "BANK_01", hello[0].Bank );
		Check.Equal( RageHash.Of( "GENERIC_HI_02" ), hello[1].Wave );
		Check.Equal( "BANK_00", index.Lines( RageHash.Of( "F_Y_TWO" ), Topic.Greet, RageGame.GtaIv )[2].Bank );
		Check.Equal( 0, index.Lines( RageHash.Of( "F_Y_TWO" ), Topic.Bumped, RageGame.GtaIv ).Count );
		Check.Equal( 0, index.Lines( 5, Topic.Greet, RageGame.GtaIv ).Count );
		Check.Throws<RageFormatException>( () => new SpeechIndex( [.. data.Take( 40 )] ) );
	}

	static void Engine()
	{
		for ( var revs = 0f; revs <= 1; revs += 0.05f )
		{
			var (idle, low, high) = EngineVoice.Blend( revs );
			Check.True( Math.Abs( idle * idle + low * low + high * high - 1 ) < 0.001f );
		}
		Check.True( EngineVoice.Blend( 0 ).Idle > 0.99f && EngineVoice.Blend( 1 ).High > 0.99f );
		var record = new byte[353];
		void Put( int at, int value ) => BinaryPrimitives.WriteInt32LittleEndian( record.AsSpan( at ), value );
		Put( 10, -1200 ); Put( 14, 1200 ); Put( 18, 77 ); Put( 46, -600 ); Put( 50, 0 ); Put( 210, 99 );
		var voice = EngineVoice.Read( record );
		Check.True( Math.Abs( voice.Pitch( 0 ) - 0.5f ) < 0.001f && Math.Abs( voice.Pitch( 1 ) - 2 ) < 0.001f && Math.Abs( voice.Pitch( 0.5f ) - 1 ) < 0.001f );
		Check.Equal( 77u, voice.Low.Sound );
		Check.Equal( 99u, voice.Horn );
		Check.True( Math.Abs( voice.Low.At( 1 ) - 1 ) < 0.001f && voice.Low.At( 0 ) < 0.6f );
		record[0] = 3;
		Check.True( EngineVoice.Read( record ) is null && EngineVoice.Read( record.AsSpan( 0, 100 ) ) is null );
	}

	static void Rounds()
	{
		var wave = Enumerable.Range( 0, 20_000 ).Select( x => (short)(8000 * Math.Sin( x * 0.0123 )) ).ToArray();
		Check.Equal( 15_000, SoundMixer.Round( wave, 5000, true ).Length );
		var hidden = SoundMixer.Round( wave, -1, true );
		Check.True( hidden.Length < wave.Length && Math.Abs( hidden[0] - hidden[^1] ) < 400, $"{hidden[0]} after {hidden[^1]}" );
		Check.Equal( wave.Length, SoundMixer.Round( wave, -1, false ).Length );
	}
}
