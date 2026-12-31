using System.Globalization;

namespace RageMounts.Core.World;

/// <summary>
/// What the sky and the light are like at one moment. Colours are as bright as they are, not as a picture stores them, with
/// about one for a clear sky at noon. Directions are s&amp;box's: north, west and up, towards what they're about.
/// </summary>
internal sealed record Mood
{
	public RVec3 Zenith, Horizon, Haze, Sun, Glow, Sunset, CloudLit, CloudDark;
	/// <summary>How quickly the colour by the horizon gives way to the one overhead.</summary>
	public float Rise = 3;
	public float SunSize = 0.012f;
	/// <summary>How much of the sky there are clouds in, how soft they are, how big and how fast.</summary>
	public float Cover, Soft = 0.35f, CloudSize = 1, Wind = 1;
	public float Moon, Stars;
	public RVec3 SunWay, MoonWay;
	/// <summary>What throws the shadows, which at night is the moon.</summary>
	public RVec3 Light, LightWay;
	/// <summary>What comes from the sky, and what comes back up off the ground.</summary>
	public RVec3 Above, Below;
	/// <summary>Metres where things start to fade into the haze, how steeply they do and how far they get.</summary>
	public float HazeStart = 60, HazeBend = 1.5f, HazeMost = 1;
	/// <summary>How the game turns all that light into a picture: how much of it it takes in, and how much makes plain white.</summary>
	public float Exposure = 0.4f, White = 9;
	/// <summary>What it does to the picture after that.</summary>
	public RVec3 Tint = new( 1, 1, 1 );
	public float Saturation = 1, Contrast, Gamma = 1;
	/// <summary>The six numbers of a camera's curve, for the game that has one, or null.</summary>
	public float[] Film;

	/// <summary>
	/// For GTA V, whose sky and fog aren't the same colour all around: what the sky is like in a direction, what's far away
	/// fades into there, and what's close by does. Null for the others, which go by the colours above.
	/// </summary>
	public Func<RVec3, RVec3> Dome, FarFog;
	public RVec3 NearFog;
	/// <summary>How much of what's behind it a metre of fog and of haze takes away, and how much less fog there is a metre up from where it starts.</summary>
	public float FogThick, HazeThick, FogFalls, FogFrom;
	/// <summary>
	/// For fog that the sun shines into: how much of what's behind it a metre of it takes away close by, what colour it gives the
	/// light in it, and how much of the sun's it catches. None at all for the games that don't have that.
	/// </summary>
	public float Mist, Shafts = 1;
	public RVec3 MistColour = new( 1, 1, 1 );
	/// <summary>How bright a lamp is that the game says is as bright as one.</summary>
	public float Lamps = 1;

	/// <summary>How much of what's behind it a metre of air takes away, for someone at a height, who mostly looks at what's lower.</summary>
	public float ThickFrom( float height )
	{
		var above = MathF.Max( 0, height - FogFrom ) * FogFalls;
		return HazeThick + FogThick * (above < 0.001f ? 1 : (1 - MathF.Exp( -above )) / above);
	}

	/// <summary>On the way from one weather to another.</summary>
	public static Mood Between( Mood a, Mood b, float share )
	{
		RVec3 C( RVec3 x, RVec3 y ) => x + (y - x) * share;
		float F( float x, float y ) => x + (y - x) * share;
		Func<RVec3, RVec3> W( Func<RVec3, RVec3> x, Func<RVec3, RVec3> y ) => x is null || y is null ? y : way => C( x( way ), y( way ) );
		return new()
		{
			Dome = W( a.Dome, b.Dome ), FarFog = W( a.FarFog, b.FarFog ), NearFog = C( a.NearFog, b.NearFog ), FogThick = F( a.FogThick, b.FogThick ), HazeThick = F( a.HazeThick, b.HazeThick ), FogFalls = F( a.FogFalls, b.FogFalls ), FogFrom = F( a.FogFrom, b.FogFrom ),
			Film = b.Film, Lamps = F( a.Lamps, b.Lamps ), Mist = F( a.Mist, b.Mist ), Shafts = F( a.Shafts, b.Shafts ), MistColour = C( a.MistColour, b.MistColour ),
			Zenith = C( a.Zenith, b.Zenith ), Horizon = C( a.Horizon, b.Horizon ), Haze = C( a.Haze, b.Haze ), Sun = C( a.Sun, b.Sun ), Glow = C( a.Glow, b.Glow ), Sunset = C( a.Sunset, b.Sunset ),
			CloudLit = C( a.CloudLit, b.CloudLit ), CloudDark = C( a.CloudDark, b.CloudDark ), Rise = F( a.Rise, b.Rise ), SunSize = F( a.SunSize, b.SunSize ), Cover = F( a.Cover, b.Cover ), Soft = F( a.Soft, b.Soft ),
			CloudSize = F( a.CloudSize, b.CloudSize ), Wind = a.Wind, Moon = F( a.Moon, b.Moon ), Stars = F( a.Stars, b.Stars ), SunWay = b.SunWay, MoonWay = b.MoonWay, Light = C( a.Light, b.Light ), LightWay = b.LightWay,
			Above = C( a.Above, b.Above ), Below = C( a.Below, b.Below ), HazeStart = F( a.HazeStart, b.HazeStart ), HazeBend = F( a.HazeBend, b.HazeBend ), HazeMost = F( a.HazeMost, b.HazeMost ),
			Saturation = F( a.Saturation, b.Saturation ), Contrast = F( a.Contrast, b.Contrast ), Gamma = F( a.Gamma, b.Gamma ), Exposure = F( a.Exposure, b.Exposure ), White = F( a.White, b.White ), Tint = C( a.Tint, b.Tint )
		};
	}
}

