using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;

namespace RageMounts.Core.Animation;

/// <summary>
/// What GTA V works out about a body after it's been posed (.yed): how the twist of a hand goes up the arm, and the whole of
/// a face, from a hundred controls that its animations have instead of bones. Each piece of what somebody has on brings a
/// small program for it, that takes numbers off a stack and puts them back.
/// </summary>
internal sealed class Expressions7 : IExpressions
{
	const int Most = 65536, Deepest = 256;
	const int End = 0, Pop = 1, Again = 2, Nought = 3, One = 4, Number = 5, Get = 6, GetPart = 7, GetChange = 8, GetChangePart = 9, Numbers = 11, Spring = 14, Abs = 15, Minus = 16, Over = 17, Root = 18, Minus3 = 27, Square = 28,
		ToRadians = 29, ToDegrees = 30, Within = 31, Has = 32, FromAngles = 33, ToAngles = 34, Unknown = 35, Set = 38, SetPart = 39, SetChange = 40, SetChangePart = 41, SetWhole = 42, Jump = 43, JumpUnless = 44, JumpIf = 45, Plus = 46, Take = 47, Times = 48,
		Least = 49, Greatest = 50, Turn = 51, More = 53, Less = 54, NotLess = 55, NotMore = 56, Clamp = 57, Between = 58, TimesAdd = 59, Slerp = 60, Join = 61, LookAt = 62, Time = 63, Move = 64, GetNamed = 66, SetNamed = 67, SumOf = 68, TurnOf = 69, Step = 70, Same = 72, Differs = 73;

	/// <summary>One step of a program. What the numbers are depends on what it does.</summary>
	/// <param name="A">Which value it's about, how far to jump, or which of the sums it is.</param>
	/// <param name="Part">Which of the value's numbers.</param>
	readonly record struct Order( byte Does, int A, byte Part, RVec4 Value );

	/// <summary>
	/// A sum of controls, each of which counts for so much along every axis. How much can change at certain points, as a mouth
	/// that opens past a smile.
	/// </summary>
	sealed class Mix
	{
		public (int Value, int Part)[] From;
		/// <summary>For every control and each stretch of it: what to multiply it by and what to add, and up to where that's so.</summary>
		public (RVec3 Rate, RVec3 Extra, RVec3 Until)[][] Stretches;
	}

	readonly List<Order[]> programs = [];
	readonly List<Mix> mixes = [];
	/// <summary>Everything a program reads or sets: a control, or where a bone is or how it's turned.</summary>
	readonly List<(ushort Bone, byte Track, bool Turns)> about = [];
	readonly HashSet<int> made = [];
	RVec4[] values, rest;
	int[] bones;
	RageSkeleton whose;
	readonly RVec4[] stack = new RVec4[Deepest];
	readonly Dictionary<int, RVec4> named = [];

	/// <summary>How many places it moves or turns.</summary>
	public int Moves => made.Count;

	/// <param name="pieces">The names of what's worn, as "head_000_r". Something without a program of its own uses the first there is for the same slot.</param>
	/// <returns>Null if there's nothing in it for any of them.</returns>
	public static Expressions7 Read( RageResource r, IEnumerable<string> pieces )
	{
		var programs = new Dictionary<string, uint>( StringComparer.OrdinalIgnoreCase );
		foreach ( var p in r.Array64( r.Root + 0x30, "expressions" ) )
			if ( p != 0 && r.String( r.U32( p + 0x60, "expression name" ) ) is { } name ) programs.TryAdd( System.IO.Path.GetFileNameWithoutExtension( name[(name.LastIndexOfAny( ['/', ':'] ) + 1)..] ), p );
		var result = new Expressions7();
		var used = new HashSet<uint>();
		foreach ( var piece in pieces )
		{
			var slot = piece.Split( '_' )[0];
			var found = programs.TryGetValue( piece, out var own ) ? own : programs.Where( x => x.Key.StartsWith( slot + "_", StringComparison.OrdinalIgnoreCase ) ).OrderBy( x => x.Key, StringComparer.OrdinalIgnoreCase ).Select( x => x.Value ).FirstOrDefault();
			if ( found != 0 && used.Add( found ) ) result.Add( r, found );
		}
		// The whole body's, for those who aren't made of pieces
		if ( used.Count == 0 ) foreach ( var p in programs.Values ) result.Add( r, p );
		if ( result.made.Count == 0 ) return null;
		result.values = new RVec4[result.about.Count];
		result.rest = new RVec4[result.about.Count];
		return result;
	}

