using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RageMounts.Core.World;

/// <summary>
/// Red Dead Redemption 2's skies. Its files (w_sunny.xml and fifty more) don't say what colour the sky is. They say what's in the
/// air: how much of it there is, how much dust and how high that goes, and how thick the fog is. The game works the colours out
/// from that and where the sun is, and so does this, once for every height above the horizon.
/// </summary>
internal sealed class RedSkies : Skies
{
	/// <summary>The ones worth picking, and how much of the sky each has clouds in, as those are something the game makes up as it goes.</summary>
	static readonly (string Name, float Cover)[] known =
	[
		("highpressure", 0.14f), ("sunny", 0.26f), ("misty", 0.34f), ("fog", 0.6f), ("clouds", 0.62f), ("overcast", 0.93f), ("overcastdark", 0.98f), ("drizzle", 0.97f), ("shower", 0.86f), ("rain", 0.98f),
		("thunder", 0.96f), ("thunderstorm", 1), ("hurricane", 1), ("hail", 0.92f), ("sleet", 0.96f), ("snowclearing", 0.45f), ("snowlight", 0.72f), ("snow", 0.97f), ("groundblizzard", 0.8f), ("blizzard", 1), ("whiteout", 1), ("sandstorm", 0.5f)
	];

	/// <summary>How bright the sun is before there's any air in front of it, and the moon.</summary>
	const float Sunlight = 20, Moonlight = 0.01f;
	/// <summary>What the brightest of a sunny day comes to, and what that is here before the camera is used to it.</summary>
	const float Noon = 2.9f, Bright0 = 6.4f;
	/// <summary>How dark it still looks once the camera is used to it: nought for not at all, one for as dark as it is.</summary>
	const float Dimming = 0.34f;
	/// <summary>Kilometres to the middle of the earth, and to where there's no air worth counting.</summary>
	const float Ground = 6360, Top = 6420;
	/// <summary>What a kilometre of air at sea level scatters of red, green and blue, and one of dust. The game's files say how many times that there is.</summary>
	static readonly RVec3 air = new( 0.0058f, 0.0135f, 0.0331f ), ozone = new( 0.00065f, 0.00188f, 0.000085f );
	const float Dust = 0.004f, AirHeight = 8;
	const int Heights = 20, Steps = 11, Sunward = 6;
	const float FarOff = 9000, Tinged = 0.3f;

	readonly Dictionary<string, Dictionary<string, float[]>> weathers = new( StringComparer.OrdinalIgnoreCase );
	readonly List<string> order = [];
	/// <summary>The hours that everything in there is for, and how far around the sun is at each of them.</summary>
	float[] hours = [0, 4, 5, 6, 7, 9, 12, 16, 18, 19, 20, 21, 22, 24], turns = [-1.57f, -0.45f, -0.22f, -0.04f, 0, 0.3f, 1.57f, 2.57f, 3.09f, 3.14f, 3.19f, 3.51f, 3.86f, 4.71f];
	float tilt = 35;

	public override IReadOnlyList<string> Weathers => order;
	public override (float, string) Usual => (Starts.Hour, order.Contains( Starts.Weather ) ? Starts.Weather : order[0]);
	public (float Hour, string Weather) Starts { get; init; } = (9.2f, "sunny");

	static IEnumerable<string> Three( params string[] names ) => names.SelectMany( x => new[] { x + "_r", x + "_g", x + "_b" } );
	/// <summary>All that's used of each file.</summary>
	static readonly HashSet<string> used =
	[
		.. Three( "light_dir_col", "sky_scattering_sun_col", "sky_scattering_sky_col", "sky_scattering_moon_col", "ambient_sky_color_mult", "sky_air_glow_base_color", "sky_moon_col", "local_atmosphere_sky_col", "local_atmosphere_direct_light_color", "postfx_correct_col" ),
		"light_dir_mult", "ambient_sky_intensity", "sky_scattering_aerosol_height", "sky_scattering_aerosol_density_scale", "sky_scattering_aerosol_absorption_scale", "sky_scattering_mie_scatter", "sky_scattering_mie_intensity",
		"sky_scattering_molecule_desnity_scaler", "sky_scattering_ozone_concentration", "sky_scattering_moon_intensity_multiplier", "sky_scattering_multiple_scattering_intensity", "sky_air_glow_base_intensity", "sky_stars_iten",
		"local_atmosphere_fog_density", "local_atmosphere_fog_height", "local_atmosphere_fog_falloff", "local_atmosphere_localized_fog_density_mult", "local_atmosphere_sky_intensity", "local_atmosphere_direct_light_intensity",
		"local_atmosphere_anisotropy_high_density", "local_atmosphere_dir_light_scattering_strength", "postfx_desaturation"
	];