/// <summary>Somewhere that has a weather of its own, whatever it's like everywhere else.</summary>
/// <param name="Middle">In the game's own metres.</param>
/// <param name="Within">How far that goes on all the way, and to where there's nothing left of it.</param>
/// <param name="From">The hours it's there.</param>
internal sealed record WeatherZone( string Weather, RVec3 Middle, float Within, float Until, float From, float To )
{
	/// <summary>How much of it there is somewhere, from 0 to 1.</summary>
	public float At( RVec3 place, float hour )
	{
		if ( From <= To ? hour < From || hour > To : hour < From && hour > To ) return 0;
		return Math.Clamp( (Until - MathF.Sqrt( (place - Middle).LengthSquared )) / MathF.Max( 1, Until - Within ), 0, 1 );
	}

	/// <summary>What the numbers for weathers mean in RDR1's list of these.</summary>
	static string NameOf( int number ) => number switch { >= 0 and < 6 => FrontierSkies.Files[number], 13 => "thieves", 14 => "forest", _ => null };

	/// <summary>Reads RDR1's list. Only what it says is always so counts, not what some places never have.</summary>
	public static List<WeatherZone> Read( string text )
	{
		var made = new List<WeatherZone>();
		foreach ( var item in (text ?? "").Split( "<Item>" ).Skip( 1 ) )
		{
			float Get( string tag, string part = "value" )
			{
				var at = item.IndexOf( $"<{tag} " );
				var from = at < 0 ? -1 : item.IndexOf( $"{part}=\"", at );
				if ( from < 0 ) return 0;
				from += part.Length + 2;
				return item.IndexOf( '"', from ) is > 0 and var to && float.TryParse( item[from..to], NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) ? v : 0;
			}
			bool Is( string tag ) => item.Contains( $"<{tag} value=\"true\"" );
			if ( !Is( "IsEnabled" ) || Is( "IsExclusionSphere" ) || Get( "OuterSphere", "w" ) is not (> 1 and var until) || NameOf( (int)Get( "Weather" ) ) is not { } name ) continue;
			made.Add( new( name, new( Get( "OuterSphere", "x" ), Get( "OuterSphere", "y" ), Get( "OuterSphere", "z" ) ), Get( "InnerRadius" ), until, Get( "StartTime" ), Get( "EndTime" ) ) );
		}
		return made;
	}
}

/// <summary>A game's skies: its weathers, and what each is like at every time of day.</summary>
internal abstract class Skies
{
	public abstract IReadOnlyList<string> Weathers { get; }
	/// <param name="hour">From 0 to 24.</param>
	public abstract Mood At( string weather, float hour );
	/// <summary>The time and weather its map is best seen in, for whoever hasn't picked any.</summary>
	public abstract (float Hour, string Weather) Usual { get; }

	private protected static RVec3 Mix( RVec3 a, RVec3 b, float share ) => a + (b - a) * share;
	private protected static float Mix( float a, float b, float share ) => a + (b - a) * share;
	private protected static float Ease( float from, float to, float x ) => (x = Math.Clamp( (x - from) / (to - from), 0, 1 )) * x * (3 - 2 * x);
	private protected static float Bright( RVec3 c ) => c.X * 0.2126f + c.Y * 0.7152f + c.Z * 0.0722f;
	private protected static RVec3 Times( RVec3 a, RVec3 b ) => new( a.X * b.X, a.Y * b.Y, a.Z * b.Z );
	/// <summary>Takes colour out of something, or puts more in.</summary>
	private protected static RVec3 Tone( RVec3 c, float saturation ) => new RVec3( MathF.Max( 0, Mix( Bright( c ), c.X, saturation ) ), MathF.Max( 0, Mix( Bright( c ), c.Y, saturation ) ), MathF.Max( 0, Mix( Bright( c ), c.Z, saturation ) ) );
	/// <summary>As bright as asked, in its own colour.</summary>
	private protected static RVec3 Level( RVec3 c, float bright ) => Bright( c ) is > 0.0001f and var now ? c * (bright / now) : new( bright, bright, bright );

	/// <summary>Where the sun is: up in the east, over to the south and down in the west.</summary>
	/// <param name="tilt">How far from overhead it stays at noon, in degrees.</param>
	internal static RVec3 SunAt( float hour, float rises, float sets, float tilt )
	{
		// The same speed all day, and whatever that takes at night
		var day = sets - rises;
		var since = hour - rises;
		if ( since < 0 ) since += 24;
		var turn = since <= day ? since / day * MathF.PI : MathF.PI + (since - day) / (24 - day) * MathF.PI;
		var (up, east) = MathF.SinCos( turn );
		var (away, height) = MathF.SinCos( tilt * MathF.PI / 180 );
		return new( -up * away, -east, up * height );
	}

	/// <summary>Puts in what follows from where the sun and moon are, once the colours are known.</summary>
	/// <param name="sunlight">The light at this hour, whichever of the two it's from.</param>
	private protected static void Lit( Mood mood, float hour, float rises, float sets, float tilt, RVec3 sunlight, RVec3 moonlight )
	{
		mood.SunWay = SunAt( hour, rises, sets, tilt );
		// On the other side of the sky, and never quite where the sun would be
		mood.MoonWay = SunAt( (hour + 12.6f) % 24, rises, sets, tilt - 12 );
		var day = Ease( 0.02f, 0.16f, mood.SunWay.Z );
		var night = Ease( 0.0f, 0.14f, -mood.SunWay.Z );
		mood.Light = sunlight * day + moonlight * night;
		// Never so low that shadows cross the whole map
		var way = night > 0 ? new RVec3( mood.MoonWay.X, mood.MoonWay.Y, MathF.Max( 0.35f, MathF.Abs( mood.MoonWay.Z ) ) ) : new RVec3( mood.SunWay.X, mood.SunWay.Y, MathF.Max( 0.16f, mood.SunWay.Z ) );
		mood.LightWay = way * (1 / MathF.Sqrt( way.LengthSquared ));
		mood.Moon = night;
	}
}

