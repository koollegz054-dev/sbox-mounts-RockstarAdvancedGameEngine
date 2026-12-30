using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;

namespace RageMounts.Core.Animation;

/// <summary>Whatever a game works out about a body after it's been posed.</summary>
internal interface IExpressions
{
	/// <summary>Finishes a pose.</summary>
	/// <param name="clip">Where the controls of the face are, or null to have it at rest.</param>
	/// <param name="local">Each bone from the one it hangs from, which is changed.</param>
	/// <param name="face">Whether to do the face too, which takes much longer than the rest.</param>
	/// <param name="controls">Another clip that the face's controls are in, if it's not the same one.</param>
	void Work( RageSkeleton skeleton, RageClip clip, float time, (RVec3 Position, RQuat Rotation)[] local, bool face = true, RageClip controls = null );
}

/// <summary>
/// What Red Dead Redemption 2 works out about a body (.yed). The programs are GTA V's with more they can do, and there are many more
/// of them. A hat brings numbers for how far down it goes and how it's tilted, and one of these puts it there and presses the hair
/// under it. Everybody who's nobody in particular has one of a few heads, and a face of their own from forty numbers that
/// another of these makes it out of.
/// </summary>
internal sealed class Expressions8 : IExpressions
{
	const int Most = 65536, Deepest = 256;
	/// <summary>What a program is told about somebody: what they have on says some of it and their outfit the rest.</summary>
	public const byte OfPieces = 33, OfOutfit = 64;

	/// <summary>One step of a program. What the numbers are depends on what it does.</summary>
	readonly record struct Order( byte Does, int A, byte Part, V4 Value );

	/// <summary>Four numbers. One that isn't known is not a number, and neither is anything made from it, so it never moves anything.</summary>
	readonly record struct V4( float X, float Y, float Z, float W )
	{
		public static readonly V4 Unknown = new( float.NaN, float.NaN, float.NaN, float.NaN );
		public static V4 All( float v ) => new( v, v, v, v );
		public static V4 Of( RVec3 v ) => new( v.X, v.Y, v.Z, 0 );
		public static V4 Of( RQuat q ) => new( q.X, q.Y, q.Z, q.W );
		public RVec3 Xyz => new( X, Y, Z );
		/// <summary>As a turn. One that isn't known stays that way, and doesn't become none at all.</summary>
		public RQuat Turn
		{
			get
			{
				var length = MathF.Sqrt( X * X + Y * Y + Z * Z + W * W );
				return length > 1e-6f || float.IsNaN( length ) ? new( X / length, Y / length, Z / length, W / length ) : RQuat.Identity;
			}
		}
		public static V4 operator +( V4 a, V4 b ) => new( a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W );
		public static V4 operator -( V4 a, V4 b ) => new( a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W );
		public static V4 operator *( V4 a, V4 b ) => new( a.X * b.X, a.Y * b.Y, a.Z * b.Z, a.W * b.W );
		public static V4 operator *( V4 a, float b ) => new( a.X * b, a.Y * b, a.Z * b, a.W * b );
	}

	/// <summary>A sum of slots, four at a time, each of which counts for so much along every axis.</summary>
	/// <param name="Weights">For every four: how much each adds to X, then to Y and to Z.</param>
	sealed record Sum( RVec3 Start, int[] Slots, float[] Weights );

