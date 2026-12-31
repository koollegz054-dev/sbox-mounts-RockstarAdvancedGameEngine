using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Graphics;

namespace RageMounts.Mounting;

/// <summary>
/// A built model's skeleton in its game's own terms. Clips are shared by hundreds of models, so instead of baking
/// them into each, a rig poses its renderer from a clip while it plays.
/// </summary>
/// <param name="controls">What moves their face, if it isn't animated bone by bone.</param>
internal sealed class RageRig( RageAxes axes, RageSkeleton skeleton, string[] names, FaceControls controls = null, IExpressions expressions = null )
{
	static readonly Dictionary<string, RageRig> Known = new( StringComparer.OrdinalIgnoreCase );

	internal static void Remember( string path, RageRig rig ) { lock ( Known ) Known[path] = rig; }
	internal static RageRig For( Model model ) { lock ( Known ) return model is null ? null : Known.GetValueOrDefault( model.Name ) ?? Known.GetValueOrDefault( model.ResourcePath ?? "" ); }

	readonly (RVec3 Position, RQuat Rotation)[] pose = new (RVec3, RQuat)[skeleton.Bones.Length];
	/// <summary>Each bone from the one it hangs from, before they're put together.</summary>
	readonly (RVec3 Position, RQuat Rotation)[] local = new (RVec3, RQuat)[skeleton.Bones.Length], other = new (RVec3, RQuat)[skeleton.Bones.Length];
	readonly Legs legs = new( skeleton, axes );

	internal RageSkeleton Skeleton => skeleton;

	// Share immutable skeletons and animation sets, never the current pose. Otherwise
	// a later pedestrian using the same model can change a rider or camera's bones.
	internal RageRig Instance() => new( axes, skeleton, names, controls, expressions )
	{
		Moves = Moves, Animal = Animal, Lift = Lift, Wheels = Wheels, Shell = Shell, Sole = Sole,
		Front = Front, Marks = Marks, relaxed = relaxed
	};
	internal RageAxes Axes => axes;
	/// <summary>Whether it's in somebody's hand, so that its animations don't take it anywhere. GTA V's are all made a metre up.</summary>
	internal bool Carried { get; set; }
	public int IndexOf( ushort id ) => skeleton.IndexOfId( id );

	/// <summary>Works out every bone in model space.</summary>
	/// <param name="face">A second clip that moves the bones of the face, where the first leaves them alone.</param>
	public void Evaluate( RageClip clip, float time, RageClip face = null )
	{
		Read( clip, time, face, local );
		expressions?.Work( skeleton, clip, time, local, true, face );
		Hang();
	}

	/// <summary>
	/// Where the bottom of somebody's back is in an animation, or the middle of anything else, from where the animation is.
	/// It doesn't pose them, so it's safe on any thread.
	/// </summary>
	public Vector3 Middle( RageClip clip, float time )
	{
		var at = RVec3.Zero;
		for ( var i = Spine.Length > 0 ? Spine[0] : 0; i >= 0; i = skeleton.Bones[i].Parent )
		{
			var bone = skeleton.Bones[i];
			at = (clip?.Position( TrackId.BonePosition, bone.Id, time ) ?? bone.Position) + (bone.Parent < 0 || at != RVec3.Zero ? clip?.Rotation( TrackId.BoneRotation, bone.Id, time ) ?? bone.Rotation : RQuat.Identity).Rotate( at );
			if ( bone.Parent < 0 && clip?.Position( TrackId.MoverPosition, 0, time ) is { } travel ) at = travel + (clip.Rotation( TrackId.MoverRotation, 0, time ) ?? RQuat.Identity).Rotate( at );
		}
		return ModelFactory.ToVector( axes.Position( at ) );
	}

	/// <summary>
	/// Works out every bone from several movement clips at once. Where those would carry them is left out, except for the
	/// height, which crouching needs.
	/// </summary>
	public void Evaluate( IReadOnlyList<Layer> layers )
	{
		Blend( layers, local );
		expressions?.Work( skeleton, null, 0, local, face: false );
		Hang();
	}