/// <summary>
/// GTA IV's, from its table of how everything looks in each weather at eleven times of the day. Its numbers are made for a
/// camera that gets used to the dark, so how bright things are is worked out again from how bright that ends up.
/// </summary>
internal sealed class CitySkies : Skies
{
	static readonly float[] Hours = [0, 5, 6, 7, 9, 12, 18, 19, 20, 21, 22, 24];
	const int Columns = 125;
	const float Rises = 5.6f, Sets = 20.4f, Tilt = 38;

	readonly Dictionary<string, List<float[]>> table = new( StringComparer.OrdinalIgnoreCase );
	readonly List<string> order = [];

	public override IReadOnlyList<string> Weathers => order;
	public override (float, string) Usual => (10.2f, order.Contains( "SUNNY" ) ? "SUNNY" : order[0]);

	/// <summary>Reads timecyc.dat, or gives null if there's nothing in it that can be used.</summary>
	public static CitySkies Read( string text )
	{
		var made = new CitySkies();
		string weather = null;
		foreach ( var raw in (text ?? "").Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( line.StartsWith( "//////////" ) ) { weather = line.Trim( '/', ' ' ); continue; }
			if ( line.Length == 0 || line[0] == '/' || string.IsNullOrEmpty( weather ) ) continue;
			var values = line.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries ).Select( x => float.TryParse( x, NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) ? v : 0 ).ToArray();
			if ( values.Length < Columns ) continue;
			if ( !made.table.TryGetValue( weather, out var rows ) ) made.table[weather] = rows = [];
			rows.Add( values );
		}
		foreach ( var (name, rows) in made.table ) if ( rows.Count >= Hours.Length - 1 && !name.Equals( "TEMP", StringComparison.OrdinalIgnoreCase ) ) made.order.Add( name );
		return made.order.Count == 0 ? null : made;
	}

	public override Mood At( string weather, float hour )
	{
		var rows = table[order.Find( x => x.Equals( weather, StringComparison.OrdinalIgnoreCase ) ) ?? Usual.Item2];
		hour = (hour % 24 + 24) % 24;
		var next = 1;
		while ( Hours[next] < hour ) next++;
		var share = (hour - Hours[next - 1]) / (Hours[next] - Hours[next - 1]);
		float[] a = rows[next - 1], b = rows[next % (Hours.Length - 1)];
		float Get( int at ) => Mix( a[at], b[at], share );
		// The first few dozen are colours as pictures have them, and what comes after is as bright as it says
		RVec3 Byte( int at ) => new( Curve( Get( at ) ), Curve( Get( at + 1 ) ), Curve( Get( at + 2 ) ) );
		RVec3 Real( int at ) => new( Get( at ), Get( at + 1 ), Get( at + 2 ) );
		static float Curve( float v ) => MathF.Pow( Math.Clamp( v / 255, 0, 1 ), 2.2f );

		var way = SunAt( hour, Rises, Sets, Tilt );
		var day = Ease( -0.12f, 0.24f, way.Z );
		var low = Ease( 0.62f, 0.05f, way.Z ) * Ease( -0.22f, -0.02f, way.Z );
		var saturation = Math.Clamp( Get( 45 ), 0.2f, 1 );
		// Everything loses some of its colour at the end, and more of it does out here than in the middle of the picture
		RVec3 Seen( RVec3 colour, float keeps = 0.75f ) => Tone( colour, Mix( saturation, 1, keeps ) );

		var dull = weather is null ? 0 : weather.ToUpperInvariant() switch { "CLOUDY" => 0.75f, "RAIN" => 1f, "DRIZZLE" => 0.9f, "LIGHTNING" => 1.1f, "FOGGY" => 0.85f, _ => 0 };
		var sky = Real( 64 );
		var level = Mix( 0.03f, 1, day );
		// It's never dark over a city: its own lights end up in the sky
		var glow = new RVec3( 0.105f, 0.08f, 0.062f ) * (1 - day);
		var zenith = Level( Tone( new RVec3( sky.X * sky.X, sky.Y * sky.Y, sky.Z * sky.Z ), Mix( 1.35f, 0.55f, Math.Min( 1, dull ) ) ), Mix( 0.46f, 0.5f, dull ) );
		var horizon = Level( Mix( Tone( sky, 0.75f ), new RVec3( 1, 0.97f, 0.92f ), 0.4f ), Mix( 1.35f, 0.9f, dull ) );
		var warm = Tone( new RVec3( Get( 73 ) * Get( 73 ), Get( 74 ) * Get( 74 ) * 0.62f, Get( 75 ) * Get( 75 ) * 0.4f ), 1.2f );
		var mood = new Mood
		{
			Zenith = Seen( zenith ) * level + glow * 0.22f,
			Horizon = Seen( Mix( horizon, Level( warm, 1f ), low * (1 - dull * 0.7f) * 0.45f ) ) * level + glow,
			Rise = Mix( 3.4f, 2, Math.Min( 1, dull ) ),
			Sunset = Level( warm, 1.1f ) * (low * MathF.Max( 0, 1 - dull ) * MathF.Max( level, 0.25f )),
			Sun = Mix( new RVec3( 1, 0.93f, 0.8f ), new RVec3( 1, 0.5f, 0.2f ), low ) * (14 * day * MathF.Max( 0, 1 - dull )),
			Glow = Mix( new RVec3( 1, 0.9f, 0.72f ), new RVec3( 1, 0.55f, 0.25f ), low ) * (0.5f * day * MathF.Max( 0.12f, 1 - dull )),
			Cover = dull > 0 ? Math.Min( 0.97f, 0.62f + dull * 0.3f ) : weather?.Contains( "WINDY", StringComparison.OrdinalIgnoreCase ) == true ? 0.5f : weather?.StartsWith( "EXTRA", StringComparison.OrdinalIgnoreCase ) == true ? 0.36f : 0.45f,
			Soft = Mix( 0.45f, 0.9f, Math.Min( 1, dull ) ),
			Wind = weather?.Contains( "WINDY", StringComparison.OrdinalIgnoreCase ) == true ? 2.5f : 1,
			Stars = (1 - day) * MathF.Max( 0, 1 - dull ) * 0.9f,
			// The table's own last steps: this is where the city gets its green and brown from
			Exposure = Mix( 0.95f, 0.78f, day ), White = 8,
			Tint = Mix( new RVec3( 0.5f, 0.5f, 0.5f ), new RVec3( Get( 39 ), Get( 40 ), Get( 41 ) ) * (1 / 255f), 0.9f ),
			Saturation = Mix( 1, saturation, 0.6f ), Contrast = 0.45f, Gamma = Math.Clamp( Mix( 1, Get( 47 ), 0.7f ), 0.7f, 1.1f )
		};
		mood.Haze = mood.Horizon + mood.Sunset * 0.25f;
		mood.CloudLit = Seen( Mix( new RVec3( 1, 0.98f, 0.95f ), Level( warm, 0.8f ), low * 0.7f ) ) * (Mix( 1.85f, 0.85f, Math.Min( 1, dull ) ) * level) + glow * 0.7f;
		mood.CloudDark = Seen( Mix( sky, new RVec3( 0.6f, 0.6f, 0.62f ), 0.5f ) ) * (Mix( 1.05f, 0.62f, Math.Min( 1, dull ) ) * level) + glow * 0.4f;

		var direct = Byte( 6 );
		var sunlight = Seen( Mix( Level( direct, 1 ), new RVec3( 1, 0.95f, 0.88f ), 0.35f ), 0.3f ) * (3.1f * Mix( 1, 0.16f, Math.Min( 1, dull ) ) * Mix( 1, 0.62f, low ));
		var moonlight = new RVec3( 0.42f, 0.58f, 0.82f ) * (0.34f * Mix( 1, 0.3f, Math.Min( 1, dull ) ));
		Lit( mood, hour, Rises, Sets, Tilt, sunlight, moonlight );
		mood.Moon *= MathF.Max( 0, 1 - dull );
		// At night it's the city itself that lights the sky and everything under it
		var ambient = Mix( 0.17f, Mix( 0.78f, 0.86f, Math.Min( 1, dull ) ), day );
		mood.Above = Seen( Level( Mix( Byte( 0 ), new RVec3( 0.8f, 0.86f, 1 ), 0.4f ), 1 ), 0.35f ) * ambient;
		mood.Above += new RVec3( 0.6f, 0.56f, 0.6f ) * (0.1f * low);
		mood.Below = Seen( Level( Mix( Byte( 3 ), new RVec3( 1, 0.92f, 0.8f ), 0.5f ), 1 ), 0.3f ) * (ambient * 0.55f);
		mood.HazeStart = MathF.Max( 20, Get( 24 ) );
		mood.HazeBend = weather?.Equals( "FOGGY", StringComparison.OrdinalIgnoreCase ) == true ? 0.45f : dull > 0 ? 0.9f : 1.35f;
		return mood;
	}
}