	/// <summary>One of them, with what it sets and how many sums there are in it.</summary>
	sealed class Program
	{
		public uint Name;
		public Order[] Orders;
		public int Sums;
		public int[] Makes;
		/// <summary>The names it leaves something under for others, and those it looks at.</summary>
		public HashSet<int> Leaves = [], Looks = [];
		/// <summary>Everything it has to do with.</summary>
		public int[] Uses = [];
		/// <summary>Which of what it sets there is on whoever this is, and whether it's any use for them.</summary>
		public int[] Sets;
		public bool Runs;
	}
	readonly List<Program> programs = [];
	readonly List<Sum> sums = [];
	/// <summary>Everything a program reads or sets: a control, or where a bone is, how it's turned or how big it is.</summary>
	readonly List<(ushort Bone, byte Track, bool Turns)> about = [];
	readonly Dictionary<(ushort, byte, bool), int> places = [];
	/// <summary>What pieces and outfits say, by which of the two and the number it goes by.</summary>
	readonly Dictionary<(byte From, ushort Which), float> told = [];
	readonly Dictionary<int, V4> named = [];
	readonly V4[] stack = new V4[Deepest], slots = new V4[1024];
	V4[] values, rest;
	int[] bones;
	/// <summary>
	/// Bones that only the programs go by. Somebody can have so many bones that there isn't room for those that nothing hangs from,
	/// and among them is what the eyes follow. They come after everybody else's.
	/// </summary>
	RageBone[] spare = [];
	int[] above;
	/// <summary>Which of those a clip can move.</summary>
	bool[] needed = [];
	RageSkeleton whole;
	/// <summary>Where bones are among all of the others, as far as that has been worked out since any of them last moved.</summary>
	(RVec3 Position, RQuat Rotation)[] standing;
	int[] stood;
	int moment;
	/// <summary>Whether what never changes is done with. See <see cref="From"/>.</summary>
	bool settled;
	RageSkeleton whose;
	(RVec3 Position, RQuat Rotation)[] local;
	/// <summary>How everything was before clothes and hats were put where they belong, by a bone's number.</summary>
	Dictionary<ushort, RageBone> before;

	/// <summary>Those that have a hat sit right, with the hair under it. Nothing of that changes once it does.</summary>
	static readonly HashSet<uint> still = [.. new[] { "HairProjection", "PlayerExcludedHairProjection", "HairScale", "MaskFitting", "BrimDeformer", "BrimDeformerNoCollar", "Hat_GenderAdjustment_Male", "Hat_GenderAdjustment_Female" }.Select( RageHash.Of )];

	/// <summary>How many there are.</summary>
	public int Count => programs.Count;

	/// <summary>Tells it something about somebody.</summary>
	public void Tell( byte from, ushort which, float value ) => told[(from, which)] = value;
	/// <summary>The same for what a program has under a name. It has a usual value for each, which this is instead of.</summary>
	public void Tell( uint name, float value )
	{
		(fixedOnes ??= []).Add( (int)name );
		named[(int)name] = V4.All( value );
	}
	HashSet<int> fixedOnes;

	int About( ushort bone, byte track, bool turns )
	{
		if ( places.TryGetValue( (bone, track, turns), out var at ) ) return at;
		about.Add( (bone, track, turns) );
		return places[(bone, track, turns)] = about.Count - 1;
	}

	/// <summary>Adds some of the programs in a file.</summary>
	/// <param name="wanted">Their names' hashes, in the order they should run in.</param>
	public void Add( RageResource r, IReadOnlyList<uint> wanted )
	{
		var found = new Dictionary<uint, uint>();
		uint buckets = r.U32( r.Root + 0x48, "expressions" ), count = r.U32( r.Root + 0x50, "expressions" );
		for ( uint i = 0; buckets != 0 && i < Math.Min( count, Most ); i++ )
			for ( var node = r.U32( buckets + i * 8, "expression" ); node != 0 && found.Count < Most; node = r.U32( node + 16, "expression" ) ) found.TryAdd( r.U32( node, "expression" ), r.U32( node + 8, "expression" ) );
		foreach ( var name in wanted )
			if ( found.TryGetValue( name, out var p ) && p != 0 && !programs.Exists( x => x.Name == name ) ) Add( r, name, p );
	}

