using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Cutscenes;
using RageMounts.Core.Graphics;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// The blood, gunshots, dust and smoke of one section of a cutscene. Everything is made when it's first needed and goes
/// with the section.
/// </summary>
internal sealed class SceneEffects( RageGameMount source, CutsceneDescription scene, CutsceneSection section, GameObject root )
{
	/// <summary>How far above and below a puddle's place it can find the ground, in inches.</summary>
	const float PuddleDepth = 14;
	/// <summary>Seconds a puddle that starts during a section takes to spread.</summary>
	const float Spreading = 9;

	sealed class Running
	{
		public SceneEffect Info;
		public EffectLook Look;
		public List<TimedClip> Clips;
		public (ParticleEffect Effect, EffectLayer Layer, float Owed)[][] Layers;
		public bool Started;
	}

	readonly List<Running> effects = [];
	readonly List<(ScenePool Info, Decal Decal)> pools = [];
	readonly Particles particles = new( source, root );
	static DecalDefinition puddle;

	/// <summary>Reads the pictures this will need. Safe on any thread.</summary>
	public void Read( List<RageClip> clips )
	{
		foreach ( var info in scene.Effects )
		{
			if ( info.Start >= section.Start + section.Duration || info.Stop <= section.Start || !Here( info.Start ) ) continue;
			var look = EffectLooks.For( info.Name );
			if ( look is null ) { source.SayOnce( $"no effect is known for '{info.Name}'" ); continue; }
			// One that's over at once was over before this section
			if ( look.Lasts <= section.Start - info.Start ) continue;
			Particles.Read( source, look );
			effects.Add( new Running { Info = info, Look = look, Clips = CutsceneTimeline.Resolve( clips, info.Clip, [], section ) } );
		}
		foreach ( var shot in scene.Shots )
			if ( shot.Start >= section.Start && shot.Start < section.Start + section.Duration ) Particles.Read( source, Shot( shot.Gun ) );
	}

	static EffectLook Shot( string gun ) => EffectLooks.For( $"muzzle_{gun}" );

	/// <summary>The flash and smoke of a gun, unless the scene has some of its own for it.</summary>
	/// <param name="at">The end of its barrel, facing the way it points.</param>
	public void Shoot( SceneShot shot, Transform at )
	{
		if ( scene.Effects.Any( x => EffectLooks.IsShot( x.Name ) && MathF.Abs( x.Start - shot.Start ) < 0.2f ) ) return;
		particles.Burst( Shot( shot.Gun ), at );
	}

	/// <summary>A scene in several places has each part's own things in it.</summary>
	bool Here( float time ) => scene.At( time + 0.01f ) is { } at && at.Offset.Equals( section.Offset );

	/// <param name="into">Seconds into the section.</param>
	/// <param name="placement">Where the section's origin is.</param>
	/// <param name="wounded">Told where blood came out of someone.</param>
	public void Update( float into, Transform placement, Action<Vector3> wounded )
	{
		var now = section.Start + into;
		foreach ( var effect in effects )
		{
			if ( effect.Info.Start > now || now >= Math.Min( effect.Info.Stop, effect.Info.Start + Math.Max( effect.Look.Lasts, 0.5f ) ) ) continue;
			if ( effect.Look.Lasts <= 0 && effect.Started ) continue;
			var at = Place( effect, into, placement );
			if ( !effect.Started )
			{
				effect.Started = true;
				effect.Layers = [.. effect.Look.Layers.Select( x => x.Cells.Select( cell => (particles.Make( x, cell ), x, 0f) ).ToArray() )];
				if ( effect.Look.Flash > 0 ) particles.Flash( at.Position, effect.Look.Flash );
				if ( effect.Look.Wounds ) wounded( at.Position );
			}
			foreach ( var cells in effect.Layers )
				for ( var i = 0; i < cells.Length; i++ )
				{
					var (emitter, layer, owed) = cells[i];
					if ( !emitter.IsValid() ) continue;
					owed += layer.Count / cells.Length * (effect.Look.Lasts > 0 ? Time.Delta : 1);
					// A few of many kinds shouldn't always be the same ones
					var count = effect.Look.Lasts > 0 ? (int)owed : (int)(owed + Game.Random.Float( 0, 1 ));
					cells[i].Owed = owed - count;
					for ( var k = 0; k < Math.Min( count, 60 ); k++ ) Particles.Emit( emitter, layer, at, count > 1 ? k / (count - 1f) : 0 );
				}
		}

		foreach ( var info in scene.Pools )
		{
			if ( info.Start > now || !Here( info.Start ) ) continue;
			var index = pools.FindIndex( x => x.Info == info );
			if ( index < 0 ) { index = pools.Count; pools.Add( (info, Spill( info, placement )) ); }
			// Ones that are there as a section opens have been for a while
			var grown = info.Start - section.Start < 0.5f ? 1 : MathF.Sqrt( Math.Clamp( (now - info.Start) / Spreading, 0.01f, 1 ) );
			if ( pools[index].Decal.IsValid() ) pools[index].Decal.Size = info.Across * RageAxes.InchesPerMetre * grown;
		}

		particles.Update();
	}

	/// <summary>Where an effect is and which way it goes, which is forward here.</summary>
	Transform Place( Running effect, float into, Transform placement )
	{
		var position = effect.Info.Position;
		var way = new RVec3( 0, 1, 0 );
		if ( CutsceneTimeline.At( effect.Clips, into ) is { } playing )
		{
			position = playing.Clip.Position( TrackId.BonePosition, 0, into - playing.Start ) ?? position;
			way = playing.Clip.Rotation( TrackId.BoneRotation, 0, into - playing.Start )?.Rotate( new( 0, 0, 1 ) ) ?? way;
		}
		return placement.ToWorld( new Transform( ModelFactory.ToVector( source.Axes.Position( position ) ), Rotation.LookAt( ModelFactory.ToVector( source.Axes.Direction( way ) ) ) ) );
	}

	Decal Spill( ScenePool pool, Transform placement )
	{
		if ( puddle?.ColorTexture is not { IsValid: true } )
			puddle = new DecalDefinition
			{
				ColorTexture = source.Upload( new PreparedTexture( EffectPictures.Puddle() ) ),
				// Wet, not metal, and lit as anything else
				RoughMetalOcclusionTexture = Texture.Create( 1, 1 ).WithStaticUsage().WithData( new byte[] { 40, 0, 255, 255 } ).Finish(),
				Width = 1,
				Height = 1
			};
		var made = new GameObject( root, true, "Blood" ) { WorldPosition = placement.PointToWorld( ModelFactory.ToVector( source.Axes.Position( pool.Position ) ) ), WorldRotation = Rotation.LookAt( Vector3.Down ) };
		var decal = made.AddComponent<Decal>();
		decal.Decals = [puddle];
		decal.Depth = PuddleDepth;
		decal.AttenuationAngle = 0.6f;
		return decal;
	}
}