/// <summary>
/// RDR1's, from the files each of its weathers has. They hold a few dozen colours, each with a value for as many times of the
/// day as it takes, and are for the most part as bright as they say.
/// </summary>
internal sealed class FrontierSkies : Skies
{
	/// <summary>One thing that changes over the day.</summary>
	sealed class Track( float[] values )
	{
		const int Each = 5;
		public RVec4 At( float hour )
		{
			var count = values.Length / Each;
			RVec4 Key( int i ) => new( values[i * Each + 1], values[i * Each + 2], values[i * Each + 3], values[i * Each + 4] );
			if ( count == 0 ) return default;
			if ( hour <= values[0] ) return Key( 0 );
			for ( var i = 1; i < count; i++ )
			{
				float a = values[(i - 1) * Each], b = values[i * Each];
				if ( hour > b ) continue;
				var share = b - a < 0.0001f ? 1 : (hour - a) / (b - a);
				RVec4 from = Key( i - 1 ), to = Key( i );
				return new( Mix( from.X, to.X, share ), Mix( from.Y, to.Y, share ), Mix( from.Z, to.Z, share ), Mix( from.W, to.W, share ) );
			}
			return Key( count - 1 );
		}
	}

	const float Rises = 5.4f, Sets = 19f, Tilt = 30;
	readonly Dictionary<string, Dictionary<string, Track>> weathers = new( StringComparer.OrdinalIgnoreCase );
	readonly List<string> order = [];

	public override IReadOnlyList<string> Weathers => order;
	public override (float, string) Usual => (8.6f, order.Contains( "clear" ) ? "clear" : order[0]);

	/// <summary>The files it has for its weathers, by what they're called in there.</summary>
	public static readonly string[] Files = ["clear", "fair", "cloudy", "rainy", "stormy", "snowy"];
	const float MostMoon = 0.52f;
	/// <summary>And for places that have one of their own.</summary>
	static readonly string[] Local = ["thieves", "forest"];

	/// <param name="read">Gives the text of one of those, or null.</param>
	public static FrontierSkies Read( Func<string, string> read )
	{
		var made = new FrontierSkies();
		foreach ( var name in Files.Concat( Local ) )
		{
			if ( read( name ) is not { } text || ReadTracks( text ) is not { Count: > 10 } tracks ) continue;
			made.weathers[name] = tracks;
			if ( Files.Contains( name ) ) made.order.Add( name );
		}
		return made.order.Count == 0 ? null : made;
	}

