using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Graphics;

/// <summary>
/// What GTA V calls the ways it draws surfaces. Its files only have the names' hashes, and what they're called says most of
/// what there is to know about them.
/// </summary>
internal static class Shaders7
{
	const string All = """
		albedo_alpha blend_2lyr cable cloth_default cloth_normal_spec cloth_normal_spec_tnt cloth_spec_alpha clouds_altitude clouds_anim clouds_animsoft
		clouds_fast clouds_fog clouds_soft cpv_only cutout_fence cutout_fence_normal cutout_hard decal decal_amb_only decal_diff_only_um decal_dirt
		decal_emissive_only decal_emissivenight_only decal_glue decal_normal_only decal_normal_spec_um decal_shadow_only decal_spec_only decal_tnt default
		default_detail default_spec default_terrain_wet default_tnt default_um distance_map emissive emissive_additive_alpha emissive_additive_uv_alpha
		emissive_clip emissive_speclum emissive_tnt emissivenight emissivenight_geomnightonly emissivestrong glass glass_breakable glass_displacement
		glass_emissive glass_emissivenight glass_env glass_normal_spec_reflect glass_pv glass_pv_env glass_reflect glass_spec grass grass_batch grass_fur
		grass_fur_mask minimap mirror_crack mirror_decal mirror_default normal normal_cubemap_reflect normal_decal normal_decal_pxm normal_decal_pxm_tnt
		normal_decal_tnt normal_detail normal_detail_dpm normal_diffspec normal_diffspec_detail normal_diffspec_detail_dpm normal_diffspec_detail_dpm_tnt
		normal_diffspec_detail_tnt normal_diffspec_tnt normal_pxm normal_pxm_tnt normal_reflect normal_reflect_decal normal_spec normal_spec_batch
		normal_spec_cubemap_reflect normal_spec_decal normal_spec_decal_detail normal_spec_decal_nopuddle normal_spec_decal_pxm normal_spec_decal_tnt
		normal_spec_detail normal_spec_detail_dpm normal_spec_detail_dpm_tnt normal_spec_detail_dpm_vertdecal_tnt normal_spec_detail_tnt normal_spec_dpm
		normal_spec_emissive normal_spec_pxm normal_spec_pxm_tnt normal_spec_reflect normal_spec_reflect_decal normal_spec_reflect_emissivenight
		normal_spec_tnt normal_spec_um normal_spec_wrinkle normal_terrain_wet normal_tnt normal_um normal_um_tnt parallax parallax_specmap ped ped_alpha
		ped_cloth ped_cloth_enveff ped_decal ped_decal_decoration ped_decal_exp ped_decal_nodiff ped_default ped_default_cloth ped_default_enveff
		ped_default_mp ped_default_palette ped_emissive ped_enveff ped_fur ped_hair_cutout_alpha ped_hair_spiked ped_nopeddamagedecals ped_palette ped_wrinkle
		ped_wrinkle_cloth ped_wrinkle_cloth_enveff ped_wrinkle_cs ped_wrinkle_enveff ptfx_model radar reflect reflect_decal silhouettelayer sky_system spec
		spec_decal spec_reflect spec_reflect_decal spec_tnt spec_twiddle_tnt terrain_cb_4lyr terrain_cb_4lyr_2tex terrain_cb_w_4lyr terrain_cb_w_4lyr_2tex
		terrain_cb_w_4lyr_2tex_blend terrain_cb_w_4lyr_2tex_blend_lod terrain_cb_w_4lyr_2tex_blend_pxm terrain_cb_w_4lyr_2tex_blend_pxm_spm
		terrain_cb_w_4lyr_2tex_pxm terrain_cb_w_4lyr_cm terrain_cb_w_4lyr_cm_pxm terrain_cb_w_4lyr_cm_pxm_tnt terrain_cb_w_4lyr_cm_tnt terrain_cb_w_4lyr_lod
		terrain_cb_w_4lyr_pxm terrain_cb_w_4lyr_pxm_spm terrain_cb_w_4lyr_spec terrain_cb_w_4lyr_spec_int terrain_cb_w_4lyr_spec_int_pxm
		terrain_cb_w_4lyr_spec_pxm trees trees_lod trees_lod2 trees_lod_tnt trees_normal trees_normal_diffspec trees_normal_diffspec_tnt trees_normal_spec
		trees_normal_spec_tnt trees_shadow_proxy trees_tnt vehicle_badges vehicle_basic vehicle_blurredrotor vehicle_blurredrotor_emissive vehicle_cloth
		vehicle_cloth2 vehicle_cutout vehicle_dash_emissive vehicle_dash_emissive_opaque vehicle_decal vehicle_decal2 vehicle_detail vehicle_detail2
		vehicle_emissive_alpha vehicle_emissive_opaque vehicle_generic vehicle_interior vehicle_interior2 vehicle_licenseplate vehicle_lightsemissive
		vehicle_lightsemissive_siren vehicle_mesh vehicle_mesh2_enveff vehicle_mesh_enveff vehicle_paint1 vehicle_paint1_enveff vehicle_paint2
		vehicle_paint2_enveff vehicle_paint3 vehicle_paint3_enveff vehicle_paint3_lvr vehicle_paint4 vehicle_paint4_emissive vehicle_paint4_enveff
		vehicle_paint5_enveff vehicle_paint6 vehicle_paint6_enveff vehicle_paint7 vehicle_paint7_enveff vehicle_paint8 vehicle_paint9 vehicle_shuts
		vehicle_tire vehicle_tire_emissive vehicle_track vehicle_track2 vehicle_track2_emissive vehicle_track_ammo vehicle_track_emissive vehicle_track_siren
		vehicle_vehglass vehicle_vehglass_inner water_fountain water_poolenv water_river water_riverfoam water_riverlod water_riverocean water_rivershallow
		water_shallow water_terrainfoam weapon_emissive_tnt weapon_emissivestrong_alpha weapon_normal_spec_alpha weapon_normal_spec_cutout_palette
		weapon_normal_spec_detail_palette weapon_normal_spec_detail_tnt weapon_normal_spec_palette weapon_normal_spec_tnt
		""";