	/// <param name="under">What they do otherwise, for whatever an animation leaves alone.</param>
	void Blend( IReadOnlyList<Layer> layers, (RVec3 Position, RQuat Rotation)[] into, (RVec3 Position, RQuat Rotation)[] under = null )
	{
		var total = 0f;
		foreach ( var layer in layers )
		{
			Read( layer.Clip, layer.Time, null, total == 0 ? into : other, layer, under );
			total += layer.Weight;
			if ( total == layer.Weight ) continue;
			var share = layer.Weight / total;
			for ( var i = 0; i < into.Length; i++ )
				into[i] = (into[i].Position + (other[i].Position - into[i].Position) * share, RQuat.Blend( into[i].Rotation, other[i].Rotation, share ));
		}
	}

	/// <summary>
	/// The same, but from the waist up they're doing something else as well, such as aiming. What their hips do then
	/// doesn't throw that off: it's put as upright as that animation has it.
	/// </summary>
	/// <param name="upper">What their arms are doing. As in an animation of all of them.</param>
	/// <param name="share">How much of that shows.</param>
	/// <param name="whole">How much of it their legs do too.</param>
	public void Evaluate( IReadOnlyList<Layer> layers, IReadOnlyList<Layer> upper, float share, float whole, bool steadyHead = false )
	{
		Blend( layers, local );
		if ( holding is { } around )
		{
			Read( around.Clip, around.Time, null, other, around );
			foreach ( var i in Fingers ) local[i] = other[i];
		}
		if ( upper.Count > 0 && (share > 0.001f || whole > 0.001f) && Spine.Length > 0 )
		{
			raised ??= new (RVec3, RQuat)[local.Length];
			ahead.Clear();
			foreach ( var layer in upper ) ahead.Add( layer with { Heading = layer.Heading + layer.Clip.Facing( axes ) } );
			// Most of what GTA V has for carrying a weapon or putting it away says nothing about their hips and which way they face.
			// That's up to their legs then. How they were modelled is backwards.
			Blend( ahead, raised, local );
			// How the lowest of the spine stands in each of them, which is measured from the ground and not from the hips
			var top = Spine[0];
			var (from, to) = (Standing( local, top ), Standing( raised, top ));
			var above = From( top );
			for ( var i = 0; i < local.Length; i++ )
			{
				var much = above.Contains( i ) ? Math.Max( share, whole ) : whole;
				if ( steadyHead && skeleton.Bones[i].Name is { } name && (name.StartsWith( "neck", StringComparison.OrdinalIgnoreCase )
					|| name.Equals( "head", StringComparison.OrdinalIgnoreCase ) || name.StartsWith( "SKEL_Neck", StringComparison.OrdinalIgnoreCase )
					|| name.Equals( "SKEL_Head", StringComparison.OrdinalIgnoreCase )) )
					much *= 0.12f;
				if ( much > 0.001f ) local[i] = (local[i].Position + (raised[i].Position - local[i].Position) * much, RQuat.Blend( local[i].Rotation, raised[i].Rotation, much ));
			}
			var hips = Standing( local, skeleton.Bones[top].Parent );
			local[top] = (local[top].Position, (hips.Inverse() * RQuat.Blend( from, to, Math.Max( share, whole ) )).Normalized());
		}
		expressions?.Work( skeleton, null, 0, local, face: false );
		Hang();
	}
	(RVec3 Position, RQuat Rotation)[] raised;
	readonly List<Layer> ahead = [];

	/// <summary>Has the right hand closed around something, as it is in an animation, whatever the rest of them does.</summary>
	public void Hold( Layer? around ) => holding = around;
	Layer? holding;
	/// <summary>Everything that hangs from the right hand, but not the hand itself.</summary>
	int[] Fingers => fingers ??= new[] { "Char_R_Hand", "wrist_r", "SKEL_R_Hand" }.Select( skeleton.IndexOfName ).FirstOrDefault( x => x >= 0, -1 ) is var top and >= 0 ? [.. From( top ).Where( x => x != top )] : [];
	int[] fingers;

