using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Graphics;
using RageMounts.Core.Weapons;
using RageMounts.Mounting;
using Stroke = RageMounts.Core.Animation.Stroke;

namespace RageMounts.Gameplay;

/// <summary>A weapon's model, and how somebody uses it.</summary>
internal sealed class Kit
{
	public WeaponSpec Spec;
	public RageGameMount Source;
	public Model Model, Missile;
	public RageRig Rig;
	public ArmSet Arms;
	public MoveSet Moves;
	public WeaponVoice Voice;
	/// <summary>Where the hand that fires it goes on the model, the end of its barrel, and where it hangs by.</summary>
	public Transform Grip = Transform.Zero, Muzzle = Transform.Zero;
	public Transform? Holster;
	/// <summary>Which way the barrel points on the model.</summary>
	public Vector3 Along;

	/// <summary>Everything somebody needs to use a weapon, or null if there's no such thing. Weapons read once are quick after that.</summary>
	/// <param name="body">The game whoever it's for is from.</param>
	/// <param name="figure">What they're called, for how they walk with it.</param>
	/// <param name="spec">Null is for their bare hands.</param>
	public static async Task<Kit> Read( RageGameMount body, RageRig rig, string figure, RageGameMount source, WeaponSpec spec )
	{
		if ( spec is null )
		{
			var bare = await GameTask.RunInThreadAsync( () => new Kit { Source = body, Arms = body.ArmsOf( rig, null ), Voice = VoiceOf( body, null ) } );
			await body.Sounds.Fetch( bare.Voice.All );
			return bare;
		}
		if ( RageGameMount.ModelPath( source, spec.Model ) is not { } file ) return null;
		var model = await Model.LoadAsync( file );
		if ( model is not { IsError: false } ) return null;
		var kit = new Kit { Spec = spec, Source = source, Model = model, Rig = RageRig.For( model ) };
		var cues = await GameTask.RunInThreadAsync( () =>
		{
			kit.Arms = body.ArmsOf( rig, spec );
			kit.Moves = body.MovesOf( figure, rig, spec );
			kit.Voice = VoiceOf( source, spec );
			RageEffects.Read( source, spec );
			return kit.Cues( body ).ToArray();
		} );
		await source.Sounds.Fetch( kit.Voice.All );
		await body.Sounds.Fetch( cues );
		if ( spec.Missile is { } missile && RageGameMount.ModelPath( source, missile ) is { } path ) kit.Missile = await Model.LoadAsync( path );
		kit.Fit( body );
		return kit;
	}

	static WeaponVoice VoiceOf( RageGameMount source, WeaponSpec spec )
	{
		var (script, things) = source.Sounds.Lists;
		return spec is not null ? WeaponVoice.Of( spec, things, script ) : source.Game switch { RageGame.Rdr1 => WeaponVoice.Fists( things ), RageGame.GtaV => WeaponVoice.Five( null, things, script ), RageGame.Rdr2 => WeaponVoice.Red( null, things, script ), _ => WeaponVoice.Of( null, things, script ) };
	}

	/// <summary>What a sound in an animation is called in the game's list. GTA IV's animations only have those roughly, so they're looked up.</summary>
	public uint Heard( RageGameMount body, Cue cue ) => cue.Sound == 0 ? 0 : body.Game switch { RageGame.GtaIv => body.Sounds.Lists.Script.Near( cue.Sound ), RageGame.GtaV or RageGame.Rdr2 => Voice?.Handled( cue.Sound ) ?? cue.Sound, _ => WeaponVoice.Heard( cue ) };

	/// <summary>Every sound in what they do with it.</summary>
	IEnumerable<uint> Cues( RageGameMount body )
	{
		foreach ( var stroke in new[] { Arms, Arms?.Low }.OfType<ArmSet>().SelectMany( x => new[] { x.Raise, x.Fire, x.Lower, x.HipFire, x.Dry, x.Before, x.Load, x.After, x.Draw, x.Holster, x.Throw, x.Toss, x.Light }.Concat( x.Strikes ) ).OfType<Stroke>() )
			foreach ( var cue in stroke.Cues ) if ( Heard( body, cue ) is var sound and not 0 ) yield return sound;
	}