	/// <summary>
	/// Finds everything that changes over the day. All that matters of these files is which list of numbers is inside of what,
	/// so they're gone through a tag at a time.
	/// </summary>
	static Dictionary<string, Track> ReadTracks( string text )
	{
		var result = new Dictionary<string, Track>( StringComparer.OrdinalIgnoreCase );
		var inside = new List<string>();
		for ( var at = 0; (at = text.IndexOf( '<', at )) >= 0; )
		{
			var end = text.IndexOf( '>', at );
			if ( end < 0 ) break;
			var tag = text[(at + 1)..end];
			at = end + 1;
			if ( tag.Length == 0 || tag[0] is '?' or '!' ) continue;
			if ( tag[0] == '/' ) { if ( inside.Count > 0 ) inside.RemoveAt( inside.Count - 1 ); continue; }
			if ( tag[^1] == '/' ) continue;
			inside.Add( tag.Split( ' ', '\t' )[0] );
			// "Thing/KFData/KeyData", with whatever that's in before it
			if ( inside[^1] != "KeyData" || inside.Count < 3 || text.IndexOf( '<', at ) is not (> 0 and var close) ) continue;
			var values = text[at..close].Split( (char[])null, StringSplitOptions.RemoveEmptyEntries ).Select( x => float.TryParse( x, NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) ? v : 0 ).ToArray();
			// Some of the names are used more than once, for different things
			result.TryAdd( inside.Count > 4 ? $"{inside[^4]}/{inside[^3]}" : inside[^3], new Track( values ) );
		}
		return result;
	}

	public override Mood At( string weather, float hour )
	{
		var called = weather is not null && weathers.ContainsKey( weather ) ? weather.ToLowerInvariant() : Usual.Item2;
		var tracks = weathers[called];
		hour = (hour % 24 + 24) % 24;
		RVec4 Get( string name ) => tracks.GetValueOrDefault( name )?.At( hour ) ?? default;
		RVec3 Colour( string name ) => Get( name ) is var v ? new( v.X, v.Y, v.Z ) : default;

		var way = SunAt( hour, Rises, Sets, Tilt );
		var day = Ease( -0.12f, 0.22f, way.Z );
		var low = Ease( 0.6f, 0.06f, way.Z ) * Ease( -0.2f, -0.02f, way.Z );
		var dull = called.ToLowerInvariant() switch { "cloudy" => 0.55f, "rainy" => 0.9f, "stormy" => 1f, "snowy" => 0.8f, "thieves" => 0.6f, "forest" => 0.2f, _ => 0 };

		var zenith = Colour( "SkyColorKF" );
		// The side the sun's on, and the other
		var west = Colour( "AzimuthColorKF" );
		var east = Colour( "AzimuthColorEastKF" );
		var around = Mix( west, east, hour < 12 ? 0.7f : 0.3f );
		var fog = Colour( "Fog/FarColorKF" );
		var near = Colour( "Fog/NearColorKF" );
		var haze = Get( "Fog/FogDensityFinalFogOpacityColorBlendStartColorBlendEndKF" );
		var sun = Get( "SunColorKF" );
		var clouds = Get( "CloudThresholdThruCloudShadowStrengthKF" );
		var key = Get( "TODLight/KeyColor" );
		var floor = Mix( 0.03f, 0, day );

		var pale = Mix( zenith, around, 0.5f );
		var mood = new Mood
		{
			Zenith = Tone( new RVec3( zenith.X * 0.72f, zenith.Y * 1.04f, zenith.Z ), 1.2f ) * 0.98f + new RVec3( 0.3f, 0.5f, 0.9f ) * floor,
			Horizon = Mix( pale, new RVec3( 1, 0.96f, 0.88f ) * Bright( pale ), 0.35f ) * 1.75f + new RVec3( 1.1f, 1.5f, 2.2f ) * floor,
			Rise = 3.6f,
			Sunset = Mix( Colour( "SunsetColorKF" ), east * 0.9f, hour > 12 ? low * 0.8f : low * 0.3f ) * (1 + low * 2.2f),
			Sun = new RVec3( MathF.Max( 0.4f, sun.X ), MathF.Max( 0.33f, sun.Y ), MathF.Max( 0.12f, sun.Z ) ) * (24 * day * (1 - dull)),
			Glow = Tone( new RVec3( sun.X, sun.Y, sun.Z ), 1.2f ) * (0.95f * day * MathF.Max( 0.15f, 1 - dull )),
			SunSize = 0.014f,
			Cover = Math.Clamp( dull > 0 ? 0.55f + dull * 0.4f : called == "fair" ? 0.5f : 0.33f, 0, 0.97f ),
			Soft = Mix( 0.35f, 0.85f, dull ),
			CloudSize = 1.25f,
			Stars = (1 - day) * (1 - dull) * MathF.Max( 0.5f, Math.Min( 1.4f, Get( "UnStrengthThruCSpeedThruStarBrightnessKF" ).W * 2.4f ) ),
			// What the game does last is in there too: how much colour stays, and how much darker darks and brighter brights get
			Exposure = Mix( 0.46f, Mix( 0.42f, 0.62f, dull ), day ), White = 9,
			Saturation = Math.Clamp( Get( "HDR4KF" ).Y, 0.8f, 1.2f ), Contrast = Math.Clamp( Get( "HDR4KF" ).Z, 0, 1 ) * 0.8f
		};
		mood.CloudLit = Mix( Colour( "TopCloudColorKF" ), Colour( "CloudSunColor" ), 0.65f ) * (Mix( 1.7f, 0.95f, dull ) * Mix( 0.02f, 1, day )) + new RVec3( 1.5f, 1.8f, 2.4f ) * floor;
		mood.CloudDark = Mix( Colour( "CloudColorKF" ), Colour( "CloudColor" ), 0.6f ) * (Mix( 1.25f, 0.9f, dull ) * Mix( 0.02f, 1, day )) + new RVec3( 0.7f, 0.9f, 1.3f ) * floor;
		// Far off it's blue, and pinker the closer it is. What the map fades into has to be what's behind it.
		mood.Haze = Mix( mood.Horizon + mood.Sunset * 0.25f, Mix( fog, near, 0.3f ) * 1.5f + new RVec3( 1.1f, 1.5f, 2.2f ) * floor, 0.2f );

		var strong = MathF.Max( 0.2f, key.W );
		var sunlight = Mix( new RVec3( key.X, key.Y, key.Z ), Level( new RVec3( 1, 0.94f, 0.84f ), Bright( new( key.X, key.Y, key.Z ) ) ), 0.4f ) * (strong * 1.22f * Mix( 1, 0.3f, dull ));
		var moonlight = new RVec3( key.X, key.Y, key.Z ) * (strong * 1.5f * Mix( 1, 0.4f, dull ));
		// Deep in the woods the game has far more of it, as most never reaches the ground there
		if ( Bright( moonlight ) > MostMoon ) moonlight = Level( moonlight, MostMoon );
		Lit( mood, hour, Rises, Sets, Tilt, sunlight, moonlight );
		mood.Moon *= 1 - dull;
		var fill = Colour( "FillLights/SkyColor" );
		var bounce = Colour( "FillLights/BounceColor" );
		mood.Above = Mix( fill, zenith, 0.35f ) * 1.35f + new RVec3( 0.42f, 0.55f, 0.8f ) * (0.14f * (1 - day)) + new RVec3( 0.56f, 0.52f, 0.62f ) * (0.24f * low);
		mood.Below = bounce * 0.55f + new RVec3( 0.3f, 0.34f, 0.4f ) * (0.1f * (1 - day)) + fill * 0.18f;
		mood.HazeStart = 40 + haze.Z * 400;
		mood.HazeBend = dull > 0.5f ? 0.8f : 1.5f;
		return mood;
	}
}