	void Add( RageResource r, uint name, uint p )
	{
		if ( r.U16( p + 0x38 ) == 0 ) return;
		var tracks = r.U16( p + 0x48 ) == 0 ? [] : r.Items32( r.U32( p + 0x40 ), r.U16( p + 0x48 ), "expression tracks" ).Select( x => About( (ushort)x, (byte)(x >> 16), (x >> 24 & 0x7F) == 1 ) ).ToArray();
		foreach ( var stream in r.Array64( p + 0x30, "expression programs" ) )
		{
			if ( stream == 0 ) continue;
			uint wide = stream + 16, narrow = wide + r.U32( stream + 4 ), steps = narrow + r.U32( stream + 8 );
			var count = (int)r.U16( stream + 12 );
			var orders = new Order[count];
			var own = 0;
			var made = new HashSet<int>();
			HashSet<int> leaves = [], looks = [], uses = [.. tracks];
			for ( var i = 0; i < count; i++ )
			{
				var does = r.U8( steps + (uint)i, "expression step" );
				var order = new Order( does, 0, 0, default );
				switch ( does )
				{
					case 5: order = order with { Value = V4.All( r.F32( narrow ) ) }; narrow += 4; break;
					case 82: order = order with { A = (int)Math.Min( r.U32( narrow ), (uint)slots.Length - 1 ) }; narrow += 4; break;
					case 89 or 90: narrow += 4; break;
					case 11: { var v = r.Vec4( wide ); order = order with { Value = new( v.X, v.Y, v.Z, v.W ) }; wide += 16; break; }
					// Where something that swings is, and how it's turned. Without that it simply stays where it is.
					case 96 or 97: order = order with { A = About( r.U16( narrow ), (byte)(does - 96), does == 97 ) }; narrow += 12; break;
					case >= 6 and <= 10 or 32 or 35 or 36 or >= 38 and <= 42:
						order = order with { A = About( r.U16( narrow + 2 ), r.U8( narrow + 4 ), r.U8( narrow + 5 ) == 1 ), Part = Math.Min( r.U8( narrow + 6 ), (byte)3 ) };
						if ( does is >= 38 and <= 42 && about[order.A].Track <= 2 ) made.Add( order.A );
						narrow += 8;
						break;
					// Counted from the next one
					case 43 or 44 or 45 or 112: order = order with { A = i + 1 + (int)Math.Min( r.U32( narrow + 8 ), Most ) }; narrow += 12; break;
					case 66 or 67 or 103 or 109: order = order with { A = (int)r.U32( narrow ) }; (does is 66 or 103 ? looks : leaves).Add( order.A ); narrow += 8; break;
					// Two bones, by where they are in its own list. After 87 they are how far apart, and otherwise the first follows the second
					case 87 or 113 or 114:
					{
						int One( uint at ) => r.U16( at ) is var x && x < tracks.Length ? tracks[x] : -1;
						order = order with { A = One( narrow ) + 1 | One( narrow + 2 ) + 1 << 16 };
						narrow += 8;
						break;
					}
					case 69: narrow += 8; break;
					case 94: narrow += 12; break;
					case 80: order = order with { A = sums.Count }; sums.Add( ReadSum( r, wide ) ); wide += r.U32( wide ); own++; break;
					// A turn, and then three axes by number
					case 92:
						order = order with { Value = new( r.F32( wide ), r.F32( wide + 4 ), r.F32( wide + 8 ), r.F32( wide + 12 ) ), A = r.U8( wide + 16 ) | r.U8( wide + 20 ) << 8 | r.U8( wide + 24 ) << 16 };
						wide += 32;
						break;
					case 98 or 99 or 110: wide += 80; break;
				}
				orders[i] = order;
				if ( does is >= 6 and <= 10 or >= 38 and <= 42 or 96 or 97 ) uses.Add( order.A );
			}
			// One that uses something that's not even known in length can't be trusted at all
			if ( narrow == steps && wide == stream + 16 + r.U32( stream + 4 ) ) programs.Add( new() { Name = name, Orders = orders, Sums = own, Makes = [.. made], Uses = [.. uses], Leaves = leaves, Looks = looks } );
		}
		whose = null;
	}

	static Sum ReadSum( RageResource r, uint p )
	{
		uint size = r.U32( p, "expression sum" ), fours = r.U32( p + 4, "expression sum" );
		if ( fours > 1024 || size != 32 + fours * 48 + (fours * 8 + 15 & ~15u) ) throw new RageFormatException( "expression has a sum that can't be" );
		var slots = new int[fours * 4];
		var weights = new float[fours * 12];
		for ( uint i = 0; i < weights.Length; i++ ) weights[i] = r.F32( p + 32 + i * 4 );
		for ( uint i = 0; i < slots.Length; i++ ) slots[i] = r.U16( p + 32 + fours * 48 + i * 2 );
		return new( r.Vec3( p + 16 ), slots, weights );
	}