	/// <summary>Works out how it's held. Someone from one game can hold a gun of the other's, whose grip is marked another way round.</summary>
	void Fit( RageGameMount body )
	{
		// RDR1's guns are made pointing ahead, and those of both GTAs to the right
		var gta = Source.Game != RageGame.Rdr1;
		var marks = Rig?.Marks ?? new Dictionary<string, Transform>();
		Along = gta ? Vector3.Right : Vector3.Forward;
		var bounds = Model.Bounds;
		Muzzle = marks.TryGetValue( "muzzle", out var end ) ? end : new Transform( gta ? new Vector3( 0, bounds.Mins.y, bounds.Center.z ) : new Vector3( bounds.Maxs.x, 0, bounds.Center.z ) );
		Grip = marks.TryGetValue( "grip", out var grip ) ? grip : Transform.Zero;
		if ( marks.TryGetValue( "holster", out var hangs ) ) Holster = hangs;
		if ( Source.Game == body.Game ) return;
		// How a hand is turned around a grip in the game they're from, with the barrel ahead of them. That's the same for
		// all of a game's pistols, and for all of its long guns.
		var usual = (body.Game, Spec.Long || Spec.Kind == WeaponKind.Launcher) switch
		{
			(RageGame.GtaIv, false) => new Rotation( -0.0925f, 0.0679f, 0.701f, 0.7038f ),
			(RageGame.GtaIv, true) => new Rotation( -0.0817f, 0.0246f, 0.7019f, 0.7071f ),
			(RageGame.GtaV, false) => new Rotation( 0.461f, -0.4653f, 0.56f, 0.5063f ),
			(RageGame.GtaV, true) => new Rotation( 0.4653f, -0.4653f, 0.594f, 0.4624f ),
			(RageGame.Rdr2, false) => new Rotation( 0.4236f, -0.4264f, 0.594f, 0.5346f ),
			(RageGame.Rdr2, true) => new Rotation( 0.5636f, -0.4038f, 0.5777f, 0.4306f ),
			(_, false) => new Rotation( 0, -0.6428f, 0, 0.766f ),
			_ => new Rotation( 0.0984f, -0.5314f, -0.0761f, 0.8379f )
		};
		Grip = new Transform( Grip.Position, Rotation.FromYaw( gta ? -90 : 0 ) * usual );
		Holster = null;
	}

	/// <summary>Where the weapon is when a hand has it.</summary>
	public Transform In( Transform hand ) => hand.ToWorld( Inverse( Grip ) );
	/// <summary>The end of its barrel and which way that points, with the weapon there.</summary>
	public Transform End( Transform gun ) => new( gun.PointToWorld( Muzzle.Position ), Rotation.LookAt( gun.Rotation * Along ) );
	public static Transform Inverse( Transform t ) => new( t.Rotation.Inverse * -t.Position, t.Rotation.Inverse );
}

/// <summary>One gun, drawn wherever it's put.</summary>
internal sealed class Figure( GameObject of, string name )
{
	SkinnedModelRenderer renderer;
	RageRig rig;

	public void Show( Kit kit, Transform at, (RageClip Clip, float Time)? moving = null )
	{
		if ( kit?.Model is null ) { Hide(); return; }
		if ( !renderer.IsValid() )
		{
			var made = new GameObject( of, true, name );
			made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			renderer = made.AddComponent<SkinnedModelRenderer>( false );
			renderer.UseAnimGraph = false;
		}
		if ( renderer.Model != kit.Model ) (renderer.Model, rig) = (kit.Model, kit.Rig);
		renderer.WorldTransform = at;
		renderer.Enabled = true;
		if ( rig is null ) return;
		rig.Carried = true;
		// Hammers, cylinders and levers. A gun at rest stands as it was made.
		rig.Evaluate( moving?.Clip, moving?.Time ?? 0 );
		rig.Apply( renderer, at );
	}

	public void Hide() { if ( renderer.IsValid() ) renderer.Enabled = false; }
	public bool Seen { set { if ( renderer.IsValid() ) renderer.RenderOptions.Game = value; } }
}
