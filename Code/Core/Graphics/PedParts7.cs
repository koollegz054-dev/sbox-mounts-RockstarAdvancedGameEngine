using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Graphics;

/// <summary>
/// Puts GTA V's characters together. They're made much like GTA IV's, from a piece for each slot, but the slots are others and
/// a few hang from other bones. The leads and everybody who's only in cutscenes have each piece in a file of its own.
/// </summary>
internal static class PedParts7
{
	/// <summary>In the order the game numbers them.</summary>
	public static readonly string[] Slots = ["head", "berd", "hair", "uppr", "lowr", "hand", "feet", "teef", "accs", "task", "decl", "jbib"];

	/// <summary>Where hats, glasses and the like go, by the game's numbers, and the bone each hangs from.</summary>
	static readonly (string Name, string Bone)[] Places = [("head", "SKEL_Head"), ("eyes", "SKEL_Head"), ("ears", "SKEL_Head"), ("mouth", "SKEL_Head"), ("lhand", "SKEL_L_Hand"), ("rhand", "SKEL_R_Hand"), ("lwrist", "SKEL_L_Forearm"), ("rwrist", "SKEL_R_Forearm"), ("hip", "SKEL_Pelvis")];

	/// <param name="find">Reads a piece by name, or gives null if there isn't one.</param>
	/// <param name="texture">The name of the first of this character's textures that starts with the text given, or null.</param>
	/// <param name="outfit">What's worn, by slot. Anything not listed wears its first.</param>
	public static List<RageModel> Dress( Func<string, RageModel> find, Func<string, string> texture, IReadOnlyDictionary<int, PedPiece> outfit )
	{
		var parts = new List<RageModel>();
		for ( var slot = 0; slot < Slots.Length; slot++ )
		{
			var wanted = outfit is not null && outfit.TryGetValue( slot, out var chosen ) ? chosen : default;
			// Less than nothing is how the game says that there's nothing there
			if ( wanted.Drawable < 0 ) continue;
			var piece = Piece( find, slot, wanted.Drawable );
			if ( piece is null && wanted.Drawable != 0 ) piece = Piece( find, slot, (wanted = default).Drawable );
			if ( piece is null ) continue;

			var start = $"{Slots[slot]}_diff_";
			string Named( int letter ) => texture( $"{start}{wanted.Drawable:000}_{(char)('a' + Math.Clamp( letter, 0, 25 ))}_" );
			if ( (Named( wanted.Texture ) ?? Named( 0 )) is { } name )
				foreach ( var material in piece.Materials )
					if ( material.Diffuse is null || material.Diffuse.StartsWith( start, StringComparison.OrdinalIgnoreCase ) ) material.Diffuse = name;
			parts.Add( piece );
		}
		return parts;
	}

	/// <summary>The ids of every bone that something they wear is on.</summary>
	public static HashSet<ushort> Worn( IEnumerable<RageModel> pieces )
	{
		var result = new HashSet<ushort>();
		foreach ( var piece in pieces )
		{
			if ( piece.Skeleton is not { } own ) continue;
			var on = new bool[own.Bones.Length];
			void Mark( int bone, byte weight ) { if ( weight > 0 && bone < on.Length ) on[bone] = true; }
			foreach ( var mesh in piece.Lods.SelectMany( x => x ) )
			{
				if ( !mesh.Skinned ) { Mark( mesh.Bone, 255 ); continue; }
				foreach ( ref readonly var v in mesh.Vertices.AsSpan() ) { Mark( v.Bone0, v.Weight0 ); Mark( v.Bone1, v.Weight1 ); Mark( v.Bone2, v.Weight2 ); Mark( v.Bone3, v.Weight3 ); }
			}
			for ( var i = 0; i < on.Length; i++ ) if ( on[i] ) result.Add( own.Bones[i].Id );
		}
		return result;
	}

	/// <summary>
	/// Has pieces follow the bones of whoever wears them. The leads' clothes each list only the bones they need, and number
	/// them as they please.
	/// </summary>
	public static void Fit( IEnumerable<RageModel> pieces, RageSkeleton wearer )
	{
		foreach ( var piece in pieces )
		{
			if ( piece.Skeleton is not { } own || own.Bones.Length == wearer.Bones.Length && own.Bones.Zip( wearer.Bones ).All( x => x.First.Id == x.Second.Id ) ) continue;
			var to = new int[own.Bones.Length];
			for ( var i = 0; i < to.Length; i++ )
			{
				var match = wearer.IndexOfId( own.Bones[i].Id );
				// One they haven't got goes along with whatever it hangs from
				to[i] = match >= 0 ? match : own.Bones[i].Parent >= 0 ? to[own.Bones[i].Parent] : 0;
			}
			byte To( byte bone ) => bone < to.Length ? (byte)Math.Min( to[bone], 255 ) : (byte)0;
			foreach ( var mesh in piece.Lods.SelectMany( x => x ) )
			{
				if ( !mesh.Skinned ) { mesh.Bone = mesh.Bone < to.Length ? to[mesh.Bone] : 0; continue; }
				for ( var i = 0; i < mesh.Vertices.Length; i++ )
				{
					ref var v = ref mesh.Vertices[i];
					(v.Bone0, v.Bone1, v.Bone2, v.Bone3) = (To( v.Bone0 ), To( v.Bone1 ), To( v.Bone2 ), To( v.Bone3 ));
				}
			}
			piece.Skeleton = null;
		}
	}

	/// <summary>Finds hats and glasses, ready to follow whatever they're on.</summary>
	/// <param name="worn">Which of them, and where. Only what a scene says: nobody has any on otherwise.</param>
	public static List<RageModel> Props( Func<string, RageModel> find, IEnumerable<(int Which, int Where)> worn, RageSkeleton skeleton )
	{
		var result = new List<RageModel>();
		foreach ( var (which, where) in worn )
		{
			if ( where < 0 || where >= Places.Length || skeleton.IndexOfName( Places[where].Bone ) is not (var bone and >= 0) ) continue;
			if ( find( $"p_{Places[where].Name}_{which:000}" ) is not { } prop ) continue;
			foreach ( var mesh in prop.Lods.SelectMany( x => x ) ) (mesh.Skinned, mesh.Bone) = (false, bone);
			result.Add( prop );
		}
		return result;
	}

	/// <summary>One that's the same for everybody, or one that takes their own skin colour.</summary>
	static RageModel Piece( Func<string, RageModel> find, int slot, int number ) =>
		new[] { "u", "r", "m" }.Select( x => find( $"{Slots[slot]}_{number:000}_{x}" ) ).FirstOrDefault( x => x is not null );
}
