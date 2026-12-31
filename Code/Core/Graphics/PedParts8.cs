using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Graphics;

/// <summary>
/// Puts Red Dead Redemption 2's people together. Everyone is one of a few bodies, which are only bones, and wears a dozen or two
/// pieces that each say which of those they're on. A head brings all of the bones its face has, and a hat those of its brim. That
/// can be twice as many as a model has room for.
/// </summary>
internal static class PedParts8
{
	/// <summary>Bones that are needed whether or not anything's on them: what animations move, and where things are held.</summary>
	static bool IsNeeded( string name ) => name.StartsWith( "SKEL_", StringComparison.OrdinalIgnoreCase ) || name is "PH_L_Hand" or "PH_R_Hand" or "IK_L_Hand" or "IK_R_Hand" or "PH_Head" or "Hat_Loc" or "OH_LookDir" or "PH_R_Holster" or "PH_Holster_R" or "MH_R_Holster";

	/// <summary>Maximum degrees of secondary motion for a loose chain.</summary>
	internal static float Loose( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return 0;
		name = name.ToLowerInvariant();
		if ( name.StartsWith( "skel_" ) || name.StartsWith( "facial_" ) || name.StartsWith( "ik_" ) ) return 0;
		if ( name.Contains( "satchel" ) || name.Contains( "bag_" ) ) return 9;
		if ( name.Contains( "coat" ) || name.Contains( "jacket" ) || name.Contains( "duster" ) || name.Contains( "poncho" ) ||
			name.Contains( "skirt" ) || name.Contains( "flap" ) || name.Contains( "cloth" ) ) return 6;
		if ( name.Contains( "lapel" ) || name.Contains( "strap" ) || name.Contains( "hair" ) ) return 3;
		return name.Contains( "beard" ) ? 1 : 0;
	}

	/// <summary>Keep real face weights. For hair attached only to the skull or the body root,
	/// borrow the nearest facial skin weights before expressions move the face.</summary>
	internal static void AttachBeard( RageSkeleton whole, RageModel face, IEnumerable<RageModel> beard )
	{
		var head = whole.IndexOfName( "SKEL_Head" );
		if ( head < 0 ) return;
		var skull = whole.Bones[head].Id;
		var above = new bool[whole.Bones.Length];
		var allowed = new HashSet<ushort>();
		for ( var i = head; i < above.Length; i++ )
		{
			var b = whole.Bones[i];
			above[i] = i == head || b.Parent >= 0 && above[b.Parent];
			if ( above[i] ) allowed.Add( b.Id );
		}
		const float reach = 0.025f;
		static int Bin( float axis ) => (int)MathF.Floor( axis / reach );
		var skin = new Dictionary<(int, int, int), List<RageVertex>>();
		if ( face?.Tags is { Length: > 0 } && face.Lods.Count > 0 )
			foreach ( var mesh in face.Lods[0] )
			{
				if ( !mesh.Skinned ) continue;
				foreach ( ref readonly var v in mesh.Vertices.AsSpan() )
				{
					var p = v.Position;
					var key = (Bin( p.X ), Bin( p.Y ), Bin( p.Z ));
					if ( !skin.TryGetValue( key, out var cell ) ) skin[key] = cell = [];
					cell.Add( v );
				}
			}
		foreach ( var piece in beard )
		{
			piece.FallbackBone = skull;
			var tags = piece.Tags ?? [];
			var used = new Dictionary<ushort, byte> { [skull] = 0 };
			var ids = new List<ushort> { skull };
			byte Slot( ushort[] source, int i )
			{
				if ( i >= source.Length || !allowed.Contains( source[i] ) ) return 0;
				if ( used.TryGetValue( source[i], out var slot ) ) return slot;
				if ( ids.Count == 256 ) return 0;
				used[source[i]] = slot = (byte)ids.Count;
				ids.Add( source[i] );
				return slot;
			}
			foreach ( var mesh in piece.Lods.SelectMany( x => x ) )
			{
				if ( !mesh.Skinned ) { mesh.Bone = Slot( tags, mesh.Bone & 255 ); continue; }
				foreach ( ref var v in mesh.Vertices.AsSpan() )
				{
					var a = Slot( tags, v.Bone0 ); var b = Slot( tags, v.Bone1 );
					var c = Slot( tags, v.Bone2 ); var d = Slot( tags, v.Bone3 );
					(v.Bone0, v.Bone1, v.Bone2, v.Bone3) = (a, b, c, d);
					if ( skin.Count == 0 || a * v.Weight0 + b * v.Weight1 + c * v.Weight2 + d * v.Weight3 != 0 ) continue;
					var p = v.Position;
					var best = reach * reach;
					RageVertex near = default;
					for ( var x = Bin( p.X ) - 1; x <= Bin( p.X ) + 1; x++ )
					for ( var y = Bin( p.Y ) - 1; y <= Bin( p.Y ) + 1; y++ )
					for ( var z = Bin( p.Z ) - 1; z <= Bin( p.Z ) + 1; z++ )
						if ( skin.TryGetValue( (x, y, z), out var cell ) )
							foreach ( var point in cell )
							{
								var distance = (point.Position - p).LengthSquared;
								if ( distance < best ) (best, near) = (distance, point);
							}
					if ( near.Weight0 + near.Weight1 + near.Weight2 + near.Weight3 == 0 ) continue;
					(v.Bone0, v.Bone1, v.Bone2, v.Bone3) = (Slot( face.Tags, near.Bone0 ), Slot( face.Tags, near.Bone1 ), Slot( face.Tags, near.Bone2 ), Slot( face.Tags, near.Bone3 ));
					(v.Weight0, v.Weight1, v.Weight2, v.Weight3) = (near.Weight0, near.Weight1, near.Weight2, near.Weight3);
				}
			}
			piece.Tags = ids.ToArray();
		}
	}

