using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Graphics;

/// <summary>What a GTA IV character wears in one slot: which model, and which of its textures.</summary>
internal readonly record struct PedPiece( int Drawable, int Texture );

/// <summary>Puts GTA IV characters together from the pieces they're stored as.</summary>
internal static class PedParts
{
	/// <summary>In the order the game numbers them.</summary>
	public static readonly string[] Slots = ["head", "uppr", "lowr", "suse", "hand", "feet", "jack", "hair", "sus2", "teef", "face"];

	/// <summary>Where a character's extras can go, in the game's order. All of these hang from the head.</summary>
	static readonly string[] Places = ["head", "eyes", "ears", "mouth"];
	/// <summary>What a character has on if nothing says: their first hat.</summary>
	public static readonly IReadOnlyList<(int Which, int Where)> FirstHat = [(0, 0)];

	/// <summary>Maps a component's private bone palette and bind pose onto the pedestrian's fragment.</summary>
	public static void Fit( RageModel piece, RageSkeleton wearer )
	{
		if ( piece.Skeleton is not { } own || own == wearer || own.Bones.Length == 0 || wearer.Bones.Length == 0 ) return;
		var from = own.BindPose();
		var to = wearer.BindPose();
		var map = new byte[256];
		var turns = new RQuat[256];
		var offsets = new RVec3[256];
		var moved = false;
		for ( var i = 0; i < map.Length; i++ )
		{
			turns[i] = RQuat.Identity;
			if ( i >= own.Bones.Length ) continue;
			var bone = own.Bones[i];
			var at = string.IsNullOrEmpty( bone.Name ) ? -1 : wearer.IndexOfName( bone.Name );
			// Without a tag table the reader supplies sequential indices, which are local to this piece.
			if ( at < 0 && bone.Id != i && bone.Id != 0 ) at = wearer.IndexOfId( bone.Id );
			if ( at is < 0 or > 255 )
			{
				if ( bone.Parent >= 0 && bone.Parent < i ) map[i] = map[bone.Parent];
				continue;
			}
			map[i] = (byte)at;
			turns[i] = (to[at].Rotation * from[i].Rotation.Inverse()).Normalized();
			offsets[i] = to[at].Position - turns[i].Rotate( from[i].Position );
			moved |= offsets[i].LengthSquared > 1e-9f || MathF.Abs( turns[i].W ) < 0.999999f;
		}
		foreach ( var mesh in piece.Lods.SelectMany( x => x ) )
		{
			if ( !mesh.Skinned ) { mesh.Bone = map[mesh.Bone & 255]; continue; }
			foreach ( ref var v in mesh.Vertices.AsSpan() )
			{
				if ( moved )
				{
					var total = v.Weight0 + v.Weight1 + v.Weight2 + v.Weight3;
					var (point, up, along) = (v.Position, v.Normal, v.Tangent.Xyz);
					RVec3 p = default, n = default, t = default;
					void Add( int i, int weight )
					{
						if ( weight == 0 ) return;
						var share = (float)weight / total;
						p += (turns[i].Rotate( point ) + offsets[i]) * share;
						n += turns[i].Rotate( up ) * share;
						t += turns[i].Rotate( along ) * share;
					}
					Add( v.Bone0, v.Weight0 ); Add( v.Bone1, v.Weight1 ); Add( v.Bone2, v.Weight2 ); Add( v.Bone3, v.Weight3 );
					if ( total > 0 && p.IsFinite ) (v.Position, v.Normal, v.Tangent) = (p, n, new RVec4( t.X, t.Y, t.Z, v.Tangent.W ));
				}
				(v.Bone0, v.Bone1, v.Bone2, v.Bone3) = (map[v.Bone0], map[v.Bone1], map[v.Bone2], map[v.Bone3]);
			}
		}
		piece.Skeleton = wearer;
	}

	/// <summary>Finds hats, glasses and earrings, ready to follow the head.</summary>
	/// <param name="find">Reads one by name, or gives null if there isn't one.</param>
	public static List<RageModel> Props( Func<string, RageModel> find, IEnumerable<(int Which, int Where)> worn, int head )
	{
		var result = new List<RageModel>();
		foreach ( var (which, where) in worn )
		{
			if ( head < 0 || where < 0 || where >= Places.Length || find( $"p_{Places[where]}_{which:000}" ) is not { } prop ) continue;
			foreach ( var mesh in prop.Lods.SelectMany( x => x ) ) (mesh.Skinned, mesh.Bone) = (false, head);
			result.Add( prop );
		}
		return result;
	}

	/// <summary>Finds the model for each slot and gives it the texture it should be wearing.</summary>
	/// <param name="find">Reads a piece by name, or gives null if there isn't one.</param>
	/// <param name="texture">The name of the first of this character's textures that starts with the text given, or null.</param>
	/// <param name="outfit">What's worn, by slot. Anything not listed wears its first.</param>
	public static List<RageModel> Dress( Func<string, RageModel> find, Func<string, string> texture, IReadOnlyDictionary<int, PedPiece> outfit )
	{
		var parts = new List<RageModel>();
		for ( var slot = 0; slot < Slots.Length; slot++ )
		{
			var wanted = outfit is not null && outfit.TryGetValue( slot, out var chosen ) ? chosen : default;
			var piece = Piece( find, slot, wanted.Drawable );
			if ( piece is null && wanted.Drawable != 0 ) piece = Piece( find, slot, (wanted = default).Drawable );
			if ( piece is null ) continue;

			var start = $"{Slots[slot]}_diff_";
			string Named( int letter ) => texture( $"{start}{wanted.Drawable:000}_{(char)('a' + Math.Clamp( letter, 0, 25 ))}_" );
			if ( (Named( wanted.Texture ) ?? Named( 0 )) is { } name )
				foreach ( var material in piece.Materials )
					// Some are left empty, because the game always fills them in
					if ( material.Diffuse is null || material.Diffuse.StartsWith( start, StringComparison.OrdinalIgnoreCase ) )
						material.Diffuse = name;
			parts.Add( piece );
		}
		return parts;
	}

	static RageModel Piece( Func<string, RageModel> find, int slot, int number ) =>
		new[] { "u", "r", "m" }.Select( x => find( $"{Slots[slot]}_{number:000}_{x}" ) ).FirstOrDefault( x => x is not null );
}
