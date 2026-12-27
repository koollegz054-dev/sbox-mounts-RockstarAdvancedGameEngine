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
public sealed class WorldAir : Component
{
	/// <summary>Which game's, by the name of its mount.</summary>
	[Property] public string Mount { get; set; } = "";

	/// <summary>Seconds one of the games' hours takes while time passes, and to go from one weather to another.</summary>
	const float HourLasts = 120, WeatherTakes = 9;
	/// <summary>Seconds between changing colours, and between changing what lights everything, which costs a little more.</summary>
	const float ColourEvery = 0.1f, LightEvery = 1.5f;
	const int CubeSize = 8;

	/// <summary>The one over the map that's open, if any.</summary>
	public static WorldAir Current { get; private set; }

	RageGameMount game;
	Skies skies;
	DirectionalLight sun;
	SkyBox2D sky;
	Fog fog;
	ColorAdjustments picture;
	Tonemapping lens;
	/// <summary>How the game makes a picture of it all, or null if that couldn't be set up.</summary>
	Material curve;
	/// <summary>The sky's material, twice. s&amp;box only takes in a new picture to light things by along with another material.</summary>
	readonly Material[] materials = new Material[2];
	readonly Texture[] cubes = new Texture[2];
	int current;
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
		if ( Scene.IsEditor ) return;
		sun = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault( x => x.GameObject.Name == "Sun" );
		sky = Scene.GetAllComponents<SkyBox2D>().FirstOrDefault();
		fog = Scene.GetAllComponents<Fog>().FirstOrDefault( x => x.GameObject.Name == "Air" );
		picture = Scene.GetAllComponents<ColorAdjustments>().FirstOrDefault( x => x.GameObject.Name == "Air" );
		lens = Scene.GetAllComponents<Tonemapping>().FirstOrDefault( x => x.GameObject.Name == "Air" );
		_ = Open();
	}

	async Task Open()
	{
		try
		{
			if ( await Sandbox.Mounting.Directory.Mount( Mount ) is not RageGameMount { IsMounted: true } mount || !await mount.PrepareAsync() ) return;
			var (read, moon, stars) = await GameTask.RunInThreadAsync( () => mount.Try( "its skies", () => { var (m, s) = mount.ReadSkyPictures(); _ = (mount.Snow, mount.WeatherZones); return (mount.ReadSkies(), m, s); } ) );
			if ( !this.IsValid() ) return;
			if ( read is null || !sky.IsValid() || !sun.IsValid() || !fog.IsValid() ) { mount.Say( "its skies couldn't be read, so this one is s&box's" ); return; }
			(Texture moonPicture, Texture starPicture) = (moon is null ? null : mount.Upload( new PreparedTexture( moon ) ), stars is null ? null : mount.Upload( new PreparedTexture( stars ) ));
			for ( var i = 0; i < materials.Length; i++ )
			{
				materials[i] = Material.Create( $"rage_sky_{mount.Ident}_{i}", "shaders/rage_sky.shader" );
				if ( moonPicture is not null ) materials[i].Set( "g_tMoon", moonPicture );
				if ( starPicture is not null ) materials[i].Set( "g_tStars", starPicture );
			}
			(game, skies) = (mount, read);
			curve = Material.Create( $"rage_lens_{mount.Ident}", "shaders/rage_lens.shader" );
			if ( !curve.IsValid() || curve.IsError ) curve = null;
			game.Say( $"its skies have {skies.Weathers.Count} weathers: {string.Join( ", ", skies.Weathers )}" );
		}
		catch ( Exception e ) when ( e is not TaskCanceledException ) { Log.Warning( e, $"The sky couldn't be set up: {e.Message}" ); }
	}

	protected override void OnUpdate()
	{
		if ( skies is null || !sky.IsValid() || !sun.IsValid() || !fog.IsValid() ) return;
		var wanted = skies.Weathers.FirstOrDefault( x => x.Equals( RageSystem.Weather, StringComparison.OrdinalIgnoreCase ) ) ?? skies.Usual.Weather;
		if ( weather != wanted ) { (before, weather, turning, stale) = (weather, wanted, weather is null ? 1 : 0, true); }
		if ( turning < 1 ) { turning = Math.Min( 1, turning + Time.Delta / WeatherTakes ); stale = true; }

		if ( RageSystem.Hour is var asks && asks != asked ) (asked, Hour, stale) = (asks, asks < 0 ? skies.Usual.Hour : asks % 24, true);
		if ( RageSystem.TimePasses ) (Hour, stale) = ((Hour + Time.Delta / HourLasts) % 24, true);
		var sight = Sight( game );
		if ( sight != shownSight ) (shownSight, stale) = (sight, true);
		Visit();
		// There's no telling whether a cutscene is indoors
		if ( game.Snow is not null ) (falling ??= new( GameObject )).Update( RageCutscenePlayer.Setting is not null ? 0 : local == "snowy" ? share : weather.Equals( "snowy", StringComparison.OrdinalIgnoreCase ) ? turning : 0 );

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
	float asked = float.NaN, shownSight;
	Vector3 shining;

	/// <summary>Some places have a weather of their own, for whoever hasn't picked one: it always snows in Cochinay.</summary>
	void Visit()
	{
		var (found, much) = ((string)null, 0f);
		if ( string.IsNullOrEmpty( RageSystem.Weather ) && Scene.Camera is { } camera )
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

	static Color Tint( RVec3 c ) => new( c.X, c.Y, c.Z );
	static Vector3 Plain( RVec3 c ) => new( c.X, c.Y, c.Z );

	void Show( Mood mood, float sight )
	{
		sun.LightColor = Tint( mood.Light );
		// All of the shadows have to be drawn again whenever it moves
		var way = Plain( mood.LightWay );
		if ( Vector3.Dot( way, shining ) < 0.99997f ) { shining = way; sun.WorldRotation = Rotation.LookAt( -way ); }
		(fog.Mode, fog.ColorSource, fog.Color, fog.ColorScale) = (FogMode.Distance, FogColorSource.Constant, Tint( mood.Haze ), 1);
		var start = Math.Min( mood.HazeStart, sight * 0.25f );
		(fog.DistanceRange, fog.FalloffExponent, fog.MaximumOpacity) = (new Vector2( start, sight ) * RageAxes.InchesPerMetre, mood.HazeBend, mood.HazeMost);
		if ( curve is not null && lens.IsValid() )
		{
			curve.Set( "g_flExposure", mood.Exposure );
			curve.Set( "g_flWhite", mood.White );
			curve.Set( "g_vTint", Plain( mood.Tint ) );
			curve.Set( "g_flSaturation", mood.Saturation );
			curve.Set( "g_flContrast", mood.Contrast );
			curve.Set( "g_flGamma", mood.Gamma );
			if ( lens.CurveMaterial != curve ) (lens.CurveMaterial, lens.AutoExposureEnabled) = (curve, false);
		}
		else if ( picture.IsValid() ) picture.Saturation = mood.Saturation;

		// Only when it makes a difference anyone could see
		var light = cubes[current] is null || RealTime.Now > nextLight && ((mood.Above - litAbove).LengthSquared > 0.0002f || (mood.Below - litBelow).LengthSquared > 0.0002f);
		if ( light )
		{
			nextLight = RealTime.Now + LightEvery;
			(litAbove, litBelow) = (mood.Above, mood.Below);
			current = 1 - current;
			var old = cubes[current];
			cubes[current] = Ambience( mood );
			materials[current].Set( "g_tSkyTexture", cubes[current] );
			// The other one still shows the one before this, and this was the one before that
			old?.Dispose();
		}
		var m = materials[current];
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

	/// <summary>
	/// The light from all around as a tiny picture: the sky's from above, what the ground sends back from below, and some of
	/// both from the sides.
	/// </summary>
	static Texture Ambience( Mood mood )
	{
		var data = new byte[6 * CubeSize * CubeSize * 8];
		var at = 0;
		for ( var face = 0; face < 6; face++ )
			for ( var y = 0; y < CubeSize; y++ )
				for ( var x = 0; x < CubeSize; x++ )
				{
					float u = (x + 0.5f) / CubeSize * 2 - 1, v = (y + 0.5f) / CubeSize * 2 - 1;
					var way = (face switch { 0 => new Vector3( 1, -v, -u ), 1 => new( -1, -v, u ), 2 => new( u, 1, v ), 3 => new( u, -1, -v ), 4 => new( u, -v, 1 ), _ => new( -u, -v, -1 ) }).Normal;
					var up = way.z * 0.5f + 0.5f;
					var side = 1 - MathF.Abs( way.z );
					var towards = Math.Max( 0, Vector3.Dot( way, Plain( mood.SunWay ) ) );
					var colour = mood.Below + (mood.Above - mood.Below) * (up * up * (3 - 2 * up)) + mood.Horizon * (0.16f * side) + mood.Glow * (towards * towards * 0.12f);
					foreach ( var part in new[] { colour.X, colour.Y, colour.Z, 1 } )
					{
						var half = BitConverter.HalfToUInt16Bits( (Half)Math.Clamp( part, 0, 60000 ) );
						(data[at], data[at + 1]) = ((byte)half, (byte)(half >> 8));
						at += 2;
					}
				}
		return Texture.CreateCube( CubeSize, CubeSize ).WithFormat( ImageFormat.RGBA16161616F ).WithData( data ).Finish();
	}

	protected override void OnDestroy()
	{
		if ( Current == this ) (Current, RageSystem.SkyStatus) = (null, "");
		// What's showing goes with the scene, and s&box lets go of these after that
		(cubes[0], cubes[1]) = (null, null);
	}
}
