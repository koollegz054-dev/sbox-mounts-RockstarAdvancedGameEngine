using RageMounts.Core;
using RageMounts.Core.World;
using RageMounts.Mounting;
using Sandbox.Rendering;

namespace RageMounts.Gameplay;

/// <summary>
/// The sky, sun, light and haze over a game's map, from the game's own tables of what each weather is like at every time of
/// the day. The haze ends where the map does, as both games have it, so nothing is ever seen turning up at the edge.
/// </summary>
[Hide]
public sealed class WorldAir : Rung7
{
	/// <summary>Which game's, by the name of its mount.</summary>
	[Property] public string Mount { get; set; } = "";
	/// <summary>Which of the game's maps, if it has several.</summary>
	[Property] public int Which { get; set; }

	/// <summary>Seconds one of the games' hours takes while time passes, and to go from one weather to another.</summary>
	const float HourLasts = 120, WeatherTakes = 9;
	/// <summary>Seconds between changing colours, and between changing what lights everything, which costs a little more.</summary>
	const float ColourEvery = 0.1f, LightEvery = 1.5f;
	const int CubeSize = 8;
	/// <summary>For GTA V's sky and what it fades into, and seconds between changing those.</summary>
	const int DomeSize = 32, FarSize = 16;
	const float DomeEvery = 0.6f;
	/// <summary>Metres over which things turn from the colour of what's close to that of what's far.</summary>
	const float FarFrom = 3500;

	/// <summary>The one over the map that's open, if any.</summary>
	public static WorldAir Current { get; private set; }

	RageGameMount game;
	Skies skies;
	DirectionalLight sun;
	SkyBox2D sky;
	Fog fog;
	ColorAdjustments picture;
	Tonemapping lens;
	Bloom bloom;
	/// <summary>How the game makes a picture of it all, or null if that couldn't be set up.</summary>
	Material curve;
	/// <summary>The sky's material, twice. s&amp;box only takes in a new picture to light things by along with another material.</summary>
	readonly Material[] materials = new Material[2];
	readonly Texture[] cubes = new Texture[2];
	int current;
	/// <summary>Whatever the fog takes its colours from, for GTA V.</summary>
	Material air;
	readonly Queue<Texture> old = new();
	Texture dome, far;
	float nextDome, thick, thickAt = float.NaN;
	string weather, before;
	float turning = 1, nextColour, nextLight;
	bool stale = true;
	RVec3 litAbove, litBelow;
	/// <summary>The weather of the place someone's in, if it has its own, and how much of that has set in.</summary>
	string local;
	float share;
	Snowfall falling;
	/// <summary>Seconds it takes to.</summary>
	const float LocalTakes = 7;

	/// <summary>What time it is there, from 0 to 24.</summary>
	public float Hour { get; private set; } = -1;
	internal string Weather => weather;
	internal IReadOnlyList<string> Weathers => skies?.Weathers ?? [];
	/// <summary>Where everything has disappeared into the haze, in metres.</summary>
	internal static float Sight( RageGameMount game ) => game.Sight * Math.Clamp( RageSystem.Sight, 0.4f, 2 );

	protected override void OnEnabled() => Current = this;

	protected override void OnStart()
	{
		if ( !Scene.IsEditor ) _ = Begin();
	}

	Task beginning;

	/// <summary>Gets the sky ready, once. The map asks for it while the loading screen is still up, as it takes a slow PC a while.</summary>
	internal Task Begin() => beginning ??= Open();

	void Find()
	{
		sun = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault( x => x.GameObject.Name == "Sun" );
		sky = Scene.GetAllComponents<SkyBox2D>().FirstOrDefault();
		fog = Scene.GetAllComponents<Fog>().FirstOrDefault( x => x.GameObject.Name == "Air" );
		picture = Scene.GetAllComponents<ColorAdjustments>().FirstOrDefault( x => x.GameObject.Name == "Air" );
		bloom = Scene.GetAllComponents<Bloom>().FirstOrDefault( x => x.GameObject.Name == "Air" );
		lens = Scene.GetAllComponents<Tonemapping>().FirstOrDefault( x => x.GameObject.Name == "Air" );
	}