	int About( ushort bone, byte track, bool turns )
	{
		var at = about.IndexOf( (bone, track, turns) );
		if ( at >= 0 ) return at;
		about.Add( (bone, track, turns) );
		return about.Count - 1;
	}

	void Add( RageResource r, uint p )
	{
		if ( r.U16( p + 0x38 ) == 0 || r.U16( p + 0x28 ) == 0 ) return;
		var tracks = r.Items32( r.U32( p + 0x30 ), r.U16( p + 0x38 ), "expression tracks" ).Select( x => About( (ushort)x, (byte)(x >> 16), (x >> 24 & 0x7F) == 1 ) ).ToArray();
		foreach ( var stream in r.Array64( p + 0x20, "expression programs" ) )
		{
			if ( stream == 0 ) continue;
			uint wide = stream + 16, narrow = wide + r.U32( stream + 4 ), steps = narrow + r.U32( stream + 8 );
			var count = (int)r.U16( stream + 12 );
			var orders = new Order[count];
			var fine = true;
			for ( var i = 0; i < count && fine; i++ )
			{
				var does = r.U8( steps + (uint)i, "expression step" );
				var order = new Order( does, 0, 0, default );
				switch ( does )
				{
					case Number: { var v = r.F32( narrow ); order = order with { Value = new( v, v, v, v ) }; narrow += 4; break; }
					case Numbers: order = order with { Value = r.Vec4( wide ) }; wide += 16; break;
					case Get or GetPart or GetChange or GetChangePart or 10 or Has or Unknown or Set or SetPart or SetChange or SetChangePart or SetWhole:
						order = order with { A = About( r.U16( narrow + 2 ), r.U8( narrow + 4 ), r.U8( narrow + 5 ) == 1 ), Part = Math.Min( r.U8( narrow + 6 ), (byte)3 ) };
						if ( does is Set or SetPart or SetChange or SetChangePart ) made.Add( order.A );
						narrow += 8;
						break;
					// Counted from the next one
					case Jump or JumpUnless or JumpIf: order = order with { A = i + 1 + (int)Math.Min( r.U32( narrow + 8 ), Most ) }; narrow += 12; break;
					case GetNamed or SetNamed: order = order with { A = (int)r.U32( narrow ) }; narrow += 8; break;
					case SumOf or TurnOf:
						order = order with { A = mixes.Count };
						mixes.Add( ReadMix( r, wide, tracks ) );
						wide += r.U32( wide );
						break;
					// Things that swing, and eyes that follow something. Neither is needed to stand still.
					case Spring: wide += 176; break;
					case LookAt: wide += 32; fine = false; break;
				}
				orders[i] = order;
			}
			if ( fine ) programs.Add( orders );
		}
	}

	static Mix ReadMix( RageResource r, uint p, int[] tracks )
	{
		uint count = r.U32( p + 4, "expression mix" ), stretches = r.U32( p + 8, "expression mix" );
		if ( count > Most || stretches is 0 or > 16 ) throw new RageFormatException( "expression has a sum that can't be" );
		var mix = new Mix { From = new (int, int)[count], Stretches = new (RVec3, RVec3, RVec3)[count][] };
		// Four at a time, with everything of the same kind for those four together
		uint numbers = p + 16 + count * 4, each = 6 + (stretches - 1) * 9;
		for ( uint i = 0; i < count; i++ )
		{
			int track = r.U16( p + 16 + i * 4 ), part = r.U16( p + 18 + i * 4 ) / 4;
			mix.From[i] = (track < tracks.Length ? tracks[track] : 0, Math.Min( part, 3 ));
			var at = numbers + i / 4 * each * 16 + i % 4 * 4;
			RVec3 Row( uint row ) => new( r.F32( at + row * 16 ), r.F32( at + (row + 1) * 16 ), r.F32( at + (row + 2) * 16 ) );
			var own = mix.Stretches[i] = new (RVec3, RVec3, RVec3)[stretches];
			var last = new RVec3( float.MaxValue, float.MaxValue, float.MaxValue );
			for ( uint s = 0; s < stretches; s++ )
			{
				var row = s == 0 ? 0 : 6 + (s - 1) * 9 + 3;
				own[s] = (Row( row ), Row( row + 3 ), s + 1 < stretches ? Row( 6 + s * 9 ) : last);
			}
		}
		return mix;
	}

