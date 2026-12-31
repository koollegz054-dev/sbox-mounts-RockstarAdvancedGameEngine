using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// The lights that are part of a map's models: bulbs, tubes, street lamps, signs and machines. There are far more of them
/// around than anyone could see the difference of, so only those that matter most from here are lit.
/// </summary>
internal sealed class WorldLamps( RageWorld world )
{
	sealed class Lamp
	{
		public RageLight Light;
		public Vector3 At, Way;
		/// <summary>From 0 to 1, how much of it has come on.</summary>
		public float Level, Shown = -1;
		public bool Chosen;
		public float Weight;
		/// <summary>When it comes on and goes off is a little different for each, and so is how it flickers.</summary>
		public float Odd;
		public SceneLight Lit;
		public SpriteRenderer Glow;
	}

	/// <summary>Seconds between choosing them, and to come on or go off.</summary>
	const float ChooseEvery = 0.2f, Takes = 0.35f;
	/// <summary>What the game's strengths come to in s&amp;box's, as in its cutscenes.</summary>
	const float Strength = 0.35f;
	/// <summary>The hours that lamps come on and go off at, and how far apart they do.</summary>
	const float Dusk = 19.6f, Dawn = 6.4f, Apart = 0.5f;
	/// <summary>How much more a lamp counts that's on already, so that two alike don't take turns.</summary>
	const float Stays = 1.35f;

	readonly Dictionary<int, Lamp[]> lamps = [];
	readonly HashSet<int> hidden = [];
	readonly List<Lamp> best = [], lit = [];
	Texture halo;
	float next;
	/// <summary>
	/// Lights that are out, for the next lamp that needs one. Taking one out of the scene has s&amp;box go through all of the map again,
	/// and somebody who's driving passes a few lamps every second.
	/// </summary>
	readonly Stack<SceneSpotLight> spots = new();
	readonly Stack<ScenePointLight> points = new();
	readonly Stack<SpriteRenderer> glows = new();
	/// <summary>Where those are, which is far under everything.</summary>
	static readonly Vector3 Away = new( 0, 0, -200_000 );

	/// <summary>How many are lit now.</summary>
	public int Count => lit.Count;

	/// <summary>Takes in the lights of something that's been put in the scene.</summary>
	public void Add( int node, Transform at, List<RageLight> lights )
	{
		if ( lights.Count == 0 || lamps.ContainsKey( node ) ) return;
		var axes = world.Host.Axes;
		lamps[node] = [.. lights.Select( ( x, i ) => new Lamp
		{
			Light = x, At = at.PointToWorld( ModelFactory.ToVector( axes.Position( x.Position ) ) ), Way = at.Rotation * ModelFactory.ToVector( axes.Direction( x.Direction ) ),
			Odd = (node * 0.618034f + i * 0.31f) % 1
		} )];
	}

	public void Remove( int node )
	{
		if ( !lamps.Remove( node, out var gone ) ) return;
		foreach ( var one in gone ) { Out( one ); lit.Remove( one ); }
	}

	/// <summary>Something that a cutscene has out of the way doesn't shine either.</summary>
	public void Hide( int node, bool away ) { if ( away ) hidden.Add( node ); else hidden.Remove( node ); }

	public void Update( Vector3 eye, Vector3 forward )
	{
		var hour = WorldAir.Current is { Hour: >= 0 } air ? air.Hour : 12;
		if ( RealTime.Now > next ) { next = RealTime.Now + ChooseEvery; Choose( eye, forward, hour ); }
		for ( var i = lit.Count - 1; i >= 0; i-- )
		{
			var lamp = lit[i];
			lamp.Level = lamp.Chosen ? Math.Min( 1, lamp.Level + RealTime.Delta / Takes ) : Math.Max( 0, lamp.Level - RealTime.Delta / Takes );
			if ( lamp.Level <= 0 ) { Out( lamp ); lit.RemoveAt( i ); continue; }
			Shine( lamp );
		}
	}

	static bool IsOn( Lamp lamp, float hour )
	{
		var shift = (lamp.Odd - 0.5f) * Apart;
		return hour > Dawn + shift && hour < Dusk + shift ? lamp.Light.ByDay : lamp.Light.ByNight;
	}