	/// <summary>Has it go by how somebody was modelled, for after their bones have been moved to where they belong.</summary>
	public void From( RageSkeleton modelled ) => (before, whose, settled) = (modelled.Bones.GroupBy( x => x.Id ).ToDictionary( x => x.Key, x => x.First() ), null, false);
	/// <summary>Has it leave out from now on whatever only depends on what somebody wears.</summary>
	/// <param name="whole">All of their bones, before some are left out.</param>
	public void Settle( RageSkeleton whole ) => (settled, whose, this.whole) = (true, null, whole);

	/// <summary>Has it work on somebody's bones from now on.</summary>
	void Meet( RageSkeleton skeleton )
	{
		whose = skeleton;
		var ids = new Dictionary<ushort, int>();
		for ( var i = 0; i < skeleton.Bones.Length; i++ ) ids.TryAdd( skeleton.Bones[i].Id, i );
		var count = skeleton.Bones.Length;
		var more = new List<RageBone>();
		var hangs = skeleton.Bones.Select( x => x.Parent ).ToList();
		if ( whole is not null )
		{
			var among = new Dictionary<ushort, int>();
			for ( var i = 0; i < whole.Bones.Length; i++ ) among.TryAdd( whole.Bones[i].Id, i );
			int Take( int which )
			{
				if ( which < 0 ) return -1;
				var bone = whole.Bones[which];
				if ( ids.TryGetValue( bone.Id, out var at ) ) return at;
				var from = Take( bone.Parent );
				more.Add( bone );
				hangs.Add( from );
				return ids[bone.Id] = count + more.Count - 1;
			}
			foreach ( var (bone, track, _) in about ) if ( track <= 2 && among.TryGetValue( bone, out var which ) ) Take( which );
		}
		(spare, above, needed) = ([.. more], [.. hangs], new bool[more.Count]);
		local = new (RVec3, RQuat)[count + spare.Length];
		bones = [.. about.Select( x => x.Track <= 2 ? ids.GetValueOrDefault( x.Bone, -1 ) : -1 )];
		(values, rest) = (new V4[about.Count], new V4[about.Count]);
		for ( var i = 0; i < rest.Length; i++ )
		{
			var (id, track, turns) = about[i];
			if ( track > 2 ) { rest[i] = track is OfPieces or OfOutfit && told.TryGetValue( (track, id), out var said ) ? V4.All( said ) : turns ? new( 0, 0, 0, 1 ) : default; continue; }
			var bone = before is null ? null : before.GetValueOrDefault( id );
			bone ??= bones[i] < 0 ? null : bones[i] < count ? skeleton.Bones[bones[i]] : spare[bones[i] - count];
			// What isn't there hasn't moved either
			rest[i] = track == 2 ? V4.All( 1 ) : bone is null ? turns ? new( 0, 0, 0, 1 ) : default : turns ? V4.Of( bone.Rotation ) : V4.Of( bone.Position );
		}
		(standing, stood, moment) = (new (RVec3, RQuat)[local.Length], new int[local.Length], 1);
		var asked = new HashSet<int>();
		// Backwards, as one can only need what those before it leave
		for ( var i = programs.Count - 1; i >= 0; i-- )
		{
			var one = programs[i];
			one.Sets = [.. one.Makes.Where( x => bones[x] >= 0 && (!settled || about[x].Track < 2) )];
			one.Runs = (one.Sets.Any( x => bones[x] < count || needed[bones[x] - count] ) || one.Leaves.Overlaps( asked )) && !(settled && still.Contains( one.Name ));
			if ( !one.Runs ) continue;
			asked.UnionWith( one.Looks );
			foreach ( var use in one.Uses ) for ( var bone = bones[use]; bone >= count && !needed[bone - count]; bone = above[bone] ) needed[bone - count] = true;
		}
	}

