using RageMounts.Core.Graphics;
using RageMounts.Core.Animation;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>What somebody's arms are doing, for <see cref="RageActor"/> to show over what their legs do.</summary>
internal interface IArms
{
	/// <summary>Poses all of them, given what their legs would have them do.</summary>
	void Pose( RageRig rig, List<Layer> legs );
	/// <summary>Turns them to point at what they're aiming at, once they're standing on the ground.</summary>
	/// <param name="root">Where they're going to be shown.</param>
	void Point( RageRig rig, Transform root );
	/// <summary>Puts what they're carrying where their hands and holsters are.</summary>
	void Carry( RageRig rig, Transform root );
	/// <summary>Has nothing in their hands, while they're sitting somewhere.</summary>
	void Stow();
	/// <summary>Whether they have hold of something with both of them.</summary>
	bool Both { get; }
}

/// <summary>
/// Poses a mounted character from its game's own movement animations, for <see cref="RagePerson"/> and
/// <see cref="RagePawn"/>, who decide where they go.
/// </summary>
[Title( "RAGE Actor" ), Category( "RAGE" ), Icon( "accessibility_new" )]
public sealed class RageActor : Component
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	/// <summary>The mount whose animations to use, "gtaiv" or "rdr1".</summary>
	[Property] public string Mount { get; set; }

	internal Locomotion Motion { get; private set; }
	internal RageRig Rig { get; private set; }

	readonly List<Layer> layers = [];
	/// <summary>How far each foot is raised to reach the ground under it, and how far they're lowered so the other can.</summary>
	readonly float[] raised = new float[2];
	readonly Vector3[] slopes = [Vector3.Up, Vector3.Up];
	readonly bool[] down = [true, true];
	float sunk;

	RageGameMount Source => Sandbox.Mounting.Directory.Get( Mount ) as RageGameMount;

	/// <summary>Whether they know how to move yet.</summary>
	internal bool Ready => Motion is not null;

	/// <summary>What their arms are doing, if that's more than going along with the rest of them.</summary>
	internal IArms Arms { get; set; }

	/// <summary>What all of them does instead of standing or walking, and how much of that shows. Taking cover is that.</summary>
	internal (IReadOnlyList<Layer> What, float Share) Instead { get; set; }

	/// <summary>Both feet are on the ground, whatever they were doing before.</summary>
	internal void Down() => (down[0], down[1]) = (true, true);

	/// <summary>A foot came down here, and how hard.</summary>
	internal Action<int, Vector3, float> Stepped { get; set; }

	/// <summary>Reads how they move, on another thread.</summary>
	internal async Task Learn()
	{
		var rig = Renderer.IsValid() ? RageRig.For( Renderer.Model )?.Instance() : null;
		if ( rig is null || Source is not { IsMounted: true } source ) return;
		var name = System.IO.Path.GetFileNameWithoutExtension( Renderer.Model.Name );
		var moves = await GameTask.RunInThreadAsync( () => source.MovesOf( name, rig ) );
		if ( this.IsValid() && moves.Idle is not null ) Begin( rig, moves );
	}

	internal void Begin( RageRig rig, MoveSet moves )
	{
		// The others have all of that in their animations
		Slack = Source?.Game == RageGame.Rdr2 ? new() : null;
		Motion = new Locomotion( moves, seed: Random.Shared.Next() );
		Motion.Reset( 0 );
		Rig = rig;
	}

	/// <summary>Shows them as they are now, standing at a place.</summary>
	/// <param name="planted">Whether to put their feet on whatever is under them.</param>
	internal void Pose( Transform place, bool planted )
	{
		Motion.Collect( layers );
		if ( Instead is { What.Count: > 0, Share: > 0.001f and var share } other )
		{
			for ( var i = 0; i < layers.Count; i++ ) layers[i] = layers[i] with { Weight = layers[i].Weight * (1 - share) };
			layers.RemoveAll( x => x.Weight < 0.001f );
			foreach ( var layer in other.What ) layers.Add( layer with { Weight = layer.Weight * share } );
		}
		if ( Arms is null ) Rig.Evaluate( layers ); else Arms.Pose( Rig, layers );
		if ( Rig.Feet == 2 ) Plant( place, planted, Rig.Lift );
		var at = place with { Position = place.Position + Vector3.Up * (Rig.Lift + sunk) };
		Arms?.Point( Rig, at );
		Give( at );
		Show( at );
		Arms?.Carry( Rig, at );
	}

	/// <summary>How they breathe and take the kick of a gun, for a game that has only their hand do that.</summary>
	internal Slack Slack { get; private set; }
	/// <summary>What they look at, or null for nothing in particular.</summary>
	internal Vector3? Regards { get; set; }
	float given;

	/// <param name="root">Where they're going to be shown.</param>
	void Give( Transform root )
	{
		if ( Slack is null ) return;
		var busy = Motion.Pace / 3;
		// Those far away aren't shown every time
		var passed = Math.Clamp( Time.Now - given, 0, 0.1f );
		Slack.Step( passed, busy );
		given = Time.Now;
		Slack.Look( Rig, Regards is { } at ? root.PointToLocal( at ) : null, 1 - 0.5f * Math.Clamp( busy, 0, 1 ), passed );
		Slack.Show( Rig, busy, Arms?.Both == true );
	}

	/// <summary>Shows them doing something else altogether, such as sitting or lying down.</summary>
	/// <param name="place">What the animation is in relation to.</param>
	/// <param name="hips">Where to put their hips in that, or null to leave them where the animation has them.</param>
	internal void Do( Transform place, Vector3? hips, IReadOnlyList<Layer> what )
	{
		Arms?.Stow();
		if ( what.Count == 0 ) return;
		Rig.Evaluate( what );
		Show( hips is { } at ? place with { Position = place.PointToWorld( at - Rig.Hips ) } : place );
		(raised[0], raised[1], sunk) = (0, 0, 0);
	}

	/// <summary>Shows them sitting somewhere with their hands free for whatever they've got in them.</summary>
	internal void Ride( Transform place, Vector3? hips, IReadOnlyList<Layer> what )
	{
		if ( what.Count == 0 || Arms is null ) { Do( place, hips, what ); return; }
		layers.Clear();
		layers.AddRange( what );
		Arms.Pose( Rig, layers );
		var at = hips is { } seat ? place with { Position = place.PointToWorld( seat - Rig.Hips ) } : place;
		Arms.Point( Rig, at );
		Give( at );
		Show( at );
		Arms.Carry( Rig, at );
		(raised[0], raised[1], sunk) = (0, 0, 0);
	}

	/// <summary>Shows them getting in or out of something.</summary>
	/// <param name="of">What the seat is on.</param>
	/// <param name="ground">How high the ground beside it is.</param>
	internal void Do( Act act, float time, Transform of, float ground )
	{
		Arms?.Stow();
		if ( act.Hips is not { } hips )
		{
			Rig.Evaluate( act.Clip, Math.Clamp( time, 0, act.Clip.Duration ) );
			Show( of );
			return;
		}
		// The seat is where their game had it when this was made, so that's what everything else is measured from
		var whole = act.Before ?? act.Clip;
		Rig.Evaluate( whole, act.Leaving ? 0 : whole.Duration );
		var place = of with { Position = of.PointToWorld( hips - Rig.Hips ) };
		if ( !act.Seated )
		{
			// Their feet start or end on the ground, however high up the seat is
			Rig.Evaluate( whole, act.Leaving ? whole.Duration : 0 );
			var lowest = Enumerable.Range( 0, Rig.Feet ).Select( x => Rig.Foot( x ) is var (foot, sole) ? foot.z - sole : 0 ).DefaultIfEmpty().Min();
			var away = act.Before is not null ? 1 : Math.Clamp( act.Leaving ? time / act.Clip.Duration : 1 - time / act.Clip.Duration, 0, 1 );
			place.Position += Vector3.Up * ((ground - (place.Position.z + lowest)) * away * away * (3 - 2 * away));
		}
		Rig.Evaluate( act.Clip, Math.Clamp( time, 0, act.Clip.Duration ) );
		Show( place );
	}

	/// <summary>s&amp;box only draws what it thinks is in view, going by where the model is, so that has to be where they are.</summary>
	internal void Show( Transform place )
	{
		Slack?.Drape( Rig, place, Time.Delta );
		Renderer.WorldTransform = place;
		Rig.Apply( Renderer, place );
	}

	/// <summary>
	/// The animations are for flat ground. On stairs and slopes the whole body goes down until the lower foot reaches, and
	/// the other knee bends to make up for it.
	/// </summary>
	void Plant( Transform place, bool planted, float lift )
	{
		const float reach = 16;
		Span<float> ground = stackalloc float[2], heights = stackalloc float[2];
		ground.Clear();
		var ease = Math.Min( 1, Time.Delta * 13 );
		for ( var side = 0; side < 2; side++ )
		{
			var (foot, sole) = Rig.Foot( side );
			var under = place.PointToWorld( foot );
			var height = heights[side] = foot.z + lift - sole;
			var normal = Vector3.Up;
			if ( planted )
			{
				var from = under.WithZ( place.Position.z + reach );
				var tr = Scene.Trace.FromTo( from, from - Vector3.Up * reach * 2 ).Radius( 1.5f ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "player", WorldDoors.Tag ).Run();
				if ( tr.Hit && !tr.StartedSolid )
				{
					ground[side] = Math.Clamp( tr.HitPosition.z - place.Position.z, -reach, reach );
					// A foot in the air keeps the turn the animation gives it
					if ( tr.Normal.z > 0.6f ) normal = Vector3.Lerp( tr.Normal, Vector3.Up, Math.Clamp( height / 5, 0, 1 ) ).Normal;
				}
				var landed = height < 1.2f;
				if ( landed && !down[side] ) Stepped?.Invoke( side, tr.Hit ? tr.HitPosition : under, 1 );
				if ( landed || height > 2.4f ) down[side] = landed;
			}
			slopes[side] = Vector3.Lerp( slopes[side], place.Rotation.Inverse * normal, ease ).Normal;
		}
		sunk = sunk.LerpTo( Math.Min( 0, Math.Min( ground[0], ground[1] ) ), ease );
		for ( var side = 0; side < 2; side++ )
		{
			// Quicker up than down, as a foot in the floor looks worse than one just over it. Going from one animation to
			// another can put them through it for a moment too.
			raised[side] = raised[side].LerpTo( ground[side], ground[side] > raised[side] ? Math.Min( 1, ease * 1.8f ) : ease );
			var through = planted ? Math.Max( 0, ground[side] - raised[side] - heights[side] - (MathF.Abs( ground[side] ) > 0.5f ? 1 : 0) ) : 0;
			Rig.Plant( side, raised[side] - sunk + through, slopes[side] );
		}
	}
}