	/// <summary>Which way a bone is turned, before everything is put together.</summary>
	RQuat Standing( (RVec3 Position, RQuat Rotation)[] of, int bone )
	{
		var turn = RQuat.Identity;
		for ( ; bone >= 0; bone = skeleton.Bones[bone].Parent ) turn = of[bone].Rotation * turn;
		return turn.Normalized();
	}

	/// <summary>The bones of their back, from the hips up. Empty for what has none these games know.</summary>
	public int[] Spine => spine ??= new[] { "Char_Spine Char_Spine1 Char_Spine2 Char_Spine3", "spine00 spine01 spine02 spine03", "SKEL_Spine_Root SKEL_Spine0 SKEL_Spine1 SKEL_Spine2 SKEL_Spine3 SKEL_Spine4 SKEL_Spine5 SKEL_Spine6" }
		.Select( x => x.Split( ' ' ).Select( skeleton.IndexOfName ).Where( i => i >= 0 ).ToArray() ).FirstOrDefault( x => x.Length > 1 ) ?? [];
	int[] spine;

	/// <summary>A bone and everything that hangs from it.</summary>
	HashSet<int> From( int top )
	{
		if ( under.TryGetValue( top, out var known ) ) return known;
		var found = new HashSet<int> { top };
		for ( var i = top + 1; i < skeleton.Bones.Length; i++ ) if ( found.Contains( skeleton.Bones[i].Parent ) ) found.Add( i );
		return under[top] = found;
	}
	readonly Dictionary<int, HashSet<int>> under = [];

	/// <summary>The right hand, where a gun goes. Minus one if they have none these games know.</summary>
	public int Hand => hand ??= new[] { "Char_R_Hand", "wrist_r_Attachment", "wrist_r", "PH_R_Hand", "SKEL_R_Hand" }.Select( skeleton.IndexOfName ).Where( x => x >= 0 ).FirstOrDefault( -1 );
	int? hand;
	internal int LeftHand => leftHand ??= new[] { "PH_L_Hand", "SKEL_L_Hand" }.Select( skeleton.IndexOfName ).FirstOrDefault( x => x >= 0, -1 );
	internal int Head => head ??= new[] { "SKEL_Head", "SKEL_Neck1", "SKEL_Neck0" }.Select( skeleton.IndexOfName ).FirstOrDefault( x => x >= 0, -1 );
	internal int Holster => holster ??= new[] { "PH_R_Holster", "PH_Holster_R", "SKEL_R_Holster", "MH_R_Holster", "SKEL_Pelvis" }.Select( skeleton.IndexOfName ).FirstOrDefault( x => x >= 0, -1 );
	int? leftHand, head, holster;

	/// <summary>Which way something goes, in degrees to the left and up.</summary>
	internal static (float Yaw, float Pitch) Way( Vector3 v ) => (MathF.Atan2( v.y, v.x ) * (180 / MathF.PI), MathF.Atan2( v.z, MathF.Sqrt( v.x * v.x + v.y * v.y ) ) * (180 / MathF.PI));

	/// <summary>Remembers how they are, so that something can be tried out, and has them that way again.</summary>
	public void Keep() => pose.CopyTo( kept ??= new (RVec3, RQuat)[pose.Length], 0 );
	public void Back() => kept?.CopyTo( pose, 0 );
	(RVec3, RQuat)[] kept;

	/// <summary>Twists their back, a little in every bone of it, without leaning them over.</summary>
	/// <param name="yaw">Degrees to the left.</param>
	/// <param name="pitch">Degrees up.</param>
	/// <param name="facing">Which way they'll be facing once they have, as up and down is around whatever is to the left of that.</param>
	public void Twist( float yaw, float pitch, float facing )
	{
		if ( Spine.Length == 0 ) return;
		var (sin, cos) = MathF.SinCos( facing * MathF.PI / 180 );
		var left = axes.FromDirection( new RVec3( -sin, cos, 0 ) );
		var (s, c) = MathF.SinCos( -pitch / Spine.Length * MathF.PI / 360 );
		var turn = new RQuat( left.X * s, left.Y * s, left.Z * s, c ) * Turned( yaw / Spine.Length );
		foreach ( var bone in Spine )
		{
			var centre = pose[bone].Position;
			foreach ( var i in From( bone ) ) pose[i] = (centre + turn.Rotate( pose[i].Position - centre ), (turn * pose[i].Rotation).Normalized());
		}
	}

