using System;
using System.Collections.Generic;

namespace RageMounts.Core.Graphics;

/// <summary>
/// How RDR1 draws each kind of surface that isn't simply solid, seen from the front. Its models only name the shader, by
/// hash. What each does about holes and edges is in the shaders themselves, and which sides it draws is in the game's own
/// list of how to set the graphics card up for them.
/// </summary>
internal static class RdrSurfaces
{
	enum Kind
	{
		/// <summary>Solid, seen from both sides.</summary>
		BothSides,
		/// <summary>Has holes where its texture is under a quarter solid. Seen from both sides.</summary>
		Cut,
		/// <summary>The same, but only from the front.</summary>
		CutFront,
		/// <summary>Hair, fringes and stubble. Solid from very little on, and softens out below that.</summary>
		Hair,
		/// <summary>See-through by as much as its texture says.</summary>
		Clear,
		/// <summary>See-through, and fades out with its corners as well.</summary>
		Fading,
		/// <summary>Only there to cast a shadow, or is lit up by the game at night. Never seen as it is.</summary>
		Unseen
	}

	/// <summary>The game doubles how solid a texture is and cuts at 0.45. For hair it's five times.</summary>
	const float CutAt = 0.45f / 2, HairCutAt = 0.45f / 5, HairSolid = 5 / 0.4549f;

	static readonly Dictionary<uint, Kind> Kinds = Build(
		(Kind.BothSides, "rdr2_fur rdr2_bump_spec_ao_cloth rdr2_bump_spec_ao_dirt_cloth rdr2_bump_spec_ambocc_shareduv_character_2sided rdr2_character_cloth_2sided rdr2_low_lod rdr2_low_lod_nodirt rdr2_low_lod_decal"),
		(Kind.Cut, "rdr2_alpha rdr2_alpha_cloth rdr2_alpha_bspec_ao rdr2_alpha_bspec_ao_cloth rdr2_alpha_bspec_ao_cpv rdr2_alpha_bspec_ao_shared rdr2_alpha_bspec_ao_shareduv rdr2_bump_spec_alpha rdr2_bump_spec_ambocc_cpv rdr2_bump_spec_ambocc_shareduv_character_cloth"),
		(Kind.CutFront, "rdr2_poster"),
		(Kind.Hair, "rdr2_alpha_bspec_ao_shareduv_character rdr2_alpha_bspec_ao_shareduv_character_hair rdr2_alpha_bspec_ao_shareduv_character_hair_work rdr2_alpha_bspec_ao_shareduv_character_cutscene rdr2_alpha_bspec_ao_shareduv_character_nooff rdr2_alpha_hair_a"),
		(Kind.Clear, "rdr2_alpha_blend rdr2_graffiti rdr2_gravestone_text rdr2_wire rdr2_breakableglass rdr2_glass_glow rdr2_glass_notint rdr2_glass_notint_shared rdr2_glass_notint_nodistortion rdr2_glass_nodistortion_bump_spec_ao rdr2_glass_nodistortion_bump_spec_ao_shared"),
		(Kind.Fading, "rdr2_litdecal rdr2_beacon"),
		(Kind.Unseen, "rdr2_shadowonly rdr2_window_glow rdr2_door_glow rdr2_lightcone rdr2_lightglow") );

	static Dictionary<uint, Kind> Build( params (Kind Kind, string Names)[] kinds )
	{
		var result = new Dictionary<uint, Kind>();
		foreach ( var (kind, names) in kinds ) foreach ( var name in names.Split( ' ' ) ) result[RageHash.Of( name )] = kind;
		return result;
	}

	/// <summary>What some of the things the game's people sit at and work with are modelled as, until it puts the real one there.</summary>
	const string Placeholder = "tmp_prop00";

	/// <summary>Sets how a surface is drawn.</summary>
	/// <param name="group">Which of the game's groups of things to draw it's in: 1 and 2 are see-through, and 3 has holes.</param>
	public static void Describe( RageMaterial m, uint shader, int group )
	{
		// The ground and water have their own ways
		if ( m.Ground is not null || m.Water ) return;
		if ( string.Equals( m.Diffuse, Placeholder, StringComparison.OrdinalIgnoreCase ) ) { m.Unseen = true; return; }
		(m.CutAt, m.CornersFade) = (CutAt, false);
		if ( !Kinds.TryGetValue( shader, out var kind ) ) { (m.AlphaTest, m.Transparent) = (group == 3, group is 1 or 2); return; }
		(m.AlphaTest, m.Transparent) = (kind is Kind.Cut or Kind.CutFront or Kind.Hair, kind is Kind.Clear or Kind.Fading);
		m.TwoSided = kind is Kind.BothSides or Kind.Cut or Kind.Hair or Kind.Clear;
		m.CutAt = kind == Kind.Hair ? HairCutAt : CutAt;
		m.Soft = kind == Kind.Hair ? HairSolid : 0;
		m.CornersFade = kind == Kind.Fading;
		m.Unseen = kind == Kind.Unseen;
	}
}