	public void Work( RageSkeleton skeleton, RageClip clip, float time, (RVec3 Position, RQuat Rotation)[] local, bool face = true, RageClip controls = null ) => Work( skeleton, clip, time, local, null, face, controls );

	/// <param name="sizes">How big each bone is, if that's wanted too.</param>
	public void Work( RageSkeleton skeleton, RageClip clip, float time, (RVec3 Position, RQuat Rotation)[] pose, RVec3[] sizes, bool face, RageClip controls = null )
	{
		if ( whose != skeleton ) Meet( skeleton );
		var count = pose.Length;
		pose.CopyTo( local, 0 );
		for ( var i = 0; i < spare.Length; i++ )
			if ( needed[i] ) local[count + i] = (clip?.Position( TrackId.BonePosition, spare[i].Id, time ) ?? spare[i].Position, clip?.Rotation( TrackId.BoneRotation, spare[i].Id, time ) ?? spare[i].Rotation);
		controls ??= clip;
		for ( var i = 0; i < values.Length; i++ )
		{
			var (bone, track, turns) = about[i];
			if ( bones[i] >= 0 && track <= 1 ) values[i] = turns ? V4.Of( local[bones[i]].Rotation ) : V4.Of( local[bones[i]].Position );
			else if ( track <= 2 || track is OfPieces or OfOutfit || !face || controls is null ) values[i] = rest[i];
			else if ( turns ) values[i] = controls.Rotation( track, bone, time ) is { } q ? V4.Of( q ) : rest[i];
			else values[i] = controls.Position( track, bone, time ) is { IsFinite: true } v ? V4.Of( v ) : rest[i];
		}
		moment++;
		foreach ( var one in programs )
		{
			// Faces are the ones that add up controls by the hundred
			if ( !one.Runs || !face && one.Sums > 8 ) continue;
			Run( one.Orders );
			if ( sizes is null ) continue;
			foreach ( var i in one.Sets ) if ( about[i].Track == 2 && bones[i] < sizes.Length ) sizes[bones[i]] = values[i].Xyz;
		}
		Array.Copy( local, pose, count );
	}

	/// <summary>Sets something, and whatever comes next goes on from there. If it isn't known where to, it stays where it is.</summary>
	void Put( int which, V4 v )
	{
		if ( !float.IsFinite( v.X + v.Y + v.Z + v.W ) ) return;
		values[which] = v;
		if ( bones[which] < 0 ) return;
		var (_, track, turns) = about[which];
		if ( track == 1 && turns ) local[bones[which]].Rotation = v.Turn;
		else if ( track == 0 ) local[bones[which]].Position = v.Xyz;
		else return;
		moment++;
	}

