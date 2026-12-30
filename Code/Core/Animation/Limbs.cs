using RageMounts.Core.Graphics;

namespace RageMounts.Core.Animation;

/// <summary>
/// One of the parts somebody's body is made of once they've gone limp. All of it is in s&amp;box's axes and inches, from the
/// bone it goes with.
/// </summary>
/// <param name="Bone">The bone it moves, along with everything that hangs from that and isn't on another part.</param>
/// <param name="Parent">Which other part it hangs from. Minus one for the hips.</param>
/// <param name="From">It's round, from here</param>
/// <param name="To">to here.</param>
internal sealed record Limb( string Name, int Bone, int Parent, RVec3 From, RVec3 To, float Radius, float Mass )
{
	/// <summary>Whether it only bends one way, as knees and elbows do.</summary>
	public bool Hinge { get; init; }
	/// <summary>For anything else, degrees it can go away from the middle of where it can be.</summary>
	public float Swing { get; init; }
	/// <summary>Degrees it can bend, or turn about itself.</summary>
	public float Least { get; init; }
	public float Most { get; init; }
	/// <summary>
	/// Where the joint is and how it's turned, from the bone of the part it hangs from and from its own. It bends around the
	/// third axis of that, and swings away from it.
	/// </summary>
	public (RVec3 Position, RQuat Rotation) OnParent { get; init; }
	public (RVec3 Position, RQuat Rotation) OnSelf { get; init; }
}

/// <summary>
/// Works out what somebody's body is made of from their skeleton, so that physics can throw it about. Both games have the same
/// parts under different names.
/// </summary>
internal static class Limbs
{
	/// <summary>The first name is GTA IV's, the second is RDR1's and the third GTA V's. L and l stand for either side.</summary>
	static readonly string[][] Names =
	[
		["Char", "root", "SKEL_ROOT"], ["Char_Spine1", "spine01", "SKEL_Spine1"], ["Char_Spine3", "spine03", "SKEL_Spine3"], ["Char_Neck", "neck", "SKEL_Neck_1"], ["Char_Head", "head", "SKEL_Head"],
		["Char_L_UpperArm", "arm_l", "SKEL_L_UpperArm"], ["Char_L_Forearm", "elbow_l", "SKEL_L_Forearm"], ["Char_L_Hand", "wrist_l", "SKEL_L_Hand"],
		["Char_L_Thigh", "hip_l", "SKEL_L_Thigh"], ["Char_L_Calf", "knee_l", "SKEL_L_Calf"], ["Char_L_Foot", "ankle_l", "SKEL_L_Foot"], ["Char_L_Toe0", "ball_l", "SKEL_L_Toe0"]
	];

