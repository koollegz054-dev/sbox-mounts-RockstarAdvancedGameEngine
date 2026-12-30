using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Io;

namespace RageMounts.Core.Graphics;

/// <summary>
/// The parts of GTA V's clothes that hang loose, such as the tails of a jacket (.yld). Their corners aren't on any bones but
/// on a net that the game has hang by itself, and that net does say which bones it would follow if it didn't. So that's what
/// they get.
/// </summary>
internal static class Cloth7
{
	/// <summary>One point of a net: which bones it follows and how much.</summary>
	readonly record struct Knot( RVec3 Position, uint[] Bones, RVec4 Weights );

	/// <summary>Whether something has corners on a net.</summary>
	public static bool Hangs( RageModel piece ) => piece.Lods.SelectMany( x => x ).Any( x => x.Loose.Count > 0 );

	/// <summary>Puts everything that's on a net on the bones that the net follows.</summary>
	/// <param name="file">The nets of whoever wears it, by the names of what they're part of.</param>
	/// <returns>How far off the furthest corner was from where its net has it, in metres. That's nothing if it's the right one.</returns>
	public static float Hang( RageModel piece, RageResource file, uint name )
	{
		if ( piece.Skeleton is not { } skeleton ) return 0;
		var hashes = List( file, file.Root + 0x20 );
		var nets = file.Array64( file.Root + 0x30, "nets", 256 );
		var which = Array.IndexOf( hashes, name );
		if ( which < 0 && nets.Length == 1 ) which = 0;
		if ( which < 0 || which >= nets.Length || nets[which] == 0 ) return 0;
		var knots = Read( file, nets[which] );
		var places = new Dictionary<uint, int>();
		for ( var i = 0; i < skeleton.Bones.Length; i++ ) places.TryAdd( skeleton.Bones[i].Id, i );
		var worst = 0f;
		var sum = new float[Math.Min( skeleton.Bones.Length, 256 )];
		foreach ( var mesh in piece.Lods.SelectMany( x => x ) )
			foreach ( var loose in mesh.Loose )
			{
				if ( loose.First >= knots.Length || loose.Second >= knots.Length || loose.Third >= knots.Length ) continue;
				ref var v = ref mesh.Vertices[loose.Corner];
				Array.Clear( sum );
				var at = RVec3.Zero;
				foreach ( var (knot, share) in new[] { (knots[loose.First], loose.ByFirst / 255f), (knots[loose.Second], loose.BySecond / 255f), (knots[loose.Third], loose.ByThird / 255f) } )
				{
					at += knot.Position * share;
					for ( var b = 0; b < 4; b++ )
						if ( (b switch { 0 => knot.Weights.X, 1 => knot.Weights.Y, 2 => knot.Weights.Z, _ => knot.Weights.W }) is var much and > 0 && places.TryGetValue( knot.Bones[b], out var bone ) && bone < sum.Length ) sum[bone] += much * share;
				}
				worst = Math.Max( worst, MathF.Sqrt( (at - v.Position).LengthSquared ) );
				Span<(int Bone, float Much)> best = [(0, 0), (0, 0), (0, 0), (0, 0)];
				for ( var b = 0; b < sum.Length; b++ )
				{
					if ( sum[b] <= best[3].Much ) continue;
					best[3] = (b, sum[b]);
					for ( var k = 3; k > 0 && best[k].Much > best[k - 1].Much; k-- ) (best[k], best[k - 1]) = (best[k - 1], best[k]);
				}
				var all = best[0].Much + best[1].Much + best[2].Much + best[3].Much;
				if ( all <= 0 ) continue;
				(v.Bone0, v.Bone1, v.Bone2, v.Bone3) = ((byte)best[0].Bone, (byte)best[1].Bone, (byte)best[2].Bone, (byte)best[3].Bone);
				(v.Weight1, v.Weight2, v.Weight3) = ((byte)(best[1].Much / all * 255), (byte)(best[2].Much / all * 255), (byte)(best[3].Much / all * 255));
				v.Weight0 = (byte)(255 - v.Weight1 - v.Weight2 - v.Weight3);
			}
		return worst;
	}

	static uint[] List( RageResource r, uint at ) => r.U32( at, "net" ) is var from and not 0 ? r.Items32( from, r.U16( at + 8, "net" ), "net" ) : [];

	static Knot[] Read( RageResource r, uint net )
	{
		var p = r.U32( net + 0x20, "net" );
		if ( p == 0 ) return [];
		uint points = r.U32( p + 0x90, "points of a net" ), follows = r.U32( p + 0xC0, "bones of a net" );
		int count = Math.Min( r.U16( p + 0x98, "points of a net" ), r.U16( p + 0xC8, "bones of a net" ) );
		var ids = List( r, p + 0xE0 );
		var result = new Knot[points == 0 || follows == 0 ? 0 : count];
		for ( uint i = 0; i < result.Length; i++ )
		{
			var bones = new uint[4];
			for ( uint b = 0; b < 4; b++ ) bones[b] = r.U32( follows + i * 32 + 16 + b * 4, "bones of a net" ) is var id && id < ids.Length ? ids[id] : uint.MaxValue;
			result[i] = new( r.Vec3( points + i * 16, "points of a net" ), bones, r.Vec4( follows + i * 32, "bones of a net" ) );
		}
		return result;
	}
}