/// <summary>
/// GTA V's, from the file each of its weathers has: almost four hundred numbers at thirteen times of the day. They're as bright
/// as things really are next to each other, so noon is a thousand times brighter than midnight, and the game's camera gets
/// used to that. Here that's worked out beforehand, and everything is made that much darker or brighter together.
/// </summary>
internal sealed class StateSkies : Skies
{
	static readonly float[] Hours = [0, 5, 6, 7, 10, 12, 16, 17, 18, 19, 20, 21, 22, 24];
	/// <summary>The ones worth picking. The other is for making the game.</summary>
	public static readonly string[] Files = ["extrasunny", "clear", "clouds", "smog", "overcast", "clearing", "foggy", "rain", "thunder", "halloween", "snowlight", "snow", "blizzard", "xmas"];
	const float Rises = 5.2f, Sets = 20.8f, Tilt = 32;
	/// <summary>How dark it still looks once the camera is used to it: nought for not at all, one for as dark as it is.</summary>
	const float Dimming = 0.2f;
	/// <summary>What the brightest of a sunny day comes to, and what makes that of the game's own numbers.</summary>
	const float Noon = 2.9f;
	/// <summary>How much of what's behind it a metre of fog or haze takes away, for each of the game's numbers for how thick they are.</summary>
	const float FogPerMetre = 1.8e-5f, HazePerMetre = 1.5e-5f;
	/// <summary>Metres that count as as far away as anything gets, and as close by.</summary>
	const float FarOff = 9000;
	/// <summary>How much of the sky behind it is in what the furthest things fade into.</summary>
	const float Tinged = 0.45f;

	readonly Dictionary<string, Dictionary<string, float[]>> weathers = new( StringComparer.OrdinalIgnoreCase );
	readonly List<string> order = [];

	public override IReadOnlyList<string> Weathers => order;
	public override (float, string) Usual => (Starts.Hour, order.Contains( Starts.Weather ) ? Starts.Weather : order[0]);
	/// <summary>What it's like until somebody wants something else.</summary>
	public (float Hour, string Weather) Starts { get; init; } = (10.4f, "extrasunny");

	/// <summary>All that's used of each file.</summary>
	static readonly HashSet<string> used =
	[
		.. Three( "light_dir_col", "light_directional_amb_col", "light_natural_amb_down_col", "light_natural_amb_up_col", "sky_zenith_col", "sky_zenith_transition_col", "sky_azimuth_east_col", "sky_azimuth_transition_col", "sky_azimuth_west_col",
			"sky_sun_col", "sky_sun_disc_col", "sky_moon_col", "fog_near_col", "fog_col", "fog_moon_col", "fog_east_col", "fog_haze_col", "postfx_correct_col" ),
		"light_dir_mult", "light_directional_amb_intensity", "light_natural_amb_down_intensity", "light_natural_amb_up_intensity", "sky_zenith_transition_position", "sky_zenith_transition_east_blend", "sky_zenith_transition_west_blend",
		"sky_zenith_blend_start", "sky_zenith_col_inten", "sky_zenith_transition_col_inten", "sky_azimuth_transition_position", "sky_azimuth_east_col_inten", "sky_azimuth_transition_col_inten", "sky_azimuth_west_col_inten", "sky_hdr", "sky_sun_hdr",
		"sky_sun_scatter_inten", "sky_moon_iten", "sky_stars_iten", "fog_sun_lighting_calc_pow", "fog_moon_lighting_calc_pow", "fog_density", "fog_falloff", "fog_base_height", "fog_hdr", "fog_haze_density", "fog_haze_hdr", "fog_haze_start",
		"postfx_desaturation", "postfx_tonemap_filmic_a", "postfx_tonemap_filmic_b", "postfx_tonemap_filmic_c", "postfx_tonemap_filmic_d", "postfx_tonemap_filmic_e", "postfx_tonemap_filmic_f", "postfx_tonemap_filmic_w"
	];
	static IEnumerable<string> Three( params string[] names ) => names.SelectMany( x => new[] { x + "_r", x + "_g", x + "_b" } );

