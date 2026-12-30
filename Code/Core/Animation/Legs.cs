using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Animation;

/// <summary>Somebody's legs: where an animation puts their feet, and bending them to reach uneven ground.</summary>
internal sealed class Legs
{
	internal readonly record struct Leg( int Hip, int Knee, int Ankle, int Toe );

	readonly RageSkeleton skeleton;
	readonly RageAxes axes;
	readonly int[][] chains;
	readonly int[][] below;

	/// <summary>Left, then right. Empty for anything without two legs these games know.</summary>
	public Leg[] Both { get; }

	public Legs( RageSkeleton skeleton, RageAxes axes )
	{
		(this.skeleton, this.axes) = (skeleton, axes);
		// GTA IV's men and women, then everyone in RDR1, and in GTA V
		Both = new[] { "SKEL_{0}_Thigh SKEL_{0}_Calf SKEL_{0}_Foot SKEL_{0}_Toe0", "Char_{0}_Thigh Char_{0}_Calf Char_{0}_Foot Char_{0}_Toe0", "Char_{0}_Thigh Char_{0}_Calf Char_{0}_Foot Char_{0}_Toe", "hip_{0} knee_{0} ankle_{0} ball_{0}" }
			.Select( names => new[] { "L", "R" }.Select( side => names.Replace( "{0}", side ).Split( ' ' ).Select( skeleton.IndexOfName ).ToArray() ).ToArray() )
			.FirstOrDefault( x => x.All( leg => leg.All( bone => bone >= 0 ) ) )?.Select( x => new Leg( x[0], x[1], x[2], x[3] ) ).ToArray() ?? [];
		chains = [.. Both.Select( leg =>
		{
			var chain = new List<int>();
			for ( var i = leg.Toe; i >= 0; i = skeleton.Bones[i].Parent ) chain.Add( i );
			chain.Reverse();
			return chain.ToArray();
		} )];
		below = new int[skeleton.Bones.Length][];
		foreach ( var top in Both.SelectMany( x => new[] { x.Hip, x.Knee, x.Ankle } ) )
		{
			var under = new HashSet<int> { top };
			for ( var i = top + 1; i < skeleton.Bones.Length; i++ ) if ( under.Contains( skeleton.Bones[i].Parent ) ) under.Add( i );
			below[top] = [.. under];
		}
	}

	/// <summary>Where the balls of the feet are, from where the animation has carried them to. Ahead, left and up, in inches.</summary>
	public (RVec3 Left, RVec3 Right) Feet( RageClip clip, float time ) => Both.Length < 2 ? default : (Foot( chains[0], clip, time ), Foot( chains[1], clip, time ));

	/// <summary>Where any bone is, from where the animation has carried them to and facing the way it has turned them.</summary>
	public RVec3 Place( int bone, RageClip clip, float time )
	{
		var chain = new List<int>();
		for ( var i = bone; i >= 0; i = skeleton.Bones[i].Parent ) chain.Insert( 0, i );
		return Foot( [.. chain], clip, time );
	}

	RVec3 Foot( int[] chain, RageClip clip, float time )
	{
		var (place, turn) = (RVec3.Zero, RQuat.Identity);
		foreach ( var i in chain )
		{
			var bone = skeleton.Bones[i];
			place += turn.Rotate( clip.Position( TrackId.BonePosition, bone.Id, time ) ?? bone.Position );
			turn = (turn * (clip.Rotation( TrackId.BoneRotation, bone.Id, time ) ?? bone.Rotation)).Normalized();
		}
		return axes.Position( place );
	}

	/// <summary>Bends a leg to put its ankle somewhere else, leaving the foot turned as it was.</summary>
	public void Reach( (RVec3 Position, RQuat Rotation)[] pose, Leg leg, RVec3 target )
	{
		var foot = pose[leg.Ankle].Rotation;
		var (hip, knee, ankle) = (pose[leg.Hip].Position, pose[leg.Knee].Position, pose[leg.Ankle].Position);
		var (thigh, shin) = (hip - knee, ankle - knee);
		var (upper, lower) = (Length( thigh ), Length( shin ));
		if ( upper < 1e-4f || lower < 1e-4f ) return;
		// Never quite straight, as a leg that locks looks like it snaps
		var reach = Math.Clamp( Length( target - hip ), MathF.Abs( upper - lower ) + 0.001f, (upper + lower) * 0.998f );

		var bent = MathF.Acos( Math.Clamp( Dot( thigh, shin ) / (upper * lower), -1, 1 ) );
		var wanted = MathF.Acos( Math.Clamp( (upper * upper + lower * lower - reach * reach) / (2 * upper * lower), -1, 1 ) );
		var hinge = Cross( thigh, shin );
		if ( hinge.LengthSquared < 1e-9f ) return;
		Turn( pose, leg.Knee, About( hinge, wanted - bent ) );
		Turn( pose, leg.Hip, Between( pose[leg.Ankle].Position - hip, target - hip ) );
		Turn( pose, leg.Ankle, (foot * pose[leg.Ankle].Rotation.Inverse()).Normalized() );
	}

	/// <summary>Turns a bone where it is, and everything that hangs from it.</summary>
	public void Turn( (RVec3 Position, RQuat Rotation)[] pose, int top, RQuat turn )
	{
		var centre = pose[top].Position;
		foreach ( var i in below[top] ) pose[i] = (centre + turn.Rotate( pose[i].Position - centre ), (turn * pose[i].Rotation).Normalized());
	}

	static float Dot( RVec3 a, RVec3 b ) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
	static float Length( RVec3 v ) => MathF.Sqrt( v.LengthSquared );
	static RVec3 Cross( RVec3 a, RVec3 b ) => new( a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X );

	static RQuat About( RVec3 axis, float radians )
	{
		var (sin, cos) = MathF.SinCos( radians / 2 );
		var v = axis * (sin / Length( axis ));
		return new RQuat( v.X, v.Y, v.Z, cos ).Normalized();
	}

	/// <summary>The shortest turn from one direction to another.</summary>
	public static RQuat Between( RVec3 from, RVec3 to )
	{
		var axis = Cross( from, to );
		var w = MathF.Sqrt( from.LengthSquared * to.LengthSquared ) + Dot( from, to );
		return w < 1e-6f ? RQuat.Identity : new RQuat( axis.X, axis.Y, axis.Z, w ).Normalized();
	}
}