	void Run( Order[] program )
	{
		var top = 0;
		void Push( V4 v ) { if ( top < stack.Length ) stack[top++] = v; }
		void All( float v ) => Push( V4.All( v ) );
		V4 Off() => top > 0 ? stack[--top] : default;
		for ( var i = 0; i < program.Length; i++ )
		{
			ref readonly var o = ref program[i];
			switch ( o.Does )
			{
				case 0: return;
				case 1 or 89 or 90: Off(); break;
				case 2: { var v = Off(); Push( v ); Push( v ); break; }
				case 3 or 63 or 70: All( 0 ); break;
				case 4: All( 1 ); break;
				case 5 or 11: Push( o.Value ); break;
				case 6 or 96 or 97: Push( values[o.A] ); break;
				case 7: All( Of( Angles( o.A, values[o.A] ), o.Part ) ); break;
				case 8: Push( Change( o.A ) ); break;
				case 9: All( Of( Angles( o.A, Change( o.A ) ), o.Part ) ); break;
				case 10: Push( Whole( o.A, about[o.A].Turns ) ); break;
				case 12: All( Off().X ); break;
				case 13: All( Off().Y ); break;
				case 14: All( Off().Z ); break;
				case 15: { var v = Off(); Push( new( MathF.Abs( v.X ), MathF.Abs( v.Y ), MathF.Abs( v.Z ), MathF.Abs( v.W ) ) ); break; }
				case 16 or 27: Push( Off() * -1 ); break;
				case 17: { var v = Off(); Push( new( Over( v.X ), Over( v.Y ), Over( v.Z ), Over( v.W ) ) ); break; }
				case 18: All( MathF.Sqrt( MathF.Max( 0, Off().X ) ) ); break;
				case 20 or 78: All( MathF.Sin( Off().X ) ); break;
				case 21: All( MathF.Cos( Off().X ) ); break;
				case 22: All( MathF.Tan( Off().X ) ); break;
				case 23: All( MathF.Asin( Math.Clamp( Off().X, -1, 1 ) ) ); break;
				case 24: All( MathF.Acos( Math.Clamp( Off().X, -1, 1 ) ) ); break;
				case 28: { var v = Off(); Push( v * v ); break; }
				case 29: Push( Off() * (MathF.PI / 180) ); break;
				case 30: Push( Off() * (180 / MathF.PI) ); break;
				case 31: { var v = Off(); Push( new( Math.Clamp( v.X, 0, 1 ), Math.Clamp( v.Y, 0, 1 ), Math.Clamp( v.Z, 0, 1 ), Math.Clamp( v.W, 0, 1 ) ) ); break; }
				case 32: All( about[o.A] is var (id, track, _) && (track > 2 ? track is not (OfPieces or OfOutfit) || told.ContainsKey( (track, id) ) : bones[o.A] >= 0) ? 1 : 0 ); break;
				case 33: Push( V4.Of( Expressions7.FromAnglesOf( Off().Xyz ) ) ); break;
				case 34: Push( V4.Of( Expressions7.AnglesOf( Off().Turn ) ) ); break;
				case 38: Put( o.A, Off() ); break;
				case 39: Put( o.A, With( o.A, values[o.A], o.Part, Off().X ) ); break;
				case 40: Put( o.A, Changed( o.A, Off() ) ); break;
				case 41: Put( o.A, Changed( o.A, With( o.A, Change( o.A ), o.Part, Off().X ) ) ); break;
				case 42: Put( o.A, Hung( o.A, Off() ) ); break;
				case 43: i = o.A - 1; break;
				case 44: if ( top > 0 && stack[top - 1].X == 0 ) i = o.A - 1; break;
				case 45: if ( top > 0 && stack[top - 1].X != 0 ) i = o.A - 1; break;
				case 112: if ( Off().X == 0 ) i = o.A - 1; break;
				case 46: { var b = Off(); Push( Off() + b ); break; }
				case 47: { var b = Off(); Push( Off() - b ); break; }
				case 48: { var b = Off(); Push( Off() * b ); break; }
				case 49: { V4 b = Off(), a = Off(); Push( Least( a, b ) ); break; }
				case 50: { V4 b = Off(), a = Off(); Push( Greatest( a, b ) ); break; }
				case 51: { var b = Off(); Push( V4.Of( Off().Turn * b.Turn ) ); break; }
				case 53: { var b = Off(); All( Off().X > b.X ? 1 : 0 ); break; }
				case 54: { var b = Off(); All( Off().X < b.X ? 1 : 0 ); break; }
				case 55: { var b = Off(); All( Off().X >= b.X ? 1 : 0 ); break; }
				case 56: { var b = Off(); All( Off().X <= b.X ? 1 : 0 ); break; }
				case 72: { var b = Off(); All( Off().X == b.X ? 1 : 0 ); break; }
				case 73: { var b = Off(); All( Off().X != b.X ? 1 : 0 ); break; }
				case 57: { V4 most = Off(), least = Off(); Push( Least( Greatest( Off(), least ), most ) ); break; }
				// How much comes first here, and last for what's turned
				case 58: { V4 b = Off(), a = Off(), share = Off(); Push( a + (b - a) * share ); break; }
				case 60: { V4 share = Off(), b = Off(), a = Off(); Push( float.IsFinite( a.X + b.X + share.X ) ? V4.Of( RQuat.Blend( a.Turn, b.Turn, Math.Clamp( share.X, 0, 1 ) ) ) : V4.Unknown ); break; }
				case 59: { V4 c = Off(), b = Off(), a = Off(); Push( a * b + c ); break; }
				case 61: { float z = Off().X, y = Off().X, x = Off().X; Push( new( x, y, z, 0 ) ); break; }
				case 64: { V4 turn = Off(), v = Off(); Push( V4.Of( turn.Turn.Rotate( v.Xyz ) ) ); break; }
				case 66 or 103: Push( named.GetValueOrDefault( o.A ) ); break;
				case 67 or 109: { var v = Off(); if ( fixedOnes is null || !fixedOnes.Contains( o.A ) ) named[o.A] = v; break; }
				case 74: All( Off().Xyz.Length ); break;
				case 75: { var v = Off().Xyz; var length = v.Length; Push( length > 1e-9f ? V4.Of( v * (1 / length) ) : default ); break; }
				case 79: { var b = Off(); All( MathF.Pow( MathF.Max( 0, Off().X ), b.X ) ); break; }
				case 80: Push( V4.Of( Added( sums[o.A] ) ) ); break;
				case 82: slots[o.A] = Off(); break;
				case 87: { V4 a = Whole( (o.A & 0xFFFF) - 1, false ), b = Whole( (o.A >> 16) - 1, false ); All( (a.Xyz - b.Xyz).Length ); break; }
				case 95: { var b = Off().Xyz; All( (Off().Xyz - b).Length ); break; }
				case 101: { RVec3 b = Off().Xyz, a = Off().Xyz; All( a.X * b.X + a.Y * b.Y + a.Z * b.Z ); break; }
				case 113 or 114: Push( Following( (o.A & 0xFFFF) - 1, (o.A >> 16) - 1, o.Does == 114 ) ); break;
				case 35 or 36 or 94: break;
				// These would have it swing, or keep clear of things
				case 93: { float w = Off().X, z = Off().X, y = Off().X, x = Off().X; Push( new( x, y, z, w ) ); break; }
				case 92: { V4 above = Off(), from = Off(), beside = Off(), to = Off(); Push( Aimed( to.Xyz, beside, from.Xyz, above.Xyz, o ) ); break; }
				case 69 or 98 or 99 or 110: Push( V4.Unknown ); break;
				// Whatever this is, it isn't known what it would leave behind
				default: return;
			}
		}
	}