	/// <summary>Somebody's body with everything on it that their clothes and head bring along.</summary>
	public static RageSkeleton Whole( RageSkeleton body, IEnumerable<RageModel> pieces )
	{
		var bones = new List<RageBone>( body.Bones );
		var known = new Dictionary<ushort, int>();
		for ( var i = 0; i < bones.Count; i++ ) known.TryAdd( bones[i].Id, i );
		var waiting = pieces.SelectMany( x => x.Brings ).ToList();
		// What one brings can be what another hangs from
		for ( var going = true; going && waiting.Count > 0; )
		{
			going = false;
			foreach ( var one in waiting.ToArray() )
			{
				var last = !waiting.Exists( x => x != one && x.Bones.Bones.Any( b => b.Id == one.At ) );
				if ( !known.TryGetValue( one.At, out var at ) ) { if ( !last ) continue; at = 0; }
				waiting.Remove( one );
				going = true;
				var places = new int[one.Bones.Bones.Length];
				for ( var i = 0; i < places.Length; i++ )
				{
					var bone = one.Bones.Bones[i];
					if ( known.TryGetValue( bone.Id, out places[i] ) ) continue;
					places[i] = known[bone.Id] = bones.Count;
					bones.Add( new() { Name = bone.Name, Id = bone.Id, Position = bone.Position, Rotation = bone.Rotation, Parent = bone.Parent < 0 ? at : places[bone.Parent] } );
				}
			}
		}
		// Whoever comes first has the name
		var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var bone in bones ) if ( !names.Add( bone.Name ) ) names.Add( bone.Name = $"{bone.Name}_{bone.Id}" );
		return new() { Bones = [.. bones] };
	}

	/// <summary>
	/// Puts hats down on heads, presses hair under them and gives people their own faces, by moving bones and whatever is on them.
	/// None of that changes afterwards, so it's done once and not in every frame.
	/// </summary>
	/// <param name="rules">What works it out. It goes by where everything was before this from then on.</param>
	public static void Settle( RageSkeleton whole, IReadOnlyList<RageModel> pieces, Animation.Expressions8 rules )
	{
		var was = whole.BindPose();
		rules.From( new() { Bones = [.. whole.Bones.Select( x => new RageBone { Name = x.Name, Id = x.Id, Position = x.Position, Rotation = x.Rotation, Parent = x.Parent } )] } );
		var local = whole.Bones.Select( x => (x.Position, x.Rotation) ).ToArray();
		var sizes = new RVec3[local.Length];
		Array.Fill( sizes, new( 1, 1, 1 ) );
		rules.Work( whole, null, 0, local, sizes, true );
		rules.Settle( whole );
		var places = new Dictionary<ushort, int>();
		for ( var i = 0; i < local.Length; i++ )
		{
			places.TryAdd( whole.Bones[i].Id, i );
			// Nothing about how somebody is made goes further than this
			if ( (local[i].Position - whole.Bones[i].Position).LengthSquared < 0.04f ) (whole.Bones[i].Position, whole.Bones[i].Rotation) = local[i];
		}
		var now = whole.BindPose();

		var moved = new bool[local.Length];
		var turns = new RQuat[local.Length];
		for ( var i = 0; i < moved.Length; i++ )
		{
			turns[i] = (now[i].Rotation * was[i].Rotation.Inverse()).Normalized();
			moved[i] = (now[i].Position - was[i].Position).LengthSquared > 1e-9f || MathF.Abs( turns[i].W ) < 0.999999f || (sizes[i] - new RVec3( 1, 1, 1 )).LengthSquared > 1e-7f;
		}
		RVec3 To( int bone, RVec3 at )
		{
			var from = was[bone].Rotation.Inverse().Rotate( at - was[bone].Position );
			return now[bone].Position + now[bone].Rotation.Rotate( new( from.X * sizes[bone].X, from.Y * sizes[bone].Y, from.Z * sizes[bone].Z ) );
		}
		var bones = new int[256];
		foreach ( var piece in pieces )
		{
			var any = false;
			for ( var i = 0; i < bones.Length; i++ )
			{
				bones[i] = piece.Tags is { } tags && i < tags.Length && places.TryGetValue( tags[i], out var place ) ? place : 0;
				any |= i < (piece.Tags?.Length ?? 0) && moved[bones[i]];
			}
			if ( !any ) continue;
			foreach ( var mesh in piece.Lods.SelectMany( x => x ) )
				foreach ( ref var v in mesh.Vertices.AsSpan() )
				{
					if ( !mesh.Skinned )
					{
						if ( !moved[bones[mesh.Bone & 255]] ) break;
						// What isn't tied to bones is kept from where its bone is
						continue;
					}
					int a = bones[v.Bone0], b = bones[v.Bone1], c = bones[v.Bone2], d = bones[v.Bone3];
					if ( !(v.Weight0 > 0 && moved[a] || v.Weight1 > 0 && moved[b] || v.Weight2 > 0 && moved[c] || v.Weight3 > 0 && moved[d]) ) continue;
					RVec3 at = default, normal = default, tangent = default;
					void Add( int bone, byte weight, RVec3 p, RVec3 n, RVec3 t )
					{
						if ( weight == 0 ) return;
						var share = weight / 255f;
						at += To( bone, p ) * share;
						normal += turns[bone].Rotate( n ) * share;
						tangent += turns[bone].Rotate( t ) * share;
					}
					var (position, up, along) = (v.Position, v.Normal, v.Tangent.Xyz);
					Add( a, v.Weight0, position, up, along ); Add( b, v.Weight1, position, up, along ); Add( c, v.Weight2, position, up, along ); Add( d, v.Weight3, position, up, along );
					if ( !at.IsFinite ) continue;
					(v.Position, v.Normal, v.Tangent) = (at, normal, new( tangent.X, tangent.Y, tangent.Z, v.Tangent.W ));
				}
		}
	}

	/// <summary>
	/// Has every piece follow the bones of whoever wears it. If there are too many, those that carry the least of them go along
	/// with what they hang from.
	/// </summary>
	/// <param name="most">How many bones there can be.</param>
	/// <returns>The bones that are left.</returns>
	public static RageSkeleton Fit( IReadOnlyList<RageModel> pieces, RageSkeleton whole, int most )
	{
		var count = whole.Bones.Length;
		var places = new Dictionary<ushort, int>();
		for ( var i = 0; i < count; i++ ) places.TryAdd( whole.Bones[i].Id, i );
		// A bone that nobody has would leave whatever's on it at their feet, so that goes along with most of the piece instead
		var usual = new Dictionary<RageModel, int>();
		int PlaceOf( RageModel piece, int slot ) => piece.Tags is { } tags && slot < tags.Length && places.TryGetValue( tags[slot], out var place ) ? place : usual.GetValueOrDefault( piece );

		var carries = new float[count];
		foreach ( var piece in pieces )
		{
			if ( piece.Lods.Count == 0 ) continue;
			var own = new long[256];
			foreach ( var mesh in piece.Lods[0] )
			{
				if ( !mesh.Skinned ) { own[mesh.Bone & 255] += mesh.Vertices.Length * 255; continue; }
				foreach ( ref readonly var v in mesh.Vertices.AsSpan() ) { own[v.Bone0] += v.Weight0; own[v.Bone1] += v.Weight1; own[v.Bone2] += v.Weight2; own[v.Bone3] += v.Weight3; }
			}
			if ( piece.Tags is { } known && Enumerable.Range( 0, Math.Min( known.Length, own.Length ) ).Where( i => own[i] > 0 && places.ContainsKey( known[i] ) ).ToArray() is { Length: > 0 } there ) usual[piece] = places[known[there.MaxBy( i => own[i] )]];
			else if ( piece.FallbackBone is { } fallback && places.TryGetValue( fallback, out var parent ) ) usual[piece] = parent;
			for ( var i = 0; i < own.Length; i++ ) if ( own[i] > 0 ) carries[PlaceOf( piece, i )] += own[i];
		}
		// People look at faces, and nobody at whether a cuff creases
		for ( var i = 0; i < count; i++ ) if ( whole.Bones[i].Name.StartsWith( "FACIAL_", StringComparison.OrdinalIgnoreCase ) ) carries[i] *= 12;
			else if ( carries[i] > 0 && Loose( whole.Bones[i].Name ) > 0 ) carries[i] *= 5;

		var kept = new bool[count];
		var left = most;
		bool Keep( int bone )
		{
			var more = 0;
			for ( var i = bone; i >= 0 && !kept[i]; i = whole.Bones[i].Parent ) more++;
			if ( more > left ) return false;
			for ( var i = bone; i >= 0 && !kept[i]; i = whole.Bones[i].Parent ) kept[i] = true;
			left -= more;
			return true;
		}
		for ( var i = 0; i < count; i++ ) if ( i == 0 || IsNeeded( whole.Bones[i].Name ) ) Keep( i );
		foreach ( var i in Enumerable.Range( 0, count ).Where( x => carries[x] > 0 && !kept[x] ).OrderByDescending( x => carries[x] ) ) Keep( i );
		// If there's room, what clothes hang from is worth having too
		var to = new int[count];
		var bones = new List<RageBone>();
		for ( var i = 0; i < count; i++ )
		{
			var bone = whole.Bones[i];
			if ( !kept[i] ) { to[i] = bone.Parent < 0 ? 0 : to[bone.Parent]; continue; }
			to[i] = bones.Count;
			bones.Add( new() { Name = bone.Name, Id = bone.Id, Position = bone.Position, Rotation = bone.Rotation, Parent = bone.Parent < 0 ? -1 : to[bone.Parent] } );
		}

		foreach ( var piece in pieces )
		{
			var own = new byte[256];
			for ( var i = 0; i < own.Length; i++ ) own[i] = (byte)to[PlaceOf( piece, i )];
			foreach ( var mesh in piece.Lods.SelectMany( x => x ) )
			{
				if ( !mesh.Skinned ) { mesh.Bone = own[mesh.Bone & 255]; continue; }
				foreach ( ref var v in mesh.Vertices.AsSpan() ) (v.Bone0, v.Bone1, v.Bone2, v.Bone3) = (own[v.Bone0], own[v.Bone1], own[v.Bone2], own[v.Bone3]);
			}
			(piece.Skeleton, piece.Tags) = (null, null);
		}
		return new() { Bones = [.. bones] };
	}
}