	/// <summary>Has it work on somebody's bones from now on.</summary>
	void Meet( RageSkeleton skeleton )
	{
		whose = skeleton;
		bones = [.. about.Select( x => x.Track <= 2 ? skeleton.IndexOfId( x.Bone ) : -1 )];
		for ( var i = 0; i < rest.Length; i++ )
		{
			var bone = bones[i] < 0 ? null : skeleton.Bones[bones[i]];
			rest[i] = about[i].Turns ? bone is null ? new( 0, 0, 0, 1 ) : new( bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W )
				: about[i].Track == 0 && bone is not null ? new( bone.Position.X, bone.Position.Y, bone.Position.Z, 0 ) : about[i].Track == 2 ? new( 1, 1, 1, 0 ) : default;
		}
	}

	/// <summary>Finishes a pose.</summary>
	/// <param name="clip">Where the controls of the face are, or null to have it at rest.</param>
	/// <param name="local">Each bone from the one it hangs from, which is changed.</param>
	/// <param name="face">Whether to do the face too, which takes much longer than the rest.</param>
	public void Work( RageSkeleton skeleton, RageClip clip, float time, (RVec3 Position, RQuat Rotation)[] local, bool face = true, RageClip controls = null )
	{
		clip = controls ?? clip;
		if ( whose != skeleton ) Meet( skeleton );
		for ( var i = 0; i < values.Length; i++ )
		{
			var (bone, track, turns) = about[i];
			if ( bones[i] >= 0 && track <= 1 )
			{
				var (at, turn) = local[bones[i]];
				values[i] = turns ? new( turn.X, turn.Y, turn.Z, turn.W ) : new( at.X, at.Y, at.Z, 0 );
			}
			else if ( !face || clip is null ) values[i] = rest[i];
			else if ( turns ) values[i] = clip.Rotation( track, bone, time ) is { } q ? new( q.X, q.Y, q.Z, q.W ) : rest[i];
			else values[i] = clip.Position( track, bone, time ) is { IsFinite: true } v ? new( v.X, v.Y, v.Z, 0 ) : rest[i];
		}
		foreach ( var program in programs ) if ( face || program.Length < 128 ) Run( program );
		foreach ( var i in made )
		{
			if ( bones[i] < 0 || about[i].Track > 1 ) continue;
			ref var to = ref local[bones[i]];
			var v = values[i];
			if ( !float.IsFinite( v.X + v.Y + v.Z + v.W ) ) continue;
			if ( about[i].Turns ) to.Rotation = new RQuat( v.X, v.Y, v.Z, v.W ).Normalized(); else to.Position = v.Xyz;
		}
	}