	RVec3 Added( Sum sum )
	{
		float x = sum.Start.X, y = sum.Start.Y, z = sum.Start.Z;
		var w = sum.Weights;
		for ( int i = 0, at = 0; i < sum.Slots.Length; i += 4, at += 12 )
			for ( var k = 0; k < 4; k++ )
			{
				var much = slots[Math.Min( sum.Slots[i + k], slots.Length - 1 )].X;
				if ( much == 0 ) continue;
				x += much * w[at + k];
				y += much * w[at + 4 + k];
				z += much * w[at + 8 + k];
			}
		return new( x, y, z );
	}

	/// <summary>Where a bone is among all of the others, or how it's turned.</summary>
	V4 Whole( int which, bool turns )
	{
		if ( which < 0 || bones[which] < 0 ) return V4.Unknown;
		var (at, turn) = Standing( bones[which] );
		return turns ? V4.Of( turn ) : V4.Of( at );
	}

	(RVec3 Position, RQuat Rotation) Standing( int bone )
	{
		if ( stood[bone] == moment ) return standing[bone];
		stood[bone] = moment;
		if ( above[bone] < 0 ) return standing[bone] = local[bone];
		var (at, turn) = Standing( above[bone] );
		return standing[bone] = (at + turn.Rotate( local[bone].Position ), (turn * local[bone].Rotation).Normalized());
	}

	/// <summary>One of X, Y and Z, or one of those the other way.</summary>
	static RVec3 Axis( int which ) => which switch { 0 => new( 1, 0, 0 ), 1 => new( 0, 1, 0 ), 2 => new( 0, 0, 1 ), 3 => new( -1, 0, 0 ), 4 => new( 0, -1, 0 ), _ => new( 0, 0, -1 ) };
	static RVec3 Cross( RVec3 a, RVec3 b ) => new( a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X );