	/// <summary>Which way a bone faces, in model space, if it faced the way their chest does as they were modelled.</summary>
	public Vector3 Way( int bone )
	{
		bind ??= ModelFactory.BindPose( axes, skeleton );
		// Which isn't straight ahead for all of them
		front ??= Chest is null ? Vector3.Forward : Rotation.FromYaw( Way( bind[shoulders.Value.Left].Position - bind[shoulders.Value.Right].Position ).Yaw - 90 ).Forward;
		return Bone( bone ).Rotation * bind[bone].Rotation.Inverse * front.Value;
	}
	Vector3? front;

	/// <summary>Turns a bone and everything that hangs from it, around where it is, once they've been put together.</summary>
	/// <param name="around">In model space.</param>
	public void Turn( int bone, Vector3 around, float degrees )
	{
		if ( bone < 0 || MathF.Abs( degrees ) < 0.005f ) return;
		var axis = axes.FromDirection( new RVec3( around.x, around.y, around.z ) );
		var (s, c) = MathF.SinCos( degrees * MathF.PI / 360 );
		var turn = new RQuat( axis.X * s, axis.Y * s, axis.Z * s, c );
		var centre = pose[bone].Position;
		foreach ( var i in From( bone ) ) pose[i] = (centre + turn.Rotate( pose[i].Position - centre ), (turn * pose[i].Rotation).Normalized());
	}

	/// <summary>
	/// Has their fingers and neck as they are in an animation whenever another says nothing about them, which is nearly always in Red
	/// Dead Redemption 2. As they were modelled, their hands are stretched out flat.
	/// </summary>
	internal void Unclench( RageClip hands )
	{
		if ( hands is null || relaxed is not null ) return;
		var made = new RQuat?[skeleton.Bones.Length];
		for ( var i = 0; i < made.Length; i++ )
			if ( skeleton.Bones[i].Name is { } name && (name.Contains( "_Finger", StringComparison.Ordinal ) || name.StartsWith( "SKEL_Neck", StringComparison.Ordinal ) || name == "SKEL_Head") ) made[i] = hands.Rotation( TrackId.BoneRotation, skeleton.Bones[i].Id, 0 );
		relaxed = made;
	}
	RQuat?[] relaxed;

	/// <param name="inPlace">For someone who's being moved, how far the animation has turned them and whether they're in the air.</param>
	/// <param name="under">How they are otherwise, for the bones it says nothing about. Only for games where that means something.</param>
	void Read( RageClip clip, float time, RageClip face, (RVec3, RQuat)[] into, Layer? inPlace = null, (RVec3 Position, RQuat Rotation)[] under = null )
	{
		if ( clip is not { Loose: true } ) under = null;
		var expressive = controls is not null && controls.Work( clip, time );
		for ( var i = 0; i < into.Length; i++ )
		{
			var bone = skeleton.Bones[i];
			var position = clip?.Position( TrackId.BonePosition, bone.Id, time ) ?? face?.Position( TrackId.BonePosition, bone.Id, time ) ?? bone.Position;
			var animated = clip?.Rotation( TrackId.BoneRotation, bone.Id, time ) ?? face?.Rotation( TrackId.BoneRotation, bone.Id, time );
			var rotation = animated ?? relaxed?[i] ?? bone.Rotation;
			var (with, roll) = skeleton.Followers[i];
			if ( with >= 0 && skeleton.Bones[with] is var leader && clip?.Rotation( TrackId.BoneRotation, leader.Id, time ) is { } led )
			{
				var follows = RageSkeleton.Follow( bone.Rotation, leader.Rotation, led, roll );
				if ( animated is not { } own || !RageSkeleton.PointsAlike( own, follows ) ) rotation = follows;
			}
			if ( expressive )
			{
				position = controls.Position( bone.Id, bone.Position ) ?? position;
				rotation = controls.Rotation( bone.Id, bone.Rotation ) ?? rotation;
			}
			if ( under is not null && animated is null )
			{
				into[i] = under[i];
				// One that keeps a sleeve from wringing goes with the arm, which this does move
				if ( with < 0 || clip.Rotation( TrackId.BoneRotation, skeleton.Bones[with].Id, time ) is null ) continue;
			}
			if ( bone.Parent < 0 && !Carried && clip?.Position( TrackId.MoverPosition, 0, time ) is { } travel )
			{
				var turn = clip.Rotation( TrackId.MoverRotation, 0, time ) ?? RQuat.Identity;
				if ( inPlace is { } layer )
				{
					turn = Turned( -layer.Heading ) * turn;
					travel = Raised( layer.Airborne ? 0 : axes.Position( travel ).Z - clip.Above( axes ) );
				}
				position = travel + turn.Rotate( position );
				rotation = turn * rotation;
			}
			into[i] = (position, rotation);
		}
	}