	async Task Open()
	{
		try
		{
			if ( await Sandbox.Mounting.Directory.Mount( Mount ) is not RageGameMount { IsMounted: true } mount || !await mount.PrepareAsync() ) return;
			mount.Part = Which;
			var clock = System.Diagnostics.Stopwatch.StartNew();
			var (read, moon, stars) = await GameTask.RunInThreadAsync( () => mount.Try( "its skies", () => { var (m, s) = mount.ReadSkyPictures(); _ = (mount.Snow, mount.WeatherZones); return (mount.ReadSkies(), m, s); } ) );
			if ( !this.IsValid() ) return;
			var reading = clock.Elapsed.TotalSeconds;
			Find();
			if ( read is null || !sky.IsValid() || !sun.IsValid() || !fog.IsValid() ) { mount.Say( "its skies couldn't be read, so this one is s&box's" ); return; }
			(Texture moonPicture, Texture starPicture) = (moon is null ? null : mount.Upload( new PreparedTexture( moon ) ), stars is null ? null : mount.Upload( new PreparedTexture( stars ) ));
			// Until there's a real one. A flat picture is no substitute.
			var nothing = Texture.CreateCube( 1, 1 ).WithFormat( ImageFormat.RGBA16161616F ).WithData( new byte[6 * 8] ).Finish();
			for ( var i = 0; i < materials.Length; i++ )
			{
				materials[i] = Material.Create( $"rage_sky_{mount.Ident}_{i}", "shaders/rage_sky.shader" );
				if ( moonPicture is not null ) materials[i].Set( "g_tMoon", moonPicture );
				if ( starPicture is not null ) materials[i].Set( "g_tStars", starPicture );
				materials[i].Set( "g_tFar", nothing );
			}
			(game, skies) = (mount, read);
			curve = Material.Create( $"rage_lens_{mount.Ident}", "shaders/rage_lens.shader" );
			if ( !curve.IsValid() || curve.IsError ) curve = null;
			game.Say( $"its skies have {skies.Weathers.Count} weathers: {string.Join( ", ", skies.Weathers )}. Read in {reading:0.0} s and set up in {clock.Elapsed.TotalSeconds - reading:0.0} s" );
		}
		catch ( Exception e ) when ( e is not TaskCanceledException ) { Log.Warning( e, $"The sky couldn't be set up: {e.Message}" ); }
	}