	void Run( Order[] program )
	{
		var top = 0;
		void Push( RVec4 v ) { if ( top < stack.Length ) stack[top++] = v; }
		void All( float v ) => Push( new( v, v, v, v ) );
		RVec4 Off() => top > 0 ? stack[--top] : default;
		for ( var i = 0; i < program.Length; i++ )
		{
			var o = program[i];
			switch ( o.Does )
			{
				case End: return;
				case Pop: Off(); break;
				case Again: { var v = Off(); Push( v ); Push( v ); break; }
				case Nought or Time or Step: All( 0 ); break;
				case One: All( 1 ); break;
				case Number or Numbers: Push( o.Value ); break;
				case Get: Push( values[o.A] ); break;
				case GetPart: All( Of( About( o.A, values[o.A] ), o.Part ) ); break;
				case GetChange: Push( Change( o.A ) ); break;
				case GetChangePart: All( Of( About( o.A, Change( o.A ) ), o.Part ) ); break;
				case Has: All( bones[o.A] >= 0 ? 1 : 0 ); break;
				case Set: values[o.A] = Off(); break;
				case SetPart: values[o.A] = With( o.A, values[o.A], o.Part, Off().X ); break;
				case SetChange: { var v = Off(); values[o.A] = about[o.A].Turns ? Q( Quat( rest[o.A] ) * Quat( v ) ) : rest[o.A] + v; break; }
				case SetChangePart: { var v = With( o.A, Change( o.A ), o.Part, Off().X ); values[o.A] = about[o.A].Turns ? Q( Quat( rest[o.A] ) * Quat( v ) ) : rest[o.A] + v; break; }
				case Jump: i = o.A - 1; break;
				case JumpUnless: if ( top > 0 && stack[top - 1].X == 0 ) i = o.A - 1; break;
				case JumpIf: if ( top > 0 && stack[top - 1].X != 0 ) i = o.A - 1; break;
				case Abs: Push( Each( Off(), MathF.Abs ) ); break;
				case Minus or Minus3: Push( Off() * -1 ); break;
				case Over: Push( Each( Off(), x => x == 0 ? 0 : 1 / x ) ); break;
				case Root: Push( Each( Off(), x => MathF.Sqrt( MathF.Max( 0, x ) ) ) ); break;
				case Square: Push( Each( Off(), x => x * x ) ); break;
				case ToRadians: Push( Off() * (MathF.PI / 180) ); break;
				case ToDegrees: Push( Off() * (180 / MathF.PI) ); break;
				case Within: Push( Each( Off(), x => Math.Clamp( x, 0, 1 ) ) ); break;
				case FromAngles: Push( Q( FromAnglesOf( Off().Xyz ) ) ); break;
				case ToAngles: { var v = AnglesOf( Quat( Off() ) ); Push( new( v.X, v.Y, v.Z, 0 ) ); break; }
				case Plus: { var b = Off(); Push( Off() + b ); break; }
				case Take: { var b = Off(); Push( Off() + b * -1 ); break; }
				case Times: { var b = Off(); Push( Both( Off(), b, ( x, y ) => x * y ) ); break; }
				case Least: { var b = Off(); Push( Both( Off(), b, MathF.Min ) ); break; }
				case Greatest: { var b = Off(); Push( Both( Off(), b, MathF.Max ) ); break; }
				case Turn: { var b = Off(); Push( Q( Quat( Off() ) * Quat( b ) ) ); break; }
				case More: { var b = Off(); Push( Both( Off(), b, ( x, y ) => x > y ? 1 : 0 ) ); break; }
				case Less: { var b = Off(); Push( Both( Off(), b, ( x, y ) => x < y ? 1 : 0 ) ); break; }
				case NotLess: { var b = Off(); Push( Both( Off(), b, ( x, y ) => x >= y ? 1 : 0 ) ); break; }
				case NotMore: { var b = Off(); Push( Both( Off(), b, ( x, y ) => x <= y ? 1 : 0 ) ); break; }
				case Same: { var b = Off(); Push( Both( Off(), b, ( x, y ) => x == y ? 1 : 0 ) ); break; }
				case Differs: { var b = Off(); Push( Both( Off(), b, ( x, y ) => x != y ? 1 : 0 ) ); break; }
				case Clamp: { RVec4 most = Off(), least = Off(); Push( Both( Both( Off(), least, MathF.Max ), most, MathF.Min ) ); break; }
				case Between: { RVec4 share = Off(), b = Off(), a = Off(); Push( a + Both( b + a * -1, share, ( x, y ) => x * y ) ); break; }
				case TimesAdd: { RVec4 c = Off(), b = Off(), a = Off(); Push( Both( a, b, ( x, y ) => x * y ) + c ); break; }
				case Slerp: { RVec4 share = Off(), b = Off(), a = Off(); Push( Q( RQuat.Blend( Quat( a ), Quat( b ), Math.Clamp( share.X, 0, 1 ) ) ) ); break; }
				case Join: { float z = Off().X, y = Off().X, x = Off().X; Push( new( x, y, z, 0 ) ); break; }
				case GetNamed: Push( named.GetValueOrDefault( o.A ) ); break;
				case SetNamed: named[o.A] = Off(); break;
				case SumOf: { var v = Sum( mixes[o.A] ); Push( new( v.X, v.Y, v.Z, 0 ) ); break; }
				case TurnOf: Push( Q( FromAnglesOf( Sum( mixes[o.A] ) ) ) ); break;
				// Whatever this is, it isn't known what it would leave behind
				default: return;
			}
		}
	}