	static readonly Dictionary<uint, string> names = All.Split( [' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries ).ToDictionary( RageHash.Of );

	public static string NameOf( uint hash ) => names.GetValueOrDefault( hash ) ?? $"0x{hash:x8}";

	/// <summary>Shadows of things that are drawn otherwise, outlines, and wear that only shows once something happens.</summary>
	static readonly HashSet<string> unseen = ["decal_shadow_only", "trees_shadow_proxy", "silhouettelayer", "decal_amb_only", "decal_normal_only", "decal_spec_only", "minimap", "radar", "distance_map"];

	/// <param name="bucket">When it's drawn: 0 with everything solid, 1 with what can be seen through, 2 on top of something, 3 with what has holes, 6 with water.</param>
	/// <param name="order">
	/// For hair, which of its layers it is. The first is the hair itself. The others are a shell around it, bigger than it
	/// and without any strands, that the game blurs the outline and works out shadows with.
	/// </param>
	public static void Classify( RageMaterial m, int bucket, float order = 0 )
	{
		var name = m.Shader;
		bool Has( string part ) => name.Contains( part, StringComparison.Ordinal );
		m.Unseen = unseen.Contains( name ) || Has( "hair" ) && order > 0.5f;
		m.Glows = Has( "emissive" ) && !name.StartsWith( "vehicle_", StringComparison.Ordinal );
		m.AtNight = Has( "emissivenight" );
		// What people, cars and guns are drawn with keeps other things at the corners
		m.Shaded = !name.StartsWith( "ped", StringComparison.Ordinal ) && !name.StartsWith( "vehicle", StringComparison.Ordinal ) && !name.StartsWith( "weapon", StringComparison.Ordinal );
		m.ShadedByFourth = name.StartsWith( "trees", StringComparison.Ordinal );
		m.Water = name.StartsWith( "water_", StringComparison.Ordinal ) && !Has( "foam" ) && !Has( "fountain" );
		// The game grows this one's grass out of it. What's left without that is ground, which ends where its corners say.
		var fur = name.StartsWith( "grass_fur", StringComparison.Ordinal );
		var leaves = m.ShadedByFourth || name.StartsWith( "grass", StringComparison.Ordinal ) && !fur;
		m.AlphaTest = !fur && (leaves || Has( "cutout" ) || Has( "hair" ) || Has( "fence" ) || bucket == 3);
		m.Transparent = !m.AlphaTest && !m.Water && (fur || Has( "decal" ) || Has( "glass" ) || Has( "_alpha" ) || bucket is 1 or 2);
		// What people wear has an inside of its own, which would show through the outside
		m.TwoSided = leaves || Has( "hair" ) || Has( "cloth" ) && !name.StartsWith( "ped_", StringComparison.Ordinal ) || Has( "fence" ) || Has( "cutout" );
		m.CornersFade = fur || Has( "decal" );
		// Hair ends in strands thinner than a dot, which a hard edge would eat
		if ( Has( "hair" ) ) (m.CutAt, m.Soft, m.Hair) = (0.35f, 1.6f, true);
	}
}