	protected override void OnUpdate()
	{
		if ( skies is null || !sky.IsValid() || !sun.IsValid() || !fog.IsValid() ) return;
		// Save the running clock across cuts and skips.
		var scene = RageCutscenePlayer.Setting is not null ? game.SkyOf( RageCutscenePlayer.Named, RageCutscenePlayer.Sky, skies ) : null;
		if ( scene?.Hour is not null && !clockHeld ) (savedHour, savedRequest) = (Hour, RageSystem.Hour);
		if ( scene?.Hour is null && clockHeld )
		{
			Hour = savedHour;
			asked = Hour >= 0 && savedRequest == RageSystem.Hour ? savedRequest : float.NaN;
			stale = true;
		}
		if ( inScene != (scene is not null) ) nextDome = nextLight = nextColour = 0;
		var usual = skies.Usual;
		if ( usual.Hour != usualHour ) { usualHour = usual.Hour; if ( RageSystem.Hour < 0 ) asked = float.NaN; }
		var wanted = scene?.Weather ?? skies.Weathers.FirstOrDefault( x => x.Equals( RageSystem.Weather, StringComparison.OrdinalIgnoreCase ) ) ?? usual.Weather;
		if ( weather != wanted ) { (before, weather, turning, stale) = (weather, wanted, weather is null || scene is not null || inScene ? 1 : 0, true); }
		inScene = scene is not null;
		clockHeld = scene?.Hour is not null;
		if ( turning < 1 ) { turning = Math.Min( 1, turning + Time.Delta / WeatherTakes ); stale = true; }

		if ( scene?.Hour is { } specified )
		{
			var hour = (specified % 24 + 24) % 24;
			if ( hour != Hour ) (Hour, stale) = (hour, true);
		}
		else
		{
			if ( RageSystem.Hour is var asks && asks != asked ) (asked, Hour, stale) = (asks, asks < 0 ? usual.Hour : asks % 24, true);
			if ( RageSystem.TimePasses ) (Hour, stale) = ((Hour + Time.Delta / HourLasts) % 24, true);
		}
		Interior();
		var sight = Sight( game );
		if ( sight != shownSight ) (shownSight, stale) = (sight, true);
		Visit();
		// There's no telling whether a cutscene is indoors
		var snows = turning >= 1 ? Flakes( weather ) : MathX.Lerp( Flakes( before ), Flakes( weather ), turning );
		if ( share > 0 ) snows = MathX.Lerp( snows, Flakes( local ), share );
		(falling ??= new( GameObject )).Update( RageCutscenePlayer.Setting is not null ? 0 : snows );

		if ( Eye != eyed || Ending != ended ) Colour();
		Thicken( sight );
		if ( !stale || RealTime.Now < nextColour ) return;
		nextColour = RealTime.Now + ColourEvery;
		stale = false;
		var mood = skies.At( weather, Hour );
		if ( turning < 1 && before is not null ) mood = Mood.Between( skies.At( before, Hour ), mood, turning );
		if ( share > 0 ) mood = Mood.Between( mood, skies.At( local, Hour ), share * share * (3 - 2 * share) );
		Show( mood, sight );
		Snow.Lie( Scene, game, weather.Equals( "snowy", StringComparison.OrdinalIgnoreCase ) ? turning : before?.Equals( "snowy", StringComparison.OrdinalIgnoreCase ) == true ? 1 - turning : 0 );
		RageSystem.SkyStatus = $"{Hour.ToString( "0.00", System.Globalization.CultureInfo.InvariantCulture )}|{weather}|{string.Join( ",", skies.Weathers )}";
	}
	float asked = float.NaN, shownSight, usualHour = float.NaN;
	bool inScene, clockHeld;
	float savedHour, savedRequest, checkRoom, room, inside, litRoom;
	internal bool Indoors => room > 0.5f;

	// Room bounds include some pavements. Require a roof over the camera as well.
	void Interior()
	{
		if ( RealTime.Now >= checkRoom )
		{
			checkRoom = RealTime.Now + 0.2f;
			inside = 0;
			if ( Scene.Camera is { } camera && camera.IsValid() && RageWorld.Current is { Ready: true } world && world.Host == game )
			{
				var eye = camera.WorldPosition;
				// Most exterior probes miss immediately. Mesh roofs can be single-sided.
				var above = eye + Vector3.Up * (14 * RageAxes.InchesPerMetre);
				bool Blocked( Vector3 a, Vector3 b )
				{
					var hit = Scene.Trace.Ray( a, b ).WithTag( "world" ).Run();
					return hit.Hit && !hit.StartedSolid;
				}
				if ( Blocked( eye, above ) || Blocked( above, eye ) )
				{
					var here = game.Axes.FromPosition( new( eye.x, eye.y, eye.z ) );
					foreach ( var building in world.Map.Rooms )
					{
						var d = here - building.Middle;
						if ( MathF.Abs( d.X ) > building.Half.X || MathF.Abs( d.Y ) > building.Half.Y || MathF.Abs( d.Z ) > building.Half.Z ) continue;
						inside = 1;
						break;
					}
					// Rooms without a bounds entry still have walls. Avoid darkening open bridges and awnings.
					if ( inside == 0 )
					{
						var across = Vector3.Right * (10 * RageAxes.InchesPerMetre);
						var along = Vector3.Forward * (10 * RageAxes.InchesPerMetre);
						int Wall( Vector3 by ) => Blocked( eye, eye + by ) ? 1 : 0;
						if ( Wall( across ) + Wall( -across ) + Wall( along ) + Wall( -along ) >= 3 ) inside = 1;
					}
				}
			}
		}
		if ( room == inside ) return;
		room = Math.Clamp( room + (inside > room ? 1 : -1) * RealTime.Delta * 3, 0, 1 );
		stale = true;
	}
	Vector3 shining;