	/// <summary>Every part, each after the one it hangs from. Empty for what hasn't got a body like that.</summary>
	public static List<Limb> Of( RageSkeleton skeleton, RageAxes axes )
	{
		var made = new List<Limb>();
		var bind = skeleton.BindPose();
		var turns = bind.Select( x => axes.Rotation( x.Rotation ) ).ToArray();
		var places = bind.Select( x => axes.Position( x.Position ) ).ToArray();
		int Find( int name, bool right )
		{
			for ( var game = 0; game < 3; game++ )
			{
				var called = Names[name][game];
				if ( right ) called = game == 1 ? called.Replace( "_l", "_r" ) : called.Replace( "_L_", "_R_" );
				if ( skeleton.IndexOfName( called ) is >= 0 and var at ) return at;
			}
			return -1;
		}
		var middle = Enumerable.Range( 0, 5 ).Select( x => Find( x, false ) ).ToArray();
		var sides = new[] { false, true }.Select( right => Enumerable.Range( 5, 7 ).Select( x => Find( x, right ) ).ToArray() ).ToArray();
		// Only the balls of their feet can be done without
		if ( middle.Any( x => x < 0 ) || sides.Any( x => x[..6].Any( y => y < 0 ) ) ) return made;

		RVec3 At( int bone ) => places[bone];
		var (up, ahead) = (new RVec3( 0, 0, 1 ), new RVec3( 1, 0, 0 ));
		// How big they are, compared to most
		var size = Math.Clamp( Length( At( sides[0][3] ) - At( sides[0][4] ) ) / 16.5f, 0.5f, 1.4f );

		(RVec3, RQuat) On( int bone, RVec3 place, RQuat turn )
		{
			var back = turns[bone].Inverse();
			return (back.Rotate( place - places[bone] ), (back * turn).Normalized());
		}
		RVec3 Local( int bone, RVec3 place ) => turns[bone].Inverse().Rotate( place - places[bone] );
		int Add( string name, int bone, int parent, RVec3 from, RVec3 to, float radius, float mass, Limb joint = null, RVec3 along = default, RVec3 rest = default )
		{
			var limb = new Limb( name, bone, parent, Local( bone, from ), Local( bone, to ), radius * size, mass );
			if ( joint is not null )
			{
				var self = Legs.Between( up, Unit( along ) );
				var other = joint.Hinge ? self : Legs.Between( Unit( along ), Unit( rest ) ) * self;
				limb = limb with { Hinge = joint.Hinge, Swing = joint.Swing, Least = joint.Least, Most = joint.Most, OnParent = On( made[parent].Bone, At( bone ), other.Normalized() ), OnSelf = On( bone, At( bone ), self ) };
			}
			made.Add( limb );
			return made.Count - 1;
		}
		static Limb Ball( float swing, float twist ) => new( null, 0, 0, default, default, 0, 0 ) { Swing = swing, Least = -twist, Most = twist };
		static Limb Bend( float least, float most ) => new( null, 0, 0, default, default, 0, 0 ) { Hinge = true, Least = least, Most = most };

		var across = new RVec3( 0, 1, 0 ) * size;
		var hips = Add( "hips", middle[0], -1, At( middle[0] ) + across * 2.8f, At( middle[0] ) - across * 2.8f, 4.4f, 14 );
		var waist = (At( middle[1] ) + At( middle[2] )) * 0.5f;
		var belly = Add( "belly", middle[1], hips, waist + across * 2.4f, waist - across * 2.4f, 4.2f, 10, Ball( 32, 35 ), up, up );
		var ribs = At( middle[2] ) + (At( middle[3] ) - At( middle[2] )) * 0.45f;
		var chest = Add( "chest", middle[2], belly, ribs + across * 3.2f, ribs - across * 3.2f, 4.8f, 18, Ball( 32, 28 ), up, up );
		var crown = At( middle[4] );
		Add( "head", middle[3], chest, crown + new RVec3( 0.9f, 0, 1.6f ) * size, crown + new RVec3( 0.9f, 0, 4.2f ) * size, 3.5f, 6, Ball( 48, 55 ), up, up + ahead * 0.15f );

		for ( var i = 0; i < 2; i++ )
		{
			var side = sides[i];
			var (l, name) = (i == 0 ? 1f : -1f, i == 0 ? "left " : "right ");
			RVec3 shoulder = At( side[0] ), elbow = At( side[1] ), wrist = At( side[2] );
			var upper = Unit( elbow - shoulder );
			var arm = Add( name + "arm", side[0], chest, shoulder, elbow, 1.8f, 3, Ball( 100, 75 ), upper, new RVec3( 0.35f, 0.62f * l, -0.45f ) );
			var lower = Unit( wrist - elbow );
			// It bends forwards, from as straight as it was made
			Add( name + "forearm", side[1], arm, elbow, wrist + lower * (3.5f * size), 1.6f, 2.5f, Bend( -8, 145 ), Cross( lower, ahead ) );

			RVec3 hip = At( side[3] ), knee = At( side[4] ), ankle = At( side[5] );
			var thigh = Add( name + "thigh", side[3], hips, hip, knee, 2.9f, 9, Ball( 80, 55 ), knee - hip, new RVec3( 0.62f, 0.12f * l, -0.8f ) );
			var calf = Add( name + "calf", side[4], thigh, knee, ankle, 2, 5, Bend( -8, 145 ), Cross( Unit( ankle - knee ), ahead * -1 ) );
			var toes = side[6] >= 0 ? At( side[6] ) : ankle + new RVec3( 4.5f, 0, -3 ) * size;
			Add( name + "foot", side[5], calf, ankle + new RVec3( -0.8f, 0, -1.4f ) * size, toes + new RVec3( 1.2f, 0, 0.4f ) * size, 1.4f, 2, Ball( 45, 42 ), Unit( ankle - knee ), Unit( ankle - knee ) );
		}
		return made;
	}

	static float Length( RVec3 v ) => MathF.Sqrt( v.LengthSquared );
	static RVec3 Unit( RVec3 v ) => v * (1 / MathF.Max( 0.0001f, Length( v ) ));
	static RVec3 Cross( RVec3 a, RVec3 b ) => Unit( new( a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X ) );
}