	void Hang()
	{
		for ( var i = 0; i < pose.Length; i++ )
		{
			var (position, rotation) = local[i];
			var above = skeleton.Bones[i].Parent;
			if ( above < 0 ) { pose[i] = (position, rotation.Normalized()); continue; }
			var parent = pose[above];
			pose[i] = (parent.Position + parent.Rotation.Rotate( position ), (parent.Rotation * rotation).Normalized());
		}
	}

	/// <summary>What their body is made of once they've gone limp. Empty for what hasn't got one like people do.</summary>
	internal IReadOnlyList<Limb> Limbs => limbs ??= Core.Animation.Limbs.Of( skeleton, axes );
	List<Limb> limbs;

	/// <summary>How each bone hangs from the one before it, as they are now.</summary>
	internal (RVec3 Position, RQuat Rotation)[] Held()
	{
		var made = new (RVec3, RQuat)[pose.Length];
		for ( var i = 0; i < pose.Length; i++ )
			made[i] = skeleton.Bones[i].Parent is >= 0 and var above ? Hung( above, i ) : pose[i];
		return made;
	}

	(RVec3 Position, RQuat Rotation) Hung( int above, int bone )
	{
		var back = pose[above].Rotation.Inverse();
		return (back.Rotate( pose[bone].Position - pose[above].Position ), (back * pose[bone].Rotation).Normalized());
	}

	/// <summary>Puts every bone where physics has taken the parts of their body.</summary>
	/// <param name="held">How the rest hang from those.</param>
	/// <param name="parts">Where each of <see cref="Limbs"/> is, in model space.</param>
	internal void Limp( (RVec3 Position, RQuat Rotation)[] held, Transform[] parts )
	{
		moved ??= [.. Enumerable.Range( 0, pose.Length ).Select( bone => Enumerable.Range( 0, Limbs.Count ).FirstOrDefault( x => Limbs[x].Bone == bone, -1 ) )];
		for ( var i = 0; i < pose.Length; i++ )
		{
			if ( moved[i] >= 0 )
			{
				var (p, r) = (parts[moved[i]].Position, parts[moved[i]].Rotation);
				var turn = axes.FromDirection( new RVec3( r.x, r.y, r.z ) );
				pose[i] = (axes.FromPosition( new RVec3( p.x, p.y, p.z ) ), new RQuat( turn.X, turn.Y, turn.Z, r.w ).Normalized());
				continue;
			}
			var above = skeleton.Bones[i].Parent;
			if ( above < 0 ) { pose[i] = held[i]; continue; }
			var (position, rotation) = held[i];
			// The ones that keep a sleeve from wringing go with the arm
			var (with, roll) = skeleton.Followers[i];
			if ( with >= 0 && with < i && moved[with] >= 0 && skeleton.Bones[with].Parent is >= 0 and var from )
				rotation = RageSkeleton.Follow( skeleton.Bones[i].Rotation, skeleton.Bones[with].Rotation, Hung( from, with ).Rotation, roll );
			var parent = pose[above];
			pose[i] = (parent.Position + parent.Rotation.Rotate( position ), (parent.Rotation * rotation).Normalized());
		}
	}
	int[] moved;