	RVec3 Sum( Mix mix )
	{
		float x = 0, y = 0, z = 0;
		for ( var i = 0; i < mix.From.Length; i++ )
		{
			var (from, part) = mix.From[i];
			var value = Of( About( from, values[from] ), part );
			var stretches = mix.Stretches[i];
			int a = 0, b = 0, c = 0;
			while ( value > stretches[a].Until.X && a < stretches.Length - 1 ) a++;
			while ( value > stretches[b].Until.Y && b < stretches.Length - 1 ) b++;
			while ( value > stretches[c].Until.Z && c < stretches.Length - 1 ) c++;
			x += value * stretches[a].Rate.X + stretches[a].Extra.X;
			y += value * stretches[b].Rate.Y + stretches[b].Extra.Y;
			z += value * stretches[c].Rate.Z + stretches[c].Extra.Z;
		}
		return new( x, y, z );
	}

	/// <summary>How far something is from where it is at rest.</summary>
	RVec4 Change( int which ) => about[which].Turns ? Q( Quat( rest[which] ).Inverse() * Quat( values[which] ) ) : values[which] + rest[which] * -1;
	/// <summary>A turn's parts are its angles.</summary>
	RVec4 About( int which, RVec4 value ) { if ( !about[which].Turns ) return value; var v = AnglesOf( Quat( value ) ); return new( v.X, v.Y, v.Z, 0 ); }
	RVec4 With( int which, RVec4 value, int part, float number )
	{
		var v = About( which, value );
		v = part switch { 0 => v with { X = number }, 1 => v with { Y = number }, 2 => v with { Z = number }, _ => v with { W = number } };
		return about[which].Turns ? Q( FromAnglesOf( v.Xyz ) ) : v;
	}

	static float Of( RVec4 v, int part ) => part switch { 0 => v.X, 1 => v.Y, 2 => v.Z, _ => v.W };
	static RVec4 Each( RVec4 v, Func<float, float> what ) => new( what( v.X ), what( v.Y ), what( v.Z ), what( v.W ) );
	static RVec4 Both( RVec4 a, RVec4 b, Func<float, float, float> what ) => new( what( a.X, b.X ), what( a.Y, b.Y ), what( a.Z, b.Z ), what( a.W, b.W ) );
	static RQuat Quat( RVec4 v ) => new RQuat( v.X, v.Y, v.Z, v.W ).Normalized();
	static RVec4 Q( RQuat q ) => new( q.X, q.Y, q.Z, q.W );

	/// <summary>A turn about X, then Y, then Z, by angles in radians.</summary>
	internal static RQuat FromAnglesOf( RVec3 v )
	{
		var (sx, cx) = MathF.SinCos( v.X / 2 );
		var (sy, cy) = MathF.SinCos( v.Y / 2 );
		var (sz, cz) = MathF.SinCos( v.Z / 2 );
		return new RQuat( 0, 0, sz, cz ) * new RQuat( 0, sy, 0, cy ) * new RQuat( sx, 0, 0, cx );
	}

	internal static RVec3 AnglesOf( RQuat q ) => new(
		MathF.Atan2( 2 * (q.W * q.X + q.Y * q.Z), 1 - 2 * (q.X * q.X + q.Y * q.Y) ),
		MathF.Asin( Math.Clamp( 2 * (q.W * q.Y - q.Z * q.X), -1, 1 ) ),
		MathF.Atan2( 2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.Y * q.Y + q.Z * q.Z) ) );
}
