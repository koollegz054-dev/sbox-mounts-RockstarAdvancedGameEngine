using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Graphics;

/// <summary>What Red Dead Redemption 2 calls the ways it draws people, what they carry and what stands around a cutscene.</summary>
internal static class Shaders8
{
	const string All = """
		cloth_default cloth_normal_spec decal decal_dirt default default_detail default_spec default_tnt emissive emissive_additive_alpha_flipbook emissive_alpha
		emissive_alpha_flipbook emissivenight glass glass_breakable glass_displacement glass_env horse_standard mirror_default normal normal_decal normal_detail
		normal_spec normal_spec_decal normal_spec_detail normal_spec_emissive normal_spec_tnt normal_tnt ped ped_emissive_additive_alpha_flipbook
		ped_hair_cutout_alpha ped_skin ped_slod_tint ped_standard ped_standard_alpha ped_standard_cloth ped_standard_cloth_wrinkle ped_standard_cutout
		ped_standard_eye ped_standard_eye_cap ped_standard_eye_emissive ped_standard_eye_retroreflect ped_standard_fur ped_standard_hair ped_standard_hair_alpha
		ped_standard_hair_cloth ped_standard_hair_lod ped_standard_hair_normal ped_standard_hat ped_standard_skin ped_standard_skin_tattoo_bake
		ped_standard_skin_tint ped_standard_wrinkle reflect silhouettelayer spec spec_decal specular standard standard_2lyr standard_2lyr_ground
		standard_2lyr_pxm standard_2lyr_tnt standard_alpha standard_alpha_looking_glass standard_alpha_with_fur standard_cloth standard_cutout_hbb
		standard_damagemodel standard_decal standard_decal_blend standard_decal_ground standard_decal_normal_only standard_decal_tnt standard_dirt
		standard_dirt_alpha standard_dirt_pxm standard_dynamictint standard_emissive standard_fur standard_glass standard_glass_breakable standard_glass_fp
		standard_ground standard_inst standard_inst_dynamictint standard_lod standard_looking_glass_tube standard_mirror standard_pxm standard_pxm_decal
		standard_tnt standard_tree standard_um_wind standard_vehicle standard_vehicle_2lyr standard_vehicle_2lyr_alpha standard_vehicle_2lyr_decal
		standard_vehicle_alpha standard_vehicle_decal standard_vehicle_decal_blend standard_vehicle_glass standard_vehicle_wheel_2lyr standard_weapon
		standard_weapon_2lyr standard_weapon_2lyr_cutout standard_weapon_slod standard_with_fur trees_standard_frag
		cable default_um grass_batch standard_2lyr_pxm_ground standard_decal_blend_ground standard_decal_hbb standard_decal_heightmap standard_dirt_ground standard_dirt_pxm_ground standard_pxm_decal_ground
		standard_pxm_ground terrain_decal terrain_slod terrain_uber_2lyr_pxm_hbb terrain_uber_4lyr_hbb terrain_uber_4lyr_pxm_hbb trees_lod trees_normal_spec trees_standard water_fountain water_river_slod2 water_river_slod3
		""";

	static readonly Dictionary<uint, string> names = All.Split( [' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries ).ToDictionary( RageHash.Of );

	/// <summary>Stands for the colour of what a gun is made of. Its texture is white, and gunsmiths are who decides what it becomes.</summary>
	public const string Steel = "steel";

	public static string NameOf( uint hash ) => names.GetValueOrDefault( hash ) ?? $"0x{hash:x8}";

	/// <param name="bucket">When it's drawn: 0 with everything solid, 1 with what can be seen through, 2 on top of something, 3 with what has holes. What's instanced has 128 more.</param>
	public static void Classify( RageMaterial m, int bucket )
	{
		var name = m.Shader;
		bucket &= 127;
		bool Has( string part ) => name.Contains( part, StringComparison.Ordinal );
		var person = name.StartsWith( "ped", StringComparison.Ordinal );
		// Rivers and lakes have a place in the order of their own, and so do two kinds of nothing
		if ( name is "water_river_slod2" or "water_river_slod3" || bucket == 6 ) { (m.Water, m.Unseen) = (m.Diffuse is not null, m.Diffuse is null); return; }
		// The ground has no holes, however it's sorted
		if ( m.Layers is { Red: true } ) { m.Surface = RageSurface.Rough; m.Unseen = m.Layers.Colours[0] is null; return; }
		m.Unseen = Has( "slod" ) && !Has( "terrain" ) || Has( "fountain" ) || Has( "heightmap" ) || name is "silhouettelayer" or "standard_decal_normal_only";
		// Boxes that the game's own tools and missions go by, and lamps with no light in them
		if ( m.Diffuse is null && (Has( "0x" ) || name == "default") || m.Diffuse == "ptfx_blank_nm" ) { m.Unseen = true; return; }
		m.Glows = Has( "emissive" );
		m.AtNight = Has( "emissivenight" );
		// Its textures say how rough something is and how much of a metal, except that for skin and hair that's another number
		m.Surface = Has( "skin" ) || Has( "eye" ) || Has( "hair" ) ? RageSurface.Rough : RageSurface.Metal;
		if ( Has( "hair" ) )
		{
			// The see-through layer is single strands that lie over the rest
			(m.Hair, m.TwoSided) = (true, true);
			if ( Has( "_alpha" ) && !Has( "cutout" ) ) (m.Transparent, m.CornersFade) = (true, false);
			else (m.AlphaTest, m.CutAt, m.Soft) = (true, 0.35f, 1.6f);
			return;
		}
		m.AlphaTest = Has( "cutout" ) || bucket == 3 && !Has( "eye_cap" ) && !Has( "fur" );
		m.Transparent = !m.AlphaTest && (Has( "eye_cap" ) || Has( "decal" ) || Has( "glass" ) && !Has( "tube" ) || Has( "_alpha" ) || bucket is 1 or 2);
		m.TwoSided = m.AlphaTest || Has( "cloth" ) && !person;
		m.CornersFade = Has( "decal" );
		if ( Has( "weapon" ) )
		{
			// Its second layer is rust, or splinters for wood, and nobody's guns are in that state here. Wood has only how light it is, and is dyed like clothes are.
			m.Over = null;
			if ( m.Diffuse == "w_blank_ab" ) m.Palette = Steel;
			else if ( m.Palette is not null ) m.Rows = (0, 0, 0);
		}
	}

	/// <summary>What the end of a texture's name says it's for. A few of the game's models have theirs in the wrong places, but never called wrongly.</summary>
	public static char RoleOf( string texture )
	{
		var end = texture.LastIndexOf( '_' );
		return end < 0 ? ' ' : texture.AsSpan( end + 1 ) switch { "ab" or "abal" or "al" or "ct" or "d" => 'c', "nm" or "n" => 'n', "ma" => 's', "mb" or "mc" or "wrinkle" or "wrinklemask" or "bloodmask" or "ct" or "fur" => 'o', _ => ' ' };
	}
}