	/// <summary>Whether a clip moves this one's bones, rather than those of some other sort of animal.</summary>
	public bool Fits( RageClip clip )
	{
		int known = 0, all = 0;
		foreach ( var (track, bone) in clip.Tracks )
			if ( track == TrackId.BoneRotation ) { all++; if ( skeleton.IndexOfId( bone ) >= 0 ) known++; }
		return all > 0 && known > all / 2;
	}

	/// <summary>Upwards, in the game's own axes.</summary>
	RVec3 Up => axes == RageAxes.ZUp ? new RVec3( 0, 0, 1 ) : new RVec3( 0, 1, 0 );
	RVec3 Raised( float inches ) => Up * (inches / RageAxes.InchesPerMetre);
	RQuat Turned( float degrees )
	{
		var (sin, cos) = MathF.SinCos( degrees * MathF.PI / 360 );
		return new( Up.X * sin, Up.Y * sin, Up.Z * sin, cos );
	}

	/// <summary>What they can do on foot, once <see cref="RageGameMount.MovesOf"/> has read it, and how far to raise them for that.</summary>
	internal MoveSet Moves { get; set; }
	/// <summary>What it can do, for an animal.</summary>
	internal AnimalMoves Animal { get; set; }
	internal float Lift { get; set; }

	/// <summary>The wheels of a vehicle, by their bone: where the middle of each is on the model, and how big it is.</summary>
	public IReadOnlyDictionary<string, (Vector3 Middle, float Radius)> Wheels { get; init; }
	/// <summary>Everything a vehicle is but its wheels and the pole its horses pull it by.</summary>
	public BBox Shell { get; init; }

	/// <summary>The height of the lowest part of them as they were modelled, which is the soles of their feet.</summary>
	public float Sole { get; init; }

	/// <summary>
	/// How far to raise them so they stand on the ground. GTA IV's people are placed by their hips and RDR1's by their
	/// feet, so it's worked out from what they look like standing.
	/// </summary>
	public float Standing( RageClip idle )
	{
		if ( legs.Both.Length == 0 || idle is null ) return -Sole;
		Evaluate( [new Layer( idle, 0, 1, false, 0 )] );
		bind ??= ModelFactory.BindPose( axes, skeleton );
		return -legs.Both.Min( x => Bone( x.Toe ).Position.z - (bind[x.Toe].Position.z - Sole) );
	}

	/// <summary>Where their hips are, in model space.</summary>
	public Vector3 Hips => Bone( legs.Both.Length == 0 ? 0 : Math.Max( 0, skeleton.Bones[legs.Both[0].Hip].Parent ) ).Position;
	public int Feet => legs.Both.Length;
	/// <summary>Which way their hips face, in degrees, in model space.</summary>
	public float Facing
	{
		get
		{
			if ( legs.Both.Length < 2 ) return 0;
			var across = Bone( legs.Both[0].Hip ).Position - Bone( legs.Both[1].Hip ).Position;
			return Degrees.Wrap( MathF.Atan2( across.y, across.x ) * (180 / MathF.PI) - 90 );
		}
	}
	/// <summary>Which way their chest faces, the same way. Null for all but GTA V's.</summary>
	public float? Chest
	{
		get
		{
			shoulders ??= (skeleton.IndexOfName( "SKEL_L_Clavicle" ), skeleton.IndexOfName( "SKEL_R_Clavicle" ));
			if ( shoulders is not (>= 0, >= 0) ) return null;
			var across = Bone( shoulders.Value.Left ).Position - Bone( shoulders.Value.Right ).Position;
			return Degrees.Wrap( MathF.Atan2( across.y, across.x ) * (180 / MathF.PI) - 90 );
		}
	}
	(int Left, int Right)? shoulders;
	/// <summary>Where the ball of a foot is, in model space, and how far off the ground that is when they stand.</summary>
	public (Vector3 Place, float Height) Foot( int side )
	{
		bind ??= ModelFactory.BindPose( axes, skeleton );
		var toe = legs.Both[side].Toe;
		return (Bone( toe ).Position, bind[toe].Position.z - Sole);
	}
	/// <summary>Bends a leg to put its foot higher or lower than the animation does, and tilts it to lie on a slope.</summary>
	/// <param name="up">Which way is away from the ground there, in model space.</param>
	public void Plant( int side, float raise, Vector3 up )
	{
		var leg = legs.Both[side];
		if ( up.z < 0.995f )
		{
			var before = Bone( leg.Toe ).Position.z;
			// Back to the game's axes, which are only turned from these
			var there = axes == RageAxes.ZUp ? new RVec3( -up.y, up.x, up.z ) : new RVec3( -up.y, up.z, -up.x );
			legs.Turn( pose, leg.Ankle, Legs.Between( Raised( 1 ), there ) );
			// It turns at the ankle, but it's the ball of the foot that has to end up on the ground
			raise += before - Bone( leg.Toe ).Position.z;
		}
		if ( MathF.Abs( raise ) > 0.05f ) legs.Reach( pose, leg, pose[leg.Ankle].Position + Raised( raise ) );
	}