	void Choose( Vector3 eye, Vector3 forward, float hour )
	{
		var most = Math.Clamp( RageSystem.Lamps, 0, 256 );
		var indoors = WorldAir.Current is { Indoors: true };
		best.Clear();
		foreach ( var lamp in lit ) lamp.Chosen = false;
		foreach ( var (node, all) in lamps )
		{
			if ( most == 0 || hidden.Contains( node ) ) continue;
			foreach ( var lamp in all )
			{
				var light = lamp.Light;
				var towards = lamp.At - eye;
				var away = towards.Length / RageAxes.InchesPerMetre;
				var localLight = indoors && away < 9 && light.Reach < 12;
				if ( away > (light.Sight > 0 ? light.Sight : 100) + light.Reach || !localLight && !IsOn( lamp, hour ) ) continue;
				// How much of what's in view it lights, and how brightly
				var near = light.Reach / Math.Max( light.Reach * 0.5f, away );
				lamp.Weight = light.Strength * near * near * (lamp.Level > 0 ? Stays : 1);
				if ( Vector3.Dot( towards, forward ) < -light.Reach * RageAxes.InchesPerMetre ) lamp.Weight *= 0.12f;
				best.Add( lamp );
			}
		}
		if ( best.Count > most || indoors ) best.Sort( ( a, b ) => b.Weight.CompareTo( a.Weight ) );
		for ( var i = 0; i < Math.Min( most, best.Count ); i++ )
		{
			best[i].Chosen = true;
			if ( best[i].Lit is null ) { Light( best[i] ); lit.Add( best[i] ); }
			var shadow = indoors && i < 4 && best[i].Light.Reach < 12;
			if ( best[i].Lit.ShadowsEnabled != shadow ) best[i].Lit.ShadowsEnabled = shadow;
		}
		best.Clear();
	}

	void Light( Lamp lamp )
	{
		var light = lamp.Light;
		var scene = world.Scene;
		var reach = light.Reach * RageAxes.InchesPerMetre;
		if ( light.Outer > 0 && Left( spots ) is { } spot )
		{
			(spot.Position, spot.Radius, spot.LightColor) = (lamp.At, reach, Color.Black);
			(spot.ConeInner, spot.ConeOuter, spot.Rotation) = (Math.Min( light.Inner, light.Outer - 0.5f ), light.Outer, Rotation.LookAt( lamp.Way ));
			lamp.Lit = spot;
		}
		else if ( light.Outer <= 0 && Left( points ) is { } point )
		{
			(point.Position, point.Radius, point.LightColor) = (lamp.At, reach, Color.Black);
			lamp.Lit = point;
		}
		else lamp.Lit = light.Outer > 0
			? new SceneSpotLight( scene.SceneWorld, lamp.At, Color.Black ) { ConeInner = Math.Min( light.Inner, light.Outer - 0.5f ), ConeOuter = light.Outer, Radius = reach, Rotation = Rotation.LookAt( lamp.Way ) }
			: new ScenePointLight( scene.SceneWorld, lamp.At, reach, Color.Black );
		lamp.Lit.ShadowsEnabled = false;
		lamp.Shown = -1;
		if ( light.Glow <= 0 || light.GlowStrength <= 0 ) return;
		if ( Left( glows ) is { } used )
		{
			(used.WorldPosition, used.Size) = (lamp.At, light.Glow * 2 * RageAxes.InchesPerMetre);
			lamp.Glow = used;
			return;
		}
		var made = new GameObject( world.GameObject, true, "Glow" ) { WorldPosition = lamp.At };
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		lamp.Glow = made.AddComponent<SpriteRenderer>();
		(lamp.Glow.Sprite, lamp.Glow.Size, lamp.Glow.Additive, lamp.Glow.Lighting) = (Sprite.FromTexture( halo ??= Halo() ), light.Glow * 2 * RageAxes.InchesPerMetre, true, false);
		(lamp.Glow.Shadows, lamp.Glow.DepthFeather) = (false, 12);
	}