	/// <summary>How something is turned that points one of its axes at a place, with another as near as it goes to an axis of something else, or to another place.</summary>
	static V4 Aimed( RVec3 to, V4 beside, RVec3 from, RVec3 above, in Order o )
	{
		int points = o.A & 255, by = o.A >> 8 & 255, up = o.A >> 16 & 255;
		var ahead = to - from;
		var over = by > 5 ? above - from : beside.Turn.Rotate( Axis( by ) );
		var length = ahead.Length;
		if ( !(length > 1e-6f) ) return V4.Unknown;
		ahead *= 1 / length;
		over -= ahead * (ahead.X * over.X + ahead.Y * over.Y + ahead.Z * over.Z);
		length = over.Length;
		if ( !(length > 1e-6f) ) return V4.Unknown;
		over *= 1 / length;
		RVec3 side = Cross( ahead, over ), a = Axis( points ), b = Axis( up ), c = Cross( a, b );
		// Where each of X, Y and Z ends up
		RVec3 x = ahead * a.X + over * b.X + side * c.X, y = ahead * a.Y + over * b.Y + side * c.Y, z = ahead * a.Z + over * b.Z + side * c.Z;
		return V4.Of( RQuat.FromAxes( x, y, z ) * o.Value.Turn );
	}

	/// <summary>Where a bone has to be from the one it hangs from to be right where another is, or to be turned the same way.</summary>
	V4 Following( int which, int leader, bool turns )
	{
		if ( which < 0 || leader < 0 || bones[which] < 0 || bones[leader] < 0 ) return V4.Unknown;
		var (at, turn) = Standing( bones[leader] );
		if ( above[bones[which]] < 0 ) return turns ? V4.Of( turn ) : V4.Of( at );
		var hook = Standing( above[bones[which]] );
		var back = hook.Rotation.Inverse();
		return turns ? V4.Of( back * turn ) : V4.Of( back.Rotate( at - hook.Position ) );
	}

	/// <summary>The other way round: from where something should be among everything to where that is from what it hangs from.</summary>
	V4 Hung( int which, V4 whole )
	{
		if ( bones[which] < 0 ) return V4.Unknown;
		var from = above[bones[which]];
		if ( from < 0 ) return whole;
		var (at, turn) = Standing( from );
		var back = turn.Inverse();
		return about[which].Turns ? V4.Of( back * whole.Turn ) : V4.Of( back.Rotate( whole.Xyz - at ) );
	}

	/// <summary>How far something is from where it is at rest, and the other way round.</summary>
	V4 Change( int which ) => about[which].Turns ? V4.Of( rest[which].Turn.Inverse() * values[which].Turn ) : values[which] - rest[which];
	V4 Changed( int which, V4 by ) => about[which].Turns ? V4.Of( rest[which].Turn * by.Turn ) : rest[which] + by;

	/// <summary>A turn's parts are its angles.</summary>
	V4 Angles( int which, V4 value ) => about[which].Turns ? V4.Of( Expressions7.AnglesOf( value.Turn ) ) : value;
	V4 With( int which, V4 value, int part, float number )
	{
		var v = Angles( which, value );
		v = part switch { 0 => v with { X = number }, 1 => v with { Y = number }, 2 => v with { Z = number }, _ => v with { W = number } };
		return about[which].Turns ? V4.Of( Expressions7.FromAnglesOf( v.Xyz ) ) : about[which].Track > 2 ? V4.All( number ) : v;
	}

	static float Of( V4 v, int part ) => part switch { 0 => v.X, 1 => v.Y, 2 => v.Z, _ => v.W };
	static float Over( float v ) => v == 0 ? 0 : 1 / v;
	static V4 Least( V4 a, V4 b ) => new( MathF.Min( a.X, b.X ), MathF.Min( a.Y, b.Y ), MathF.Min( a.Z, b.Z ), MathF.Min( a.W, b.W ) );
	static V4 Greatest( V4 a, V4 b ) => new( MathF.Max( a.X, b.X ), MathF.Max( a.Y, b.Y ), MathF.Max( a.Z, b.Z ), MathF.Max( a.W, b.W ) );
}