	public Transform Bone( int index ) => ModelFactory.ToTransform( axes, pose[index].Position, pose[index].Rotation );

	/// <summary>The end of a thing that's furthest forward as it was modelled, and the bone that's on.</summary>
	public (Vector3 Place, int Bone) Front { get; init; }

	/// <summary>Where that is now and which way it points, in model space.</summary>
	public Transform Muzzle()
	{
		var bone = Math.Clamp( Front.Bone, 0, pose.Length - 1 );
		var now = Bone( bone );
		bind ??= ModelFactory.BindPose( axes, skeleton );
		return new Transform( now.PointToWorld( bind[bone].PointToLocal( Front.Place ) ), now.Rotation * bind[bone].Rotation.Inverse );
	}

	/// <summary>
	/// Places on a gun, in model space as it was modelled: "grip" for the hand that fires it, "hold" for the other one,
	/// "muzzle", "eject" and "holster".
	/// </summary>
	public IReadOnlyDictionary<string, Transform> Marks { get; init; } = new Dictionary<string, Transform>();

	/// <summary>Whether this is somebody, or a horse, and not a thing.</summary>
	public bool HasSpine => skeleton.IndexOfName( "spine00" ) >= 0;

	/// <summary>How far a point is from the nearest bone, and which that is. Both in model space.</summary>
	public float Closest( Vector3 point, out int bone )
	{
		(bone, var best) = (0, float.MaxValue);
		// The first only holds the rest
		for ( var i = 1; i < pose.Length; i++ )
			if ( ModelFactory.ToVector( axes.Position( pose[i].Position ) ).Distance( point ) is var away && away < best ) (bone, best) = (i, away);
		return best;
	}

	/// <summary>Where a point on a bone would be if they stood as they were modelled. Both in model space.</summary>
	public Vector3 Unposed( int bone, Vector3 point ) => (bind ??= ModelFactory.BindPose( axes, skeleton ))[bone].PointToWorld( Bone( bone ).PointToLocal( point ) );
	Transform[] bind;

	/// <param name="root">Where the pose is relative to, in the world.</param>
	public void Apply( SkinnedModelRenderer renderer, Transform root )
	{
		// s&box describes these as being in the world, but takes them relative to the model, as its own ragdolls give them
		var model = renderer.WorldTransform;
		for ( var i = 0; i < Math.Min( pose.Length, RageModelLoader.MostBones ); i++ )
			renderer.TrySetBoneTransform( names[i], model.ToLocal( root.ToWorld( Bone( i ) ) ) );
	}

	/// <summary>Where every bone is in the world.</summary>
	public Transform[] Spread( Transform root ) => [.. Enumerable.Range( 0, pose.Length ).Select( x => root.ToWorld( Bone( x ) ) )];

	/// <summary>The same, on their way there from somewhere else.</summary>
	public void Apply( SkinnedModelRenderer renderer, Transform root, Transform[] from, float share )
	{
		var model = renderer.WorldTransform;
		for ( var i = 0; i < Math.Min( pose.Length, RageModelLoader.MostBones ); i++ )
		{
			var to = root.ToWorld( Bone( i ) );
			renderer.TrySetBoneTransform( names[i], model.ToLocal( new Transform( Vector3.Lerp( from[i].Position, to.Position, share ), Rotation.Slerp( from[i].Rotation, to.Rotation, share ) ) ) );
		}
	}
}