	/// <summary>How hard it snows in one of the games' weathers.</summary>
	static float Flakes( string weather ) => weather?.ToLowerInvariant() switch { "snowy" or "blizzard" or "whiteout" or "groundblizzard" => 1, "snow" => 0.7f, "snowlight" or "xmas" or "sleet" => 0.35f, { } x when x.Contains( "blizzard_" ) || x.StartsWith( "whiteout_" ) => 1, { } x when x.StartsWith( "snow_" ) => 0.7f, { } x when x.StartsWith( "snowlight_" ) => 0.35f, _ => 0 };

	/// <summary>Some places have a weather of their own, for whoever hasn't picked one: it always snows in Cochinay.</summary>
	void Visit()
	{
		var (found, much) = ((string)null, 0f);
		if ( !inScene && string.IsNullOrEmpty( RageSystem.Weather ) && Scene.Camera is { } camera )
		{
			var place = RageCutscenePlayer.Setting ?? game.Axes.FromPosition( new( camera.WorldPosition.x, camera.WorldPosition.y, camera.WorldPosition.z ) );
			foreach ( var zone in game.WeatherZones ) if ( zone.At( place, Hour ) is var here && here > much ) (found, much) = (zone.Weather, here);
		}
		// One has to go before another can come, but a cutscene starts wherever it does
		var cut = RageCutscenePlayer.Setting is not null;
		if ( share <= 0 || cut ) local = found;
		var target = local is not null && local == found ? much : 0;
		if ( MathF.Abs( target - share ) < 0.002f ) return;
		share = cut ? target : target > share ? Math.Min( target, share + Time.Delta / LocalTakes ) : Math.Max( target, share - Time.Delta / LocalTakes );
		stale = true;
	}

	/// <summary>How much of Dead Eye there is to see, from 0 to 1. The colours it has then are from the game's own settings for it.</summary>
	internal static float Eye;
	static readonly Vector3 EyeTint = new( 1.443f, 0.7216f, 0.2745f );
	const float EyeSaturation = 0.5f;
	/// <summary>Whether it's the end of Red Dead, which stops in red and black. That's also from the game's own settings.</summary>
	internal static bool Ending;
	static readonly (Vector3 Tint, float Contrast, float Gamma) End = (new( 0.811765f, 0, 0 ), 2.01f, 0.512f);
	float eyed;
	bool ended;
	Mood last;

	/// <summary>Colours the picture, for the hour it is and whatever whoever is playing sees in it.</summary>
	void Colour()
	{
		(eyed, ended) = (Eye, Ending);
		if ( last is null || curve is null ) return;
		curve.Set( "g_flContrast", ended ? End.Contrast : last.Contrast );
		if ( last.Film is { Length: 6 } film )
		{
			curve.Set( "g_vFilm", new Vector4( film[0], film[1], film[2], film[3] ) );
			curve.Set( "g_vFilmEnd", new Vector4( film[4], film[5], 1, 0 ) );
		}
		curve.Set( "g_flGamma", ended ? End.Gamma : last.Gamma );
		if ( ended ) { curve.Set( "g_vTint", End.Tint ); curve.Set( "g_flSaturation", 1f ); return; }
		curve.Set( "g_vTint", Plain( last.Tint ) * Vector3.Lerp( Vector3.One, EyeTint, eyed ) );
		curve.Set( "g_flSaturation", last.Saturation * MathX.Lerp( 1, EyeSaturation, eyed ) );
	}

	static Color Tint( RVec3 c ) => new( c.X, c.Y, c.Z );
	static Vector3 Plain( RVec3 c ) => new( c.X, c.Y, c.Z );

