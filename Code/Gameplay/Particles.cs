using RageMounts.Core;
using RageMounts.Core.Cutscenes;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>Makes the particles and flashes of light an <see cref="EffectLook"/> describes. Everything goes with one object.</summary>
internal sealed class Particles( RageGameMount source, GameObject root )
{
	readonly List<(float Until, GameObject Light)> flashes = [];
	/// <summary>Ones to use again, by what they show, as a gun has the same flash every time.</summary>
	readonly Dictionary<(EffectLook Look, int Layer, int Cell), ParticleEffect> kept = [];

	/// <summary>Reads the pictures it will need. Safe on any thread.</summary>
	public static void Read( RageGameMount source, EffectLook look )
	{
		foreach ( var layer in look?.Layers ?? [] ) foreach ( var cell in layer.Cells ) source.EffectPicture( layer.Picture, layer.Across, cell );
	}

	/// <summary>One that's over at once: a shot, a blast, something hitting something.</summary>
	/// <param name="at">Where, facing the way it goes.</param>
	public void Burst( EffectLook look, Transform at, float share = 1 )
	{
		if ( look is null ) return;
		if ( look.Flash > 0 ) Flash( at.Position, look.Flash );
		for ( var l = 0; l < look.Layers.Length; l++ )
		{
			var layer = look.Layers[l];
			for ( var c = 0; c < layer.Cells.Length; c++ )
			{
				if ( !kept.TryGetValue( (look, l, c), out var emitter ) || !emitter.IsValid() ) kept[(look, l, c)] = emitter = Make( layer, layer.Cells[c] );
				if ( !emitter.IsValid() ) continue;
				var count = (int)(layer.Count * share / layer.Cells.Length + Game.Random.Float( 0, 1 ));
				for ( var k = 0; k < Math.Min( count, 60 ); k++ ) Emit( emitter, layer, at, count > 1 ? k / (count - 1f) : 0 );
			}
		}
	}

	/// <summary>Puts out the flashes that are over.</summary>
	public void Update()
	{
		for ( var i = flashes.Count - 1; i >= 0; i-- )
			if ( flashes[i].Until <= Time.Now ) { flashes[i].Light?.Destroy(); flashes.RemoveAt( i ); }
	}

	public ParticleEffect Make( EffectLayer layer, int cell )
	{
		if ( source.EffectPicture( layer.Picture, layer.Across, cell ) is not { } found || source.Upload( found ) is not { } picture ) return null;
		var made = new GameObject( root, true, layer.Picture );
		var effect = made.AddComponent<ParticleEffect>();
		var largest = Math.Max( layer.Size.Start, layer.Size.End );
		effect.MaxParticles = 400;
		effect.Lifetime = new ParticleFloat( layer.Life.Least, layer.Life.Most );
		effect.Damping = layer.Drag;
		effect.Force = layer.Falls != 0;
		effect.ForceDirection = Vector3.Down * 386 * layer.Falls;
		effect.ApplyShape = effect.ApplyColor = effect.ApplyAlpha = true;
		effect.InitialScale = new ParticleFloat( largest * RageAxes.InchesPerMetre * 0.7f, largest * RageAxes.InchesPerMetre * 1.3f );
		effect.Scale = OverLife( new( 0, layer.Size.Start / largest ), new( 1, layer.Size.End / largest ) );
		effect.Tint = new Color( layer.Colour.X, layer.Colour.Y, layer.Colour.Z );
		// Nothing pops in or out, but drops and flashes are there straight away
		effect.Alpha = layer.Streaks || layer.Glows ? OverLife( new( 0, layer.Opacity ), new( 0.7f, layer.Opacity ), new( 1, 0 ) ) : OverLife( new( 0, 0 ), new( 0.08f, layer.Opacity ), new( 1, 0 ) );
		effect.ApplyRotation = !layer.Streaks;
		effect.InitialRoll = new ParticleFloat( 0, 360 );

		var renderer = made.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = Sprite.FromTexture( picture );
		renderer.Additive = layer.Glows;
		renderer.Lighting = !layer.Glows;
		renderer.VelocityStretch = layer.Streaks;
		renderer.StretchTime = 0.03f;
		renderer.StretchLengthLimits = new Vector2( 0.5f, 14 );
		renderer.DepthFeather = layer.Streaks ? 0 : 4;
		renderer.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
		return effect;
	}

	static ParticleFloat OverLife( params Curve.Frame[] points ) => new() { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Life, CurveA = new Curve( points ) };

	public static void Emit( ParticleEffect effect, EffectLayer layer, Transform at, float turn )
	{
		var way = (at.Rotation.Forward * (1 - layer.Spread) + Vector3.Random * layer.Spread).Normal;
		var particle = effect.Emit( at.Position + Vector3.Random * 0.4f, turn );
		particle.Velocity = way * Game.Random.Float( layer.Speed.Least, layer.Speed.Most ) * RageAxes.InchesPerMetre;
	}

	public void Flash( Vector3 at, float metres )
	{
		var made = new GameObject( root, true, "Flash" ) { WorldPosition = at };
		var light = made.AddComponent<PointLight>();
		light.LightColor = new Color( 1, 0.72f, 0.42f ) * 6;
		light.Radius = metres * RageAxes.InchesPerMetre;
		light.Shadows = false;
		flashes.Add( (Time.Now + 0.07f, made) );
	}
}
