using RageMounts.Core;
using RageMounts.Gameplay;
using Sandbox.Rendering;
using Sandbox.Volumes;

namespace RageMounts.Mounting;

/// <summary>
/// A game's whole map as something to pick from the list of maps. The scene itself is nearly empty: a sun, a sky, somewhere to
/// start, and a <see cref="RageWorld"/> that brings in the map around whoever's there.
/// </summary>
internal sealed class WorldSceneLoader<T> : SceneLoader<T> where T : RageGameMount
{
	/// <summary>Metres between the places people start at, so they don't stand in each other.</summary>
	const float Apart = 1.5f;

	/// <summary>Which of the game's maps, if it has several.</summary>
	public int Part { get; init; }

	public override string Title => Host.NameOf( Part );
	protected override Texture GetThumbnail() => Host.WorldPicture();

	protected override void BuildScene()
	{
		var world = new GameObject( true, Host.NameOf( Part ) ).AddComponent<RageWorld>();
		(world.Mount, world.Which) = (Host.Ident, Part);

		var sun = new GameObject( true, "Sun" ) { WorldRotation = Rotation.From( 46, 32, 0 ) };
		var light = sun.AddComponent<DirectionalLight>();
		light.LightColor = new Color( 1, 0.95f, 0.86f ) * 3;
		light.Shadows = true;
		new GameObject( true, "Sky" ).AddComponent<SkyBox2D>();

		// Blends the furthest and crudest of the map into the sky, as both games do
		var air = new GameObject( true, "Air" );
		air.AddComponent<PostProcessVolume>().SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };
		var fog = air.AddComponent<Fog>();
		(fog.Mode, fog.DistanceRange, fog.FalloffExponent, fog.MaximumOpacity) = (FogMode.Distance, new Vector2( 0.1f, 1 ) * WorldAir.Sight( Host ) * RageAxes.InchesPerMetre, 1.5f, 1);
		fog.ColorSource = FogColorSource.SceneSky;
		// The games' own colours are for a picture that's always as bright, not for one that gets used to the light. This is
		// only for until their own way of making one has loaded, and takes in as much light as that does.
		var lens = air.AddComponent<Tonemapping>();
		(lens.Mode, lens.AutoExposureEnabled, lens.MinimumExposure, lens.MaximumExposure, lens.Rate) = (Tonemapping.TonemappingMode.HableFilmic, true, 2, 2, 10);
		air.AddComponent<ColorAdjustments>();
		var bloom = air.AddComponent<Bloom>();
		(bloom.Threshold, bloom.Strength, bloom.SoftKnee, bloom.Scatter) = (0.68f, 1.05f, 0.6f, 0.72f);
		air.AddComponent<Vignette>().Intensity = 0.16f;
		var occlusion = air.AddComponent<AmbientOcclusion>();
		(occlusion.Radius, occlusion.Intensity) = (32, 0.65f);
		var weather = air.AddComponent<WorldAir>();
		(weather.Mount, weather.Which) = (Host.Ident, Part);

		for ( var i = 0; i < 4; i++ )
		{
			var beside = new RVec3( (i % 2) * Apart, Host.Axes == RageAxes.ZUp ? i / 2 * Apart : 0, Host.Axes == RageAxes.ZUp ? 0 : i / 2 * Apart );
			new GameObject( true, "Start" ) { WorldPosition = ModelFactory.ToVector( Host.Axes.Position( Host.StartOf( Part ) + beside ) ) }.AddComponent<SpawnPoint>();
		}
	}
}