	void Show( Mood mood, float sight )
	{
		sun.LightColor = Tint( mood.Light ) * (1 - room * 0.94f);
		if ( bloom.IsValid() )
		{
			bloom.Strength = 1.05f - 0.37f * room;
			bloom.Threshold = 0.68f - 0.16f * Dark( mood );
		}
		// All of the shadows have to be drawn again whenever it moves
		var way = Plain( mood.LightWay );
		if ( Vector3.Dot( way, shining ) < 0.99997f ) { shining = way; sun.WorldRotation = Rotation.LookAt( -way ); }
		Scene.RenderAttributes.Set( "RageLamps", new Vector4( mood.Lamps, mood.Lamps * Dark( mood ), 0, 0 ) );
		if ( mood.Dome is not null ) Paint( mood );
		else
		{
			(fog.Mode, fog.ColorSource, fog.Color, fog.ColorScale) = (FogMode.Distance, FogColorSource.Constant, Tint( mood.Haze * 0.45f + mood.Horizon * 0.45f + mood.Zenith * 0.1f ), 1);
			var start = Math.Min( mood.HazeStart, sight * 0.25f );
			(fog.DistanceRange, fog.FalloffExponent, fog.MaximumOpacity) = (new Vector2( start, sight ) * RageAxes.InchesPerMetre, mood.HazeBend, mood.HazeMost);
		}
		if ( curve is not null && lens.IsValid() )
		{
			curve.Set( "g_flExposure", mood.Exposure * (1 - room * 0.3f) );
			curve.Set( "g_flWhite", mood.White );
			last = mood;
			Colour();
			if ( lens.CurveMaterial != curve ) (lens.CurveMaterial, lens.AutoExposureEnabled) = (curve, false);
		}
		else if ( picture.IsValid() ) picture.Saturation = mood.Saturation;

		// Only when it makes a difference anyone could see
		var light = cubes[current] is null || Math.Abs( litRoom - room ) > 0.24f || (room == inside && litRoom != room) || RealTime.Now > nextLight && ((mood.Above - litAbove).LengthSquared > 0.0002f || (mood.Below - litBelow).LengthSquared > 0.0002f);
		if ( light )
		{
			nextLight = RealTime.Now + LightEvery;
			(litAbove, litBelow) = (mood.Above, mood.Below);
			current = 1 - current;
			var old = cubes[current];
			litRoom = room;
			cubes[current] = Ambience( mood, 1 - room * 0.79f );
			materials[current].Set( "g_tSkyTexture", cubes[current] );
			// The other one still shows the one before this, and this was the one before that
			old?.Dispose();
		}
		var m = materials[current];
		if ( mood.Dome is not null && far is not null ) { m.Set( "g_tDome", dome ); m.Set( "g_tFar", far ); m.Set( "g_flPainted", 1f ); }
		m.Set( "g_vZenith", Plain( mood.Zenith ) );
		m.Set( "g_vHorizon", Plain( mood.Horizon ) );
		m.Set( "g_vHaze", Plain( mood.Haze ) );
		m.Set( "g_flRise", mood.Rise );
		m.Set( "g_vSunDirection", Plain( mood.SunWay ) );
		m.Set( "g_vSunColor", Plain( mood.Sun ) );
		m.Set( "g_vGlow", Plain( mood.Glow ) );
		m.Set( "g_vSunset", Plain( mood.Sunset ) );
		m.Set( "g_flSunSize", mood.SunSize );
		m.Set( "g_vCloudLit", Plain( mood.CloudLit ) );
		m.Set( "g_vCloudDark", Plain( mood.CloudDark ) );
		m.Set( "g_vClouds", new Vector4( mood.Cover, mood.Soft, mood.CloudSize, mood.Wind ) );
		m.Set( "g_vMoonDirection", Plain( mood.MoonWay ) );
		m.Set( "g_flMoon", mood.Moon );
		m.Set( "g_flStars", mood.Stars );
		if ( sky.SkyMaterial != m ) sky.SkyMaterial = m;
		if ( !sky.SkyIndirectLighting ) sky.SkyIndirectLighting = true;
	}