	/// <param name="read">Gives the text of one of those, or null.</param>
	/// <param name="starts">The hour and the weather to start with, if not the middle of a sunny morning.</param>
	public static StateSkies Read( Func<string, string> read, (float Hour, string Weather)? starts = null )
	{
		var made = new StateSkies { Starts = starts ?? (10.4f, "extrasunny") };
		foreach ( var name in Files )
		{
			if ( read( name ) is not { } text || ReadCycle( text ) is not { Count: > 40 } cycle ) continue;
			made.weathers[name] = cycle;
			made.order.Add( name );
		}
		return made.order.Count == 0 ? null : made;
	}

	/// <summary>Everything in one of them that's used: a tag for each number, with what it is at each time of the day.</summary>
	static Dictionary<string, float[]> ReadCycle( string text )
	{
		var result = new Dictionary<string, float[]>();
		// It's all in there again for the middle of the city, where hardly any of it is different
		var end = text.IndexOf( "</region>", StringComparison.Ordinal );
		if ( end > 0 ) text = text[..end];
		for ( var at = 0; (at = text.IndexOf( '<', at )) >= 0; )
		{
			var close = text.IndexOf( '>', at );
			if ( close < 0 ) break;
			var tag = text[(at + 1)..close];
			at = close + 1;
			if ( !used.Contains( tag ) || text.IndexOf( '<', at ) is not (> 0 and var stop) ) continue;
			var values = text[at..stop].Split( (char[])null, StringSplitOptions.RemoveEmptyEntries ).Select( x => float.TryParse( x, NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) && float.IsFinite( v ) ? v : 0 ).ToArray();
			if ( values.Length >= Hours.Length - 1 ) result.TryAdd( tag, values );
		}
		return result;
	}

