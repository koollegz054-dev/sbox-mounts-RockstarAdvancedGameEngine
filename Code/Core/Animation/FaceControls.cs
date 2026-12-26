using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.Animation;

/// <summary>
/// How an RDR1 cutscene character's face moves (.wedt). Its animations don't turn the bones of a face. They hold some
/// eighty controls instead, such as how open the mouth is and where the eyes look, and each face has a file of its own
/// that says what every one of them does to its bones, as no two faces are the same shape.
/// </summary>
internal sealed class FaceControls
{
	/// <summary>A push of so much, taken up in proportion as a control goes from one value to another.</summary>
	/// <param name="Rest">How much of it there is with the control at zero, for each axis.</param>
	/// <param name="Rate">How much that changes with the control. It stays within none of it and all of it.</param>
	/// <param name="Control">Which one, or minus one if it's always there.</param>
	/// <param name="Part">Which of the control's numbers. Some have two, across and up.</param>
	readonly record struct Push( RVec3 Amount, RVec3 Rest, RVec3 Rate, int Control, int Part )
	{
		public RVec3 At( float value ) => new( Amount.X * Taken( Rest.X, Rate.X, value ), Amount.Y * Taken( Rest.Y, Rate.Y, value ), Amount.Z * Taken( Rest.Z, Rate.Z, value ) );
		static float Taken( float rest, float rate, float value ) => Math.Clamp( rest + rate * value, 0f, 1f );
	}

	/// <summary>What moves or turns one bone.</summary>
	sealed class Movement
	{
		public ushort Bone;
		public bool Turns;
		public Push[] Pushes;
		/// <summary>What the pushes come to with every control at zero, which is how the skeleton has it already.</summary>
		public RVec3 Still, Now;

		public RVec3 Sum( RVec3[] values )
		{
			var sum = RVec3.Zero;
			foreach ( var push in Pushes )
			{
				var value = push.Control < 0 ? RVec3.Zero : values[push.Control];
				sum += push.At( push.Part switch { 0 => value.X, 1 => value.Y, _ => value.Z } );
			}
			return sum;
		}
	}

	const int List = 0x10, Output = 4, Change = 0xD, Sum = 0x15;
	const int PushSize = 64, Most = 4096;

	readonly (byte Track, ushort Id)[] controls;
	readonly RVec3[] values;
	readonly Dictionary<(ushort Bone, bool Turns), Movement> movements;

	/// <summary>How many bones it moves.</summary>
	public int Bones => movements.Keys.Select( x => x.Bone ).Distinct().Count();
	public int Controls => controls.Length;

	FaceControls( List<Movement> found, List<(byte, ushort)> controls )
	{
		(this.controls, values) = ([.. controls], new RVec3[controls.Count]);
		movements = found.GroupBy( x => (x.Bone, x.Turns) ).ToDictionary( x => x.Key, x => x.First() );
		foreach ( var movement in movements.Values ) movement.Still = movement.Now = movement.Sum( values );
	}

	/// <summary>Null if there's nothing in it that takes the controls, which is so for everyone who's never in a cutscene.</summary>
	public static FaceControls Read( RageResource r )
	{
		var (found, controls) = (new List<Movement>(), new List<(byte, ushort)>());
		foreach ( var set in Pointers( r, r.Root + 0x18, "face sets" ) )
			foreach ( var group in Pointers( r, set + 8, "face groups" ) ) Collect( r, r.U32( group + 4 ), found, controls, 0 );
		return controls.Count == 0 ? null : new( found, controls );
	}

	static uint[] Pointers( RageResource r, uint header, string what ) => r.Items32( r.U32( header ), Math.Min( (int)r.U16( header + 4 ), Most ), what );

	static void Collect( RageResource r, uint p, List<Movement> found, List<(byte, ushort)> controls, int depth )
	{
		var kind = r.U16( p + 4 );
		if ( kind == List && depth < 2 ) foreach ( var inner in Pointers( r, p + 8, "face outputs" ) ) Collect( r, inner, found, controls, depth + 1 );
		if ( kind != Output || found.Count >= Most ) return;
		var turns = r.U8( p + 8 ) == 1;
		var from = r.U32( p + 12 );
		// Turns are worked out as angles and then changed into a rotation
		if ( r.U16( from + 4 ) == Change ) from = r.U32( from + 8 );
		if ( r.U16( from + 4 ) != Sum ) return;
		var (at, count) = (r.U32( from + 8 ), Math.Min( (int)r.U16( from + 12 ), Most ));
		var pushes = new Push[count];
		for ( var i = 0; i < count; i++, at += PushSize )
		{
			var named = r.U32( at + 56, "face control" );
			var (track, id) = ((byte)(named >> 16), (ushort)named);
			var control = -1;
			if ( track is TrackId.FaceShape or TrackId.FaceMove && (control = controls.IndexOf( (track, id) )) < 0 )
			{
				control = controls.Count;
				controls.Add( (track, id) );
			}
			pushes[i] = new( r.Vec3( at, "face push" ), r.Vec3( at + 16 ), r.Vec3( at + 32 ), control, control < 0 ? 0 : r.I32( at + 52 ) );
			if ( !pushes[i].Amount.IsFinite || !pushes[i].Rest.IsFinite || !pushes[i].Rate.IsFinite ) throw new RageFormatException( "face has a movement that isn't a number" );
		}
		found.Add( new Movement { Bone = r.U16( p + 10 ), Turns = turns, Pushes = pushes } );
	}

	/// <summary>Works out the whole face. False if this animation leaves it alone.</summary>
	public bool Work( RageClip clip, float time )
	{
		var any = false;
		for ( var i = 0; i < controls.Length; i++ )
		{
			var value = clip?.Position( controls[i].Track, controls[i].Id, time );
			any |= value is not null;
			values[i] = value is { IsFinite: true } known ? known : RVec3.Zero;
		}
		if ( any ) foreach ( var movement in movements.Values ) movement.Now = movement.Sum( values );
		return any;
	}

	/// <summary>Where <see cref="Work"/> left a bone, from its parent, or null for one it doesn't move.</summary>
	/// <param name="still">Where that is with the face at rest.</param>
	public RVec3? Position( ushort bone, RVec3 still ) => movements.TryGetValue( (bone, false), out var movement ) ? still + (movement.Now - movement.Still) : null;

	/// <inheritdoc cref="Position"/>
	public RQuat? Rotation( ushort bone, RQuat still ) => movements.TryGetValue( (bone, true), out var movement ) ? (still * Turn( movement.Still ).Inverse() * Turn( movement.Now )).Normalized() : null;

	/// <summary>Angles about X, then Y, then Z.</summary>
	static RQuat Turn( RVec3 angles )
	{
		var (x, y, z) = (angles.X / 2, angles.Y / 2, angles.Z / 2);
		return new RQuat( 0, 0, MathF.Sin( z ), MathF.Cos( z ) ) * new RQuat( 0, MathF.Sin( y ), 0, MathF.Cos( y ) ) * new RQuat( MathF.Sin( x ), 0, 0, MathF.Cos( x ) );
	}
}