	/// <param name="read">Gives the text of one of those, or null.</param>
	/// <param name="time">What says which hours they're for, or null.</param>
	/// <param name="kind">For somewhere that has its own of some of them, what those end with.</param>
	public static RedSkies Read( Func<string, string> read, string time, string kind = null, (float Hour, string Weather)? starts = null )
	{
		var made = new RedSkies { Starts = starts ?? (9.2f, "sunny") };
		if ( time is not null ) made.ReadHours( time );
		foreach ( var (name, _) in known )
			if ( ((kind is null ? null : read( $"{name}_{kind}" )) ?? read( name )) is { } text && made.ReadCycle( text ) is { Count: > 40 } cycle ) { made.weathers[name] = cycle; made.order.Add( name ); }
		return made.order.Count == 0 ? null : made;
	}

	/// <summary>Adds one that's only for some mission, if it's there.</summary>
	/// <returns>What to ask for it by.</returns>
	public string Add( string name, Func<string, string> read )
	{
		if ( name is null || weathers.ContainsKey( name ) ) return name;
		if ( read( name ) is not { } text || ReadCycle( text ) is not { Count: > 40 } cycle ) return null;
		weathers[name] = cycle;
		return name;
	}

	/// <summary>Each is called something like "09:00 = 0.30", which is the hour and how far around the sun is.</summary>
	void ReadHours( string text )
	{
		static float Number( string s ) => float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) && float.IsFinite( v ) ? v : float.NaN;
		static string Quoted( string s, string what ) => s.IndexOf( what + "=\"", StringComparison.Ordinal ) is >= 0 and var at && s.IndexOf( '"', at + what.Length + 2 ) is > 0 and var end ? s[(at + what.Length + 2)..end] : "";
		List<float> found = [], around = [];
		foreach ( var one in text.Split( "<sample" ).Skip( 1 ) )
		{
			var (hour, turn) = (Number( Quoted( one, " hour" ) ), Number( Quoted( one, " name" ).Split( '=' )[^1].Trim() ));
			if ( float.IsNaN( hour ) || float.IsNaN( turn ) || found.Count > 0 && hour <= found[^1] ) return;
			// It only ever goes on
			while ( around.Count > 0 && turn < around[^1] ) turn += MathF.Tau;
			found.Add( hour );
			around.Add( turn );
		}
		if ( found.Count != 13 || found[0] != 0 ) return;
		(hours, turns) = ([.. found, 24], [.. around, around[0] + MathF.Tau]);
		if ( Number( Quoted( text, " sun_roll" ) ) is > 90 and < 170 and var roll ) tilt = roll - 90;
	}

	Dictionary<string, float[]> ReadCycle( string text )
	{
		var result = new Dictionary<string, float[]>();
		// It's all in there again for towns, where hardly any of it is different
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
			if ( values.Length >= hours.Length - 1 ) result.TryAdd( tag, values );
		}
		return result;
	}

	RVec3 Way( float turn, float over )
	{
		var (up, east) = MathF.SinCos( turn );
		var (away, height) = MathF.SinCos( over * MathF.PI / 180 );
		return new( -up * away, -east, up * height );
	}

	static RVec3 Fade( RVec3 much ) => new( MathF.Exp( -much.X ), MathF.Exp( -much.Y ), MathF.Exp( -much.Z ) );

	/// <summary>What's in the air, and what that does to light on its way through.</summary>
	readonly struct Air( float molecules, float dust, float dustHeight, float soaks, float ozoned )
	{
		readonly float dustHeight = MathF.Max( 0.2f, dustHeight );
		public RVec3 Scatters( float height ) => air * (molecules * MathF.Exp( -height / AirHeight ));
		public float Dusty( float height ) => dust * MathF.Exp( -height / dustHeight );
		public RVec3 Takes( float height )
		{
			var much = Dusty( height ) * (1 + 0.11f * soaks);
			return Scatters( height ) + new RVec3( much, much, much ) + ozone * (ozoned * MathF.Max( 0, 1 - MathF.Abs( height - 25 ) / 15 ));
		}

		/// <summary>How much of the sun's light gets to somewhere, for how high the sun is there.</summary>
		public RVec3 From( float height, float sine )
		{
			float r = Ground + height, half = r * sine, inside = half * half - r * r + Top * Top;
			// The earth is in the way, though not all at once
			var lowest = -MathF.Sqrt( MathF.Max( 0, 1 - Ground / r * (Ground / r) ) );
			var shown = Math.Clamp( (sine - lowest + 0.012f) / 0.024f, 0, 1 );
			if ( shown <= 0 || inside <= 0 ) return default;
			var length = MathF.Sqrt( inside ) - half;
			RVec3 sum = default;
			for ( var i = 0; i < Sunward; i++ )
			{
				// Closer together where there's more air
				float a = i / (float)Sunward, b = (i + 1f) / Sunward, from = length * a * a, to = length * b * b, at = (from + to) / 2;
				sum += Takes( MathF.Max( 0, MathF.Sqrt( r * r + at * at + 2 * r * at * sine ) - Ground ) ) * (to - from);
			}
			return Fade( sum ) * shown;
		}
	}

	/// <summary>What light comes from a height above the horizon, by what it was scattered by. Which way around that is only matters for how much of it comes this way.</summary>
	/// <param name="towards">One for looking to the side the sun is on, minus one for the other. It's higher over whatever is that way.</param>
	static (RVec3[] ByAir, RVec3[] ByDust) Scatter( in Air air, float sine, float towards )
	{
		RVec3[] byAir = new RVec3[Heights], byDust = new RVec3[Heights];
		var level = MathF.Sqrt( MathF.Max( 0, 1 - sine * sine ) ) * towards / Ground;
		for ( var n = 0; n < Heights; n++ )
		{
			// Most of what changes does so right over the horizon
			var up = MathF.Max( 0.003f, MathF.Pow( n / (Heights - 1f), 2 ) );
			var half = Ground * up;
			var length = MathF.Sqrt( half * half - Ground * Ground + Top * Top ) - half;
			RVec3 gone = default, first = default, second = default;
			for ( var i = 0; i < Steps; i++ )
			{
				float a = i / (float)Steps, b = (i + 1f) / Steps, from = length * a * a, to = length * b * b, at = (from + to) / 2;
				var height = MathF.Max( 0, MathF.Sqrt( Ground * Ground + at * at + 2 * Ground * at * up ) - Ground );
				var takes = air.Takes( height ) * (to - from);
				var here = Times( air.From( height, Math.Clamp( sine + at * level, -1, 1 ) ), Fade( gone + takes * 0.5f ) ) * (to - from);
				first += Times( here, air.Scatters( height ) );
				second += here * air.Dusty( height );
				gone += takes;
			}
			(byAir[n], byDust[n]) = (first, second);
		}
		return (byAir, byDust);
	}

	static RVec3 Pick( RVec3[] from, float up )
	{
		var at = MathF.Sqrt( Math.Clamp( up, 0, 1 ) ) * (Heights - 1);
		var i = Math.Min( Heights - 2, (int)at );
		return Mix( from[i], from[i + 1], at - i );
	}

	static float Dot( RVec3 a, RVec3 b ) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
	/// <summary>How much of what dust or water scatters goes on in almost the same direction.</summary>
	static float Ahead( float cosine, float much ) => (1 - much * much) / (4 * MathF.PI * MathF.Pow( MathF.Max( 0.001f, 1 + much * much - 2 * much * cosine ), 1.5f ));

	public override Mood At( string weather, float hour )
	{
		var called = weather is not null && weathers.ContainsKey( weather ) ? weather.ToLowerInvariant() : order[0];
		var cycle = weathers[called];
		hour = (hour % 24 + 24) % 24;
		var next = 1;
		while ( hours[next] < hour ) next++;
		var share = (hour - hours[next - 1]) / (hours[next] - hours[next - 1]);
		float Get( string name, float without = 0 ) => cycle.TryGetValue( name, out var v ) ? Mix( v[next - 1], v[next % (hours.Length - 1)], share ) : without;
		RVec3 Colour( string name ) => new( Get( name + "_r", 1 ), Get( name + "_g", 1 ), Get( name + "_b", 1 ) );

		var turn = Mix( turns[next - 1], turns[next], share );
		var way = Way( turn, tilt );
		var moonWay = Way( turn + MathF.PI + 0.16f, tilt - 14 );
		var night = way.Z < -0.03f;
		var day = Ease( -0.1f, 0.12f, way.Z );
		var cover = known.FirstOrDefault( x => called.StartsWith( x.Name, StringComparison.Ordinal ) && (called.Length == x.Name.Length || called[x.Name.Length] == '_') ).Cover;
		var dull = Ease( 0.62f, 0.98f, cover );

		var there = new Air( MathF.Max( 0.1f, Get( "sky_scattering_molecule_desnity_scaler", 1 ) ), Dust * MathF.Max( 0, Get( "sky_scattering_aerosol_density_scale", 1 ) ), Get( "sky_scattering_aerosol_height", 1.2f ), Get( "sky_scattering_aerosol_absorption_scale", 0.1f ), Get( "sky_scattering_ozone_concentration" ) );
		var tightness = Math.Clamp( Get( "sky_scattering_mie_scatter", 0.8f ), 0.2f, 0.82f );
		var dusty = Get( "sky_scattering_mie_intensity", 1 );
		var again = 0.1f * Get( "sky_scattering_multiple_scattering_intensity", 1 );
		var (byAir, byDust) = Scatter( there, way.Z, 1 );
		var (offAir, offDust) = way.Z < 0.5f ? Scatter( there, way.Z, -1 ) : (byAir, byDust);
		var across = 1 / MathF.Sqrt( MathF.Max( 0.0001f, way.X * way.X + way.Y * way.Y ) );
		var (moonAir, moonDust) = night || way.Z < 0.05f ? Scatter( there, MathF.Max( 0.05f, moonWay.Z ), 0 ) : (null, null);
		// A camera takes what a high sun makes of white for white
		var sunColour = Times( Colour( "sky_scattering_sun_col" ), new RVec3( 0.96f, 1.03f, 1.2f ) ) * Sunlight;
		var skyColour = Colour( "sky_scattering_sky_col" );
		var moonColour = Colour( "sky_scattering_moon_col" ) * (Moonlight * MathF.Max( 0.1f, Get( "sky_scattering_moon_intensity_multiplier", 0.3f ) ) * (1 - day));
		var glow = Tone( Colour( "sky_air_glow_base_color" ), 0.7f ) * (Get( "sky_air_glow_base_intensity", 0.1f ) * 0.016f);

		RVec3 Clear( RVec3 ray )
		{
			var up = MathF.Max( 0, ray.Z );
			float toSun = Dot( ray, way ), around = 3 / (16 * MathF.PI) * (1 + toSun * toSun);
			var flat = MathF.Sqrt( MathF.Max( 0.0001f, ray.X * ray.X + ray.Y * ray.Y ) );
			var side = Math.Clamp( (ray.X * way.X + ray.Y * way.Y) * across / flat * 0.5f + 0.5f, 0, 1 );
			var made = Times( Times( Mix( Pick( offAir, up ), Pick( byAir, up ), side ), skyColour ) * (around + again) + Mix( Pick( offDust, up ), Pick( byDust, up ), side ) * ((Ahead( toSun, tightness ) + again) * dusty), sunColour );
			if ( moonAir is not null )
			{
				var toMoon = Dot( ray, moonWay );
				made += Times( Pick( moonAir, up ) * (3 / (16 * MathF.PI) * (1 + toMoon * toMoon) + again) + Pick( moonDust, up ) * (Ahead( toMoon, tightness ) + again), moonColour );
			}
			return made + glow;
		}

		// What gets through the clouds comes from everywhere, and a third as much of it from right over the horizon
		var beam = Times( there.From( 0.1f, way.Z ), sunColour );
		var under = (beam * MathF.Max( 0.03f, way.Z ) * 0.3f + new RVec3( 0.9f, 1, 1.12f ) * (Sunlight * 0.012f * day) + moonColour * 0.4f) * (1 / MathF.PI) + glow;
		under = Tone( under, 0.55f );
		RVec3 Whole( RVec3 ray ) => Mix( Clear( ray ), under * ((1 + 2 * MathF.Max( 0, ray.Z )) / 1.6f), dull * 0.94f );

		// The light from all of it at once
		RVec3 above = default, level = default;
		var weight = 0f;
		for ( var ring = 0; ring < 4; ring++ )
			for ( var n = 0; n < 8; n++ )
			{
				var up = MathF.Sqrt( (ring + 0.5f) / 4 );
				var (sin, cos) = MathF.SinCos( (n + ring * 0.5f) * MathF.Tau / 8 );
				var out_ = MathF.Sqrt( 1 - up * up );
				above += Whole( new( cos * out_, sin * out_, up ) );
				if ( ring == 0 ) level += Whole( new( cos, sin, 0.04f ) ) * 0.125f;
				weight++;
			}
		above = Times( above * (1 / weight), Colour( "ambient_sky_color_mult" ) ) * (1.25f * MathF.Max( 0.5f, Get( "ambient_sky_intensity", 1 ) ));

		// The files' own colour for it is the moon's too, whenever that's what there is
		var strength = Get( "light_dir_mult", 1 );
		var moonbeam = Times( Colour( "light_dir_col" ), new RVec3( 0.8f, 0.9f, 1 ) ) * (Moonlight * 2.2f * strength * Ease( 0.02f, 0.2f, MathF.Abs( moonWay.Z ) ));
		var direct = (night ? moonbeam * Ease( 0.03f, 0.12f, -way.Z ) : Times( beam, Colour( "light_dir_col" ) ) * (strength * Ease( -0.02f, 0.03f, way.Z ))) * ((1 - dull * 0.95f) / MathF.PI);
		var below = (direct * MathF.Max( 0.05f, night ? MathF.Abs( moonWay.Z ) : way.Z ) + above * 0.8f) * 0.18f;
		below = Times( below, new RVec3( 1.12f, 1, 0.82f ) );

		// What a camera would see on average, and how much of that is left once it's used to it
		var seen = Skies.Bright( direct ) * MathF.Max( 0.3f, MathF.Abs( night ? moonWay.Z : way.Z ) ) + Skies.Bright( above ) * 0.7f + Skies.Bright( below ) * 0.3f + Skies.Bright( level ) * 0.3f;
		var unit = Noon / Bright0 * MathF.Pow( Math.Clamp( seen / Bright0, 0.00002f, 1.2f ), Dimming - 1 );
		var glare = unit * Mix( 0.8f, 1, day ) * Mix( 1, 0.55f, dull * day );
		RVec3 Dome( RVec3 ray ) => Whole( ray ) * glare;
		static RVec3 Low( RVec3 ray ) => new RVec3( ray.X, ray.Y, 0.04f ) * (1 / MathF.Sqrt( MathF.Max( 0.01f, ray.X * ray.X + ray.Y * ray.Y + 0.0016f ) ));

		// Fog is lit by the sun, mostly on towards whoever looks into it, and by the sky from everywhere
		var fogLit = Times( direct, Colour( "local_atmosphere_direct_light_color" ) ) * (MathF.PI * Get( "local_atmosphere_direct_light_intensity", 1 ));
		var fogSky = Times( above, Colour( "local_atmosphere_sky_col" ) ) * Math.Clamp( Get( "local_atmosphere_sky_intensity", 1 ), 0.2f, 2 );
		float ahead = Math.Clamp( Get( "local_atmosphere_anisotropy_high_density", 0.8f ), 0, 0.78f ), forward = 0.45f * Math.Clamp( Get( "local_atmosphere_dir_light_scattering_strength", 1 ), 0, 1 );
		var lamp = night ? moonWay : way;
		RVec3 Fog( RVec3 ray ) => (fogLit * (Ahead( Dot( ray, lamp ), ahead ) * forward + (1 - forward) / (4 * MathF.PI)) + fogSky) * unit;

		float thick = Math.Clamp( Get( "local_atmosphere_fog_density", 0.0003f ), 0, 0.03f ), hazy = (0.0135f * Get( "sky_scattering_molecule_desnity_scaler", 1 ) + Dust * Get( "sky_scattering_aerosol_density_scale", 1 )) * 0.001f;
		// Haze is behind the fog, so there's less to see of it the more fog there is
		float fogged = 1 - MathF.Exp( -FarOff * thick ), hazed = (1 - MathF.Exp( -FarOff * hazy )) * (1 - fogged), all = MathF.Max( 0.0001f, fogged + hazed );
		var beside = new RVec3( -lamp.Y, lamp.X, 0 ) * (1 / MathF.Sqrt( MathF.Max( 0.01f, lamp.X * lamp.X + lamp.Y * lamp.Y ) ));
		var close = (Fog( beside ) * thick + Dome( Low( beside ) ) * hazy) * (1 / MathF.Max( 1e-9f, thick + hazy ));
		var tint = fogLit * 0.35f + fogSky;
		tint = Mix( new( 1, 1, 1 ), tint * (1 / MathF.Max( 1e-9f, MathF.Max( tint.X, MathF.Max( tint.Y, tint.Z ) ) )), 0.45f );

		var sunlight = direct * unit;
		var sky = above * unit;
		var horizon = level * glare;
		var mood = new Mood
		{
			// The last of it is lost in the sky right above the horizon, so there's no line where one ends and the other starts
			Dome = Dome, FarFog = x => Mix( (Fog( x ) * fogged + Dome( Low( x ) ) * hazed) * (1 / all), Dome( Low( x ) ), Tinged ), NearFog = close,
			FogThick = thick, HazeThick = hazy, FogFalls = 1 / MathF.Max( 50, Get( "local_atmosphere_fog_falloff", 500 ) ), FogFrom = Get( "local_atmosphere_fog_height", 100 ),
			Mist = Math.Clamp( thick + Get( "local_atmosphere_localized_fog_density_mult" ) * 0.05f, 0.0004f, 0.012f ), MistColour = tint, Shafts = night ? 1 : 2.6f * forward / 0.45f,
			Zenith = Dome( new( 0, 0, 1 ) ), Horizon = horizon, Haze = Mix( Fog( beside ), horizon, hazed / all ),
			Sun = Times( there.From( 0.1f, way.Z ), new RVec3( 1, 0.98f, 0.94f ) ) * (26 * day * (1 - dull)), SunSize = 0.012f,
			Glow = Times( there.From( 0.1f, way.Z ), new RVec3( 1, 0.9f, 0.75f ) ) * (0.5f * day * MathF.Max( 0.05f, 1 - dull )),
			CloudLit = sunlight * (0.36f * (1 - dull * 0.6f)) + sky * 0.8f + horizon * 0.12f, CloudDark = sky * 0.55f + horizon * 0.1f,
			Cover = cover, Soft = Mix( 0.42f, 0.9f, dull ), CloudSize = 1.25f, Wind = called.StartsWith( "thunder", StringComparison.Ordinal ) || called.StartsWith( "hurricane", StringComparison.Ordinal ) || called.Contains( "blizzard" ) ? 2.4f : 1,
			Stars = (1 - Ease( -0.24f, -0.06f, way.Z )) * (1 - dull) * 0.9f,
			Above = sky, Below = below * unit, Lamps = MathF.Min( unit, 5 ),
			Exposure = 0.74f, Tint = Colour( "postfx_correct_col" ) * 0.5f, White = 4, Film = [0.22f, 0.3f, 0.1f, 0.2f, 0.01f, 0.3f],
			Saturation = Math.Clamp( Get( "postfx_desaturation", 1 ), 0, 1.5f ), Contrast = 0.35f,
			SunWay = way, MoonWay = moonWay, Light = sunlight, Moon = night ? (1 - dull) * Ease( 0.03f, 0.15f, -way.Z ) : 0
		};
		mood.LightWay = night ? new RVec3( moonWay.X, moonWay.Y, MathF.Max( 0.35f, MathF.Abs( moonWay.Z ) ) ) : new RVec3( way.X, way.Y, MathF.Max( 0.12f, way.Z ) );
		mood.LightWay *= 1 / MathF.Sqrt( mood.LightWay.LengthSquared );
		return mood;
	}
}