	public override Mood At( string weather, float hour )
	{
		var called = weather is not null && weathers.ContainsKey( weather ) ? weather.ToLowerInvariant() : order[0];
		var cycle = weathers[called];
		hour = (hour % 24 + 24) % 24;
		var next = 1;
		while ( Hours[next] < hour ) next++;
		var share = (hour - Hours[next - 1]) / (Hours[next] - Hours[next - 1]);
		float Get( string name, float without = 0 ) => cycle.TryGetValue( name, out var v ) ? Mix( v[next - 1], v[next % (Hours.Length - 1)], share ) : without;
		RVec3 Colour( string name ) => new( Get( name + "_r" ), Get( name + "_g" ), Get( name + "_b" ) );

		// Only a third of what falls on something from one direction comes back towards any other
		var direct = Colour( "light_dir_col" ) * (Get( "light_dir_mult" ) / MathF.PI);
		var above = Colour( "light_natural_amb_down_col" ) * Get( "light_natural_amb_down_intensity" );
		var bounce = Colour( "light_directional_amb_col" ) * (Get( "light_directional_amb_intensity" ) * 0.35f);
		var below = Colour( "light_natural_amb_up_col" ) * Get( "light_natural_amb_up_intensity" ) + bounce;
		var way = SunAt( hour, Rises, Sets, Tilt );
		var moonWay = SunAt( (hour + 12.6f) % 24, Rises, Sets, Tilt - 12 );
		var night = way.Z < 0;

		float hdr = Get( "sky_hdr" ), turnsAt = Math.Clamp( Get( "sky_azimuth_transition_position" ), 0.02f, 0.98f ), risesAt = Math.Clamp( Get( "sky_zenith_transition_position" ), 0.02f, 0.98f ), startsAt = Math.Clamp( Get( "sky_zenith_blend_start" ), 0, 0.9f );
		float eastern = Get( "sky_zenith_transition_east_blend" ), western = Get( "sky_zenith_transition_west_blend" );
		var day = Ease( -0.1f, 0.18f, way.Z );
		RVec3 Sky( string name ) => Colour( name ) * (Get( name + "_inten", 1 ) * hdr);
		RVec3 zenith = Sky( "sky_zenith_col" ), upper = Sky( "sky_zenith_transition_col" ), east = Sky( "sky_azimuth_east_col" ), middle = Sky( "sky_azimuth_transition_col" ), west = Sky( "sky_azimuth_west_col" );

		// What a camera would see on average, and how much of that is left once it's used to it
		var seen = Bright( direct ) * MathF.Max( 0.3f, MathF.Abs( night ? moonWay.Z : way.Z ) ) + Bright( above ) * 0.7f + Bright( below ) * 0.3f + (Bright( east ) + Bright( west ) + Bright( upper )) * 0.11f;
		const float bright = 21;
		var unit = Noon / bright * MathF.Pow( Math.Clamp( seen / bright, 0.0005f, 1.2f ), Dimming - 1 );

		// Its lamps are what matters at night, and the sky mustn't be brighter than what they light
		var glare = unit * Mix( 0.4f, 1, day );
		(zenith, upper, east, middle, west) = (zenith * glare, upper * glare, east * glare, middle * glare, west * glare);
		// The game's own is close to black there at noon, which only looks right through its own camera
		zenith += upper * 0.12f;

		// The same way, but just over the horizon
		static RVec3 Level( RVec3 ray ) => new RVec3( ray.X, ray.Y, 0.04f ) * (1 / MathF.Sqrt( MathF.Max( 0.01f, ray.X * ray.X + ray.Y * ray.Y + 0.0016f ) ));

		RVec3 Dome( RVec3 ray )
		{
			// The west is the other way from where the sun comes up
			var across = Math.Clamp( ray.Y * 0.5f + 0.5f, 0, 1 );
			var around = across < turnsAt ? Mix( east, middle, across / turnsAt ) : Mix( middle, west, (across - turnsAt) / (1 - turnsAt) );
			var up = Math.Clamp( ray.Z, 0, 1 );
			var half = Mix( around, upper, Math.Clamp( Mix( eastern, western, across ), 0, 1 ) );
			return up < risesAt ? Mix( around, half, up / risesAt ) : Mix( half, zenith, Math.Clamp( ((up - risesAt) / (1 - risesAt) - startsAt) / (1 - startsAt), 0, 1 ) );
		}

		float fogHdr = Get( "fog_hdr" ) * unit, hazeHdr = Get( "fog_haze_hdr" ) * unit;
		RVec3 near = Colour( "fog_near_col" ) * fogHdr, lit = Colour( "fog_col" ) * fogHdr, moonlit = Colour( "fog_moon_col" ) * fogHdr, away = Colour( "fog_east_col" ) * fogHdr, haze = Colour( "fog_haze_col" ) * hazeHdr;
		float sunPower = MathF.Max( 1, Get( "fog_sun_lighting_calc_pow", 8 ) ), moonPower = MathF.Max( 1, Get( "fog_moon_lighting_calc_pow", 18 ) );
		float fogThick = MathF.Max( 0, Get( "fog_density" ) ) * FogPerMetre, hazeThick = Math.Clamp( Get( "fog_haze_density" ), 0, 60 ) * HazePerMetre;
		RVec3 Fog( RVec3 ray )
		{
			var colour = Mix( away, lit, MathF.Pow( MathF.Max( 0, ray.X * way.X + ray.Y * way.Y + ray.Z * way.Z ), sunPower ) );
			return Mix( colour, moonlit, MathF.Pow( MathF.Max( 0, ray.X * moonWay.X + ray.Y * moonWay.Y + ray.Z * moonWay.Z ), moonPower ) );
		}
		// Haze is behind the fog, so there's less to see of it the more fog there is
		float fogged = 1 - MathF.Exp( -FarOff * fogThick ), hazed = (1 - MathF.Exp( -FarOff * hazeThick )) * (1 - fogged), all = MathF.Max( 0.0001f, fogged + hazed );
		var close = (near * fogThick + haze * hazeThick) * (1 / MathF.Max( 1e-9f, fogThick + hazeThick ));
		var cover = called switch { "extrasunny" => 0.22f, "clear" => 0.32f, "smog" => 0.34f, "clouds" => 0.62f, "clearing" => 0.72f, "foggy" => 0.95f, "halloween" => 0.7f, _ => 0.97f };
		var dull = Ease( 0.6f, 0.97f, cover );
		var sunlight = direct * unit;
		var sky = above * unit;
		var disc = Colour( "sky_sun_disc_col" );
		var mood = new Mood
		{
			// The last of it is lost in the sky right above the horizon, so there's no line where one ends and the other starts
			Dome = Dome, FarFog = x => Mix( (Fog( x ) * fogged + haze * hazed) * (1 / all), Dome( Level( x ) ), Tinged ), NearFog = close,
			FogThick = fogThick, HazeThick = hazeThick, FogFalls = MathF.Max( 0.0002f, Get( "fog_falloff" ) * 0.001f ), FogFrom = Get( "fog_base_height" ),
			Zenith = zenith, Horizon = Mix( east, west, 0.5f ), Haze = Mix( Mix( away, lit, 0.3f ), Mix( east, west, 0.5f ), Tinged ),
			Sun = disc * (MathF.Min( 26, Get( "sky_sun_hdr" ) * unit ) * day * MathF.Max( 0, 1 - dull )), SunSize = 0.013f,
			Glow = Colour( "sky_sun_col" ) * (MathF.Min( 1.4f, hdr * unit * 0.22f ) * day * MathF.Max( 0.1f, 1 - dull )),
			CloudLit = sunlight * (0.34f * (1 - dull * 0.6f)) + sky * 0.75f + Mix( east, west, 0.5f ) * 0.12f,
			CloudDark = sky * 0.55f + Mix( east, west, 0.5f ) * 0.1f,
			Cover = cover, Soft = Mix( 0.4f, 0.9f, dull ), CloudSize = 1.3f, Wind = called == "thunder" ? 2.2f : 1,
			Stars = Get( "sky_stars_iten", 0.8f ) * (1 - day) * (1 - dull) * 0.8f,
			Above = sky, Below = below * unit, Lamps = MathF.Min( unit, 5 ),
			Exposure = 0.74f, Tint = new( 0.5f, 0.5f, 0.5f ), White = MathF.Max( 0.5f, Get( "postfx_tonemap_filmic_w", 4 ) ),
			Film = [Get( "postfx_tonemap_filmic_a", 0.22f ), Get( "postfx_tonemap_filmic_b", 0.3f ), Get( "postfx_tonemap_filmic_c", 0.1f ), Get( "postfx_tonemap_filmic_d", 0.2f ), Get( "postfx_tonemap_filmic_e", 0.01f ), Get( "postfx_tonemap_filmic_f", 0.3f )],
			Saturation = Math.Clamp( Get( "postfx_desaturation", 1 ), 0, 1.5f ), Contrast = 0.35f,
			SunWay = way, MoonWay = moonWay, Light = sunlight, Moon = night ? Math.Clamp( Get( "sky_moon_iten", 2 ) * 0.5f, 0, 1.2f ) * (1 - dull) * Ease( 0, 0.12f, -way.Z ) : 0
		};
		mood.LightWay = night ? new RVec3( moonWay.X, moonWay.Y, MathF.Max( 0.35f, MathF.Abs( moonWay.Z ) ) ) : new RVec3( way.X, way.Y, MathF.Max( 0.16f, way.Z ) );
		mood.LightWay *= 1 / MathF.Sqrt( mood.LightWay.LengthSquared );
		return mood;
	}
}