	/// <summary>How much of what only glows at night does.</summary>
	static float Dark( Mood mood ) => Math.Clamp( (0.12f - mood.SunWay.Z) / 0.2f, 0, 1 );

	/// <summary>
	/// GTA V's sky, and what things fade into, which depends on where they are and how far: a blue haze first, and further
	/// off the colour of the sky behind them, warm towards the sun and cold away from it. So what stands in for the city from
	/// far away ends up the same colour as what's around it.
	/// </summary>
	void Paint( Mood mood )
	{
		if ( far is null || RealTime.Now >= nextDome || painted is not null && (painted.Horizon - mood.Horizon).LengthSquared > 0.015f )
		{
			nextDome = RealTime.Now + DomeEvery;
			if ( dome is not null ) { old.Enqueue( dome ); old.Enqueue( far ); }
			// They may still be being drawn with for a moment
			while ( old.Count > 6 ) old.Dequeue().Dispose();
			dome = Cube( DomeSize, 1, ( way, _ ) => mood.Dome( way ) );
			far = Cube( FarSize, 2, ( way, close ) => close > 0 ? mood.NearFog : mood.FarFog( way ) );
			air ??= Material.Create( $"rage_air_{game.Ident}", "shaders/rage_sky.shader" ).CreateCopy();
			air.Set( "g_tSkyTexture", far );
		}
		else stale = true;
		(fog.Mode, fog.ColorSource, fog.Sky, fog.Color, fog.ColorScale) = (FogMode.Exponential, FogColorSource.CustomSky, air, Color.White, 1);
		(fog.SkyBlur, fog.SkyBlurDistanceEnabled, fog.SkyBlurDistanceRange, fog.SkyBlurFar, fog.SunLightingEnabled) = (1, true, new Vector2( 0, FarFrom ) * RageAxes.InchesPerMetre, 0, false);
		(fog.StartDistance, fog.MaximumOpacity, painted) = (0, 1, mood);
		thickAt = float.NaN;
	}
	Mood painted;

	/// <summary>There's less of it the higher up you are.</summary>
	void Thicken( float sight )
	{
		if ( painted is not { } mood || Scene.Camera is not { } camera ) return;
		var height = game.Axes.FromPosition( new( camera.WorldPosition.x, camera.WorldPosition.y, camera.WorldPosition.z ) ).Z;
		Drift( mood, camera, height );
		if ( MathF.Abs( height - thickAt ) < 2 ) return;
		thickAt = height;
		thick = mood.ThickFrom( height );
		// What's cut off for being too far must never be seen to be
		if ( sight < 8000 ) thick = Math.Max( thick, 2.4f / sight );
		fog.AttenuationDistance = RageAxes.InchesPerMetre / Math.Max( thick, 0.000001f );
	}

	VolumetricFogVolume mist;
	/// <summary>Metres around whoever's looking that s&amp;box works out light in the fog for, and how thick it is there at its thickest.</summary>
	const float MistReach = 108, MistUp = 42, MistMost = 0.0022f * RageAxes.InchesPerMetre;

	/// <summary>
	/// Fog that the sun shines into and everything throws shadows through, for the game that has that. s&amp;box only does that close
	/// by, which is where it can be told from any other fog, so this goes wherever the camera does.
	/// </summary>
	void Drift( Mood mood, CameraComponent camera, float height )
	{
		if ( mood.Mist <= 0 ) return;
		if ( !mist.IsValid() )
		{
			mist = new GameObject( GameObject, true, "Mist" ) { NetworkMode = NetworkMode.Never }.AddComponent<VolumetricFogVolume>();
			mist.Bounds = BBox.FromPositionAndSize( 0, new Vector3( MistReach * 2, MistReach * 2, MistUp * 2 ) * RageAxes.InchesPerMetre );
			// It gets thinner towards the edges, and most of all upwards
			mist.FalloffExponent = 0.4f;
		}
		mist.WorldPosition = camera.WorldPosition + Vector3.Down * (10 * RageAxes.InchesPerMetre);
		mist.Strength = Math.Clamp( mood.Mist * MathF.Exp( -MathF.Max( 0, height - mood.FogFrom ) * mood.FogFalls ) / MistMost, 0, 1 );
		mist.Color = Tint( mood.MistColour );
		sun.FogStrength = mood.Shafts;
	}