	void Shine( Lamp lamp )
	{
		var level = lamp.Level * Beat( lamp ) * Math.Clamp( RageSystem.LampStrength, 0, 8 );
		if ( MathF.Abs( level - lamp.Shown ) < 0.004f ) return;
		lamp.Shown = level;
		var tint = new Color( lamp.Light.Colour.X, lamp.Light.Colour.Y, lamp.Light.Colour.Z );
		if ( lamp.Lit is { } one && one.IsValid() ) one.LightColor = tint * (lamp.Light.Strength * Strength * level);
		if ( lamp.Glow.IsValid() ) lamp.Glow.Color = (tint * Math.Min( 1.6f, lamp.Light.GlowStrength * level * 0.6f )).WithAlpha( Math.Min( 1, level ) );
	}

	/// <summary>How bright it is at this moment, compared to a steady one.</summary>
	static float Beat( Lamp lamp )
	{
		var now = Time.Now + lamp.Odd * 10;
		return lamp.Light.Beat switch
		{
			// A tube that's about to give up
			LightBeat.Flickers => MathF.Sin( now * 31 ) * MathF.Sin( now * 7.3f ) + MathF.Sin( now * 1.7f ) > -0.35f ? 1 : 0.12f,
			LightBeat.Quick => now * 4 % 1 < 0.5f ? 1 : 0,
			LightBeat.Medium => now * 2 % 1 < 0.5f ? 1 : 0,
			LightBeat.Slow or LightBeat.Warns => now % 1 < 0.5f ? 1 : 0,
			LightBeat.Traffic => Signal( lamp ),
			_ => 1
		};
	}

	/// <summary>Which of a traffic light's three is on. The ones across the street have the other half of the time.</summary>
	static float Signal( Lamp lamp )
	{
		var facing = MathF.Abs( lamp.Way.x ) > MathF.Abs( lamp.Way.y ) ? 0 : 14;
		var at = (Time.Now + facing) % 28;
		var (red, green) = (lamp.Light.Colour.X, lamp.Light.Colour.Y);
		var on = green > red * 1.3f ? at < 11 : red > green * 2.2f ? at >= 14 : at is >= 11 and < 14;
		return on ? 1 : 0;
	}

	/// <summary>One that's out and still there.</summary>
	static T Left<T>( Stack<T> from ) where T : class, IValid
	{
		while ( from.TryPop( out var one ) ) if ( one.IsValid() ) return one;
		return null;
	}

	void Out( Lamp lamp )
	{
		if ( lamp.Lit is { } one && one.IsValid() )
		{
			(one.LightColor, one.Position, one.Radius) = (Color.Black, Away, 1);
			if ( one is SceneSpotLight spot ) spots.Push( spot );
			else if ( one is ScenePointLight point ) points.Push( point );
			else one.Delete();
		}
		if ( lamp.Glow.IsValid() )
		{
			(lamp.Glow.Color, lamp.Glow.WorldPosition) = (Color.White.WithAlpha( 0 ), Away);
			glows.Push( lamp.Glow );
		}
		(lamp.Lit, lamp.Glow, lamp.Level, lamp.Chosen) = (null, null, 0, false);
	}

	/// <summary>A soft round spot, brightest in the middle.</summary>
	static Texture Halo()
	{
		const int size = 64;
		var pixels = new byte[size * size * 4];
		for ( var y = 0; y < size; y++ )
			for ( var x = 0; x < size; x++ )
			{
				float u = (x + 0.5f) / size * 2 - 1, v = (y + 0.5f) / size * 2 - 1;
				var far = Math.Min( 1, MathF.Sqrt( u * u + v * v ) );
				var bright = (byte)(255 * Math.Clamp( MathF.Pow( 1 - far, 2.6f ) + 0.5f * MathF.Pow( Math.Max( 0, 1 - far * 4 ), 2 ), 0, 1 ));
				var at = (y * size + x) * 4;
				(pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (bright, bright, bright, bright);
			}
		return Texture.Create( size, size ).WithName( "rage_halo" ).WithData( pixels ).Finish();
	}

	public void Close()
	{
		foreach ( var one in lit ) Out( one );
		while ( Left( spots ) is { } spot ) spot.Delete();
		while ( Left( points ) is { } point ) point.Delete();
		while ( Left( glows ) is { } glow ) glow.GameObject.Destroy();
		lit.Clear();
		lamps.Clear();
		halo?.Dispose();
		halo = null;
	}
}
