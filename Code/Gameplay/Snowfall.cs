namespace RageMounts.Gameplay;

/// <summary>
/// Falling snow, only ever around whoever is looking. It's there wherever it always snows on RDR1's map, or wherever else
/// someone has asked for that weather.
/// </summary>
internal sealed class Snowfall( GameObject root )
{
	/// <summary>Inches around the camera there is any, flakes a second when it's snowing its hardest, and seconds one takes to fall.</summary>
	const float Around = 330, Rate = 230, Lasts = 3.2f;
	/// <summary>Inches a second it comes down, and is blown along.</summary>
	const float Falls = 85, Blows = 38;

	ParticleEffect flakes;
	float owed, lookUp, open = 1;
	bool roof;

	/// <param name="much">How hard it's snowing, from 0 to 1.</param>
	public void Update( float much )
	{
		if ( root.Scene.Camera is not { } camera || !camera.IsValid() || much < 0.05f && owed == 0 ) return;
		if ( much < 0.05f ) { owed = 0; return; }
		if ( !flakes.IsValid() ) flakes = Make();
		var eye = camera.WorldPosition;
		if ( (lookUp -= Time.Delta) <= 0 )
		{
			lookUp = 0.4f;
			roof = root.Scene.Trace.Ray( eye, eye + Vector3.Up * 500 ).Radius( 4 ).WithoutTags( "player", "trigger", "ragefolk" ).Run().Hit;
		}
		open = open.LerpTo( roof ? 0 : 1, Math.Min( 1, Time.Delta * 3 ) );
		owed = Math.Min( 40, owed + Time.Delta * Rate * much * open + 0.0001f );
		for ( ; owed >= 1; owed-- )
		{
			// Where they'll be halfway down is what's in front of the camera
			var wind = new Vector3( MathF.Sin( Time.Now * 0.13f ), MathF.Cos( Time.Now * 0.09f ), 0 ) * Blows;
			var way = wind + Vector3.Down * Falls;
			var middle = eye + camera.WorldRotation.Forward * Around * 0.45f + new Vector3( Game.Random.Float( -Around, Around ), Game.Random.Float( -Around, Around ), Game.Random.Float( -Around, Around ) * 0.4f );
			var flake = flakes.Emit( middle - way * (Lasts * 0.5f), 0 );
			flake.Velocity = way + new Vector3( Game.Random.Float( -14, 14 ), Game.Random.Float( -14, 14 ), Game.Random.Float( -18, 18 ) );
		}
	}

	ParticleEffect Make()
	{
		var made = new GameObject( root, true, "Snow" );
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var effect = made.AddComponent<ParticleEffect>();
		effect.MaxParticles = 900;
		effect.Lifetime = Lasts;
		effect.ApplyShape = effect.ApplyColor = effect.ApplyAlpha = true;
		effect.InitialScale = new ParticleFloat( 0.7f, 1.7f );
		effect.Tint = new Color( 0.92f, 0.95f, 1 );
		effect.Alpha = new ParticleFloat { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Life, CurveA = new Curve( new Curve.Frame( 0, 0 ), new( 0.12f, 0.9f ), new( 0.85f, 0.9f ), new( 1, 0 ) ) };
		var renderer = made.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = Sprite.FromTexture( Flake() );
		renderer.Lighting = true;
		renderer.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
		return effect;
	}

	/// <summary>A soft white dot.</summary>
	static Texture Flake()
	{
		const int size = 16;
		var data = new byte[size * size * 4];
		for ( var i = 0; i < size * size; i++ )
		{
			float x = (i % size + 0.5f) / size * 2 - 1, y = (i / size + 0.5f) / size * 2 - 1;
			(data[i * 4], data[i * 4 + 1], data[i * 4 + 2]) = (255, 255, 255);
			data[i * 4 + 3] = (byte)(255 * Math.Clamp( (1 - MathF.Sqrt( x * x + y * y )) * 1.8f, 0, 1 ));
		}
		return Texture.Create( size, size ).WithStaticUsage().WithData( data ).Finish();
	}
}