	/// <summary>A picture of something in every direction, with smaller ones behind it.</summary>
	/// <param name="look">Gets a direction and which of them it's for, from the largest.</param>
	static Texture Cube( int size, int levels, Func<RVec3, int, RVec3> look )
	{
		var total = 0;
		for ( var i = 0; i < levels; i++ ) total += 6 * (size >> i) * (size >> i) * 8;
		var data = new byte[total];
		var at = 0;
		// The smallest comes first
		for ( var level = levels - 1; level >= 0; level-- )
			for ( var face = 0; face < 6; face++ )
				for ( var y = 0; y < size >> level; y++ )
					for ( var x = 0; x < size >> level; x++ )
					{
						var way = Way( face, (x + 0.5f) / (size >> level) * 2 - 1, (y + 0.5f) / (size >> level) * 2 - 1 );
						Write( data, ref at, look( new( way.x, way.y, way.z ), level ) );
					}
		return Texture.CreateCube( size, size ).WithFormat( ImageFormat.RGBA16161616F ).WithMips( levels ).WithData( data ).Finish();
	}

	/// <summary>Which way a place on a side of a cube is.</summary>
	static Vector3 Way( int face, float u, float v ) => (face switch { 0 => new Vector3( 1, -v, -u ), 1 => new( -1, -v, u ), 2 => new( u, 1, v ), 3 => new( u, -1, -v ), 4 => new( u, -v, 1 ), _ => new( -u, -v, -1 ) }).Normal;

	static void Write( byte[] data, ref int at, RVec3 colour )
	{
		for ( var i = 0; i < 4; i++ )
		{
			var half = BitConverter.HalfToUInt16Bits( (Half)Math.Clamp( i switch { 0 => colour.X, 1 => colour.Y, 2 => colour.Z, _ => 1 }, 0, 60000 ) );
			(data[at], data[at + 1]) = ((byte)half, (byte)(half >> 8));
			at += 2;
		}
	}

	/// <summary>
	/// The light from all around as a tiny picture: the sky's from above, what the ground sends back from below, and some of
	/// both from the sides.
	/// </summary>
	static Texture Ambience( Mood mood, float strength )
	{
		var data = new byte[6 * CubeSize * CubeSize * 8];
		var at = 0;
		for ( var face = 0; face < 6; face++ )
			for ( var y = 0; y < CubeSize; y++ )
				for ( var x = 0; x < CubeSize; x++ )
				{
					float u = (x + 0.5f) / CubeSize * 2 - 1, v = (y + 0.5f) / CubeSize * 2 - 1;
					var way = Way( face, u, v );
					var up = way.z * 0.5f + 0.5f;
					var side = 1 - MathF.Abs( way.z );
					var towards = Math.Max( 0, Vector3.Dot( way, Plain( mood.SunWay ) ) );
					var colour = mood.Below + (mood.Above - mood.Below) * (up * up * (3 - 2 * up)) + mood.Horizon * (0.16f * side) + mood.Glow * (towards * towards * 0.12f);
					Write( data, ref at, colour * strength );
				}
		return Texture.CreateCube( CubeSize, CubeSize ).WithFormat( ImageFormat.RGBA16161616F ).WithData( data ).Finish();
	}

	protected override void OnDestroy()
	{
		if ( Current == this ) (Current, RageSystem.SkyStatus) = (null, "");
		// What's showing goes with the scene, and s&box lets go of these after that
		(cubes[0], cubes[1], dome, far) = (null, null, null, null);
	}
}
