using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core;

namespace RageMounts.Rdr2;

/// <summary>
/// Two thousand pieces of Red Dead Redemption 2's map come and go as its story does: camps, shops that shut at night, a mansion
/// before and after it burns down. Only the game's scripts know which are there when. The original list supplies defaults where no later variant is indexed.
/// </summary>
internal static class Start8
{
	const string All = """
		val_01_light_default val_02_default_bank val_02_default_gun val_02_default_hotel val_02_default_law val_03_default_doc val_03_default_gen val_03_default_jail val_03_default_rent val_03_default_rest
		val_03_default_sal val_genstore_open val_07_ml_open val_butcher_day val_05_graves val_jail_walla val_06_auchouse_int des_val_sheriff_start str_butcher_day str_03_mayorshouse_int strawberry_dr_milo
		str_01_res03_st0 des_str_jail_start swc_01_bridge_regular rho_butcher_day rho_03_dressing rho_04_fenceshop_milo rhobank_ext_walla rho_01_gin_stack01 rho_slumhouse_01_sp_noint sdn_market_dressing
		sdn_market_saltedmeats_dressing sdn_slm_mrk_market_items new_com_02_theatre_open new_com_07_hotel new_com_07_3rdfloorhotel new_com_07_gambling_milo new_fern_06_doctor_open new_fern_06_doctor_milo
		new_frn_03_gallery_open new_frn_03_gallery_milo new_mrk_04_market new_pie_03_docks new_pie_03_woodpiles new_pie_03_restarea new_pie_04_props_docks new_pie_04_props_formyart new_pie_04_formyart
		new_pie_static_train new_boats_mooring_01 new_boats_mooring_02 new_boats_mooring_03 new_slm_cem_props02_open new_slm_cem_mos_default p_door_new_pie_1_open new_gar_gala_balcony_low
		new_man_gala_gate_closed bra_01 bra_mansion_01 bra_mansion_01_lights bra_mansion_int_01 bra_mansion_shutters_main bra_props_regular_01 bra_props_regular_02 bra_veg_normal01 bra_veg_normal02
		bra_crops_regular_01 bra_crops_regular_02 bra_crops_regular_03 bra_crops_regular_04 bra_crops_regular_05 bra_crops_regular_06 bra_crops_regular_07 bra_crops_regular_08 bra_crops_regular_09
		cal_tobacco_clean cal_tobacco_clean_int brt2_tobacco_pre_fire p_13_brt2_tobacco_pre_fire adl_winter01_house adl_winter01_houseinterior ann_04_settlers_regular_milo ann_05_house app_p_camp_01
		app_p_campprops_01 app_p_stables_01 app_p_loader_stage1 app_p_foreman01 n_07p_loader_stage1_veg n_07p_foreman01_veg n_07p_camp_01_veg n_07p_appevent_treesfull01 n_07p_appevent_treesfull02
		n_07p_appevent_treesfull03 bee_01_shack_stage01 bee_01_silo_stage01 bee_01_barn_stage01 bee_01_chimney_stage01 bee_01_ent_stage01 bee_01_fence_stage01 bee_01_gazebo_stage01 bee_01_rocksa_st1
		bee_01_rocksb_st1 bee_01_debris_st1 p_06_bee_crop_pre p_06p_bee_barn_veg_pre p_06p_bee_house_veg_pre p_06p_bee_crop_veg_pre p_06p_bee_veg_st1a p_06p_bee_veg_st1b p_06p_bee_veg_st1c p_08_regular
		p_08_p_regular p_11_clm_terrain_pre p_11p_clm_pre1_veg cen_rrcamp_railbuffer01 cen_rrcamp_shack cen_rrcamp_traincrew1 cen_rrcamp_traincrew1_extra cen_camp_veg_01 cen_stage_1_veg cor_01_factory
		cor_01_factory_milo cor_derrick cor_derricks_factory cor_workers01_workers com_muleshed com_muleshed_interior com_muleshed_props cro_house_milo pro_mansion_int_milo pro_barn_int_milo
		pro_wrkshp_int_milo pro_01_rrch2_fencenotbroke pro_abigail_props cas_stage01 cas_stage01_supplies cas_stagecamp hso_p_camp_01 hso_arthur_mid hso_bill_mid hso_dutch_mid hso_dutch_mid_open hso_john_mid
		hso_lady_mid hso_pearson_mid hso_strauss_mid hso_misctent_mid hso_marstont_mid_open hso_normal_seats hso_tableseats hso_dominoes_seats hso_poker_seats hso_chickencoop hso_clothesline hso_lantern
		hso_barrel_01 hso_cashbox hso_upg_arthur_chest_default hso_upg_arthur_table_default n_09p_hso_running_veg lak_bunkhouse_standard lak_hidout_trapclosed lak_hidout_candleon sha_ext_shutters_normal
		din_barn_windowopen dow_01_shutteropen shutter_open tax_shutters_opened lof_01_dr_closed lon_01_doorsclosed luc_01_dr_closed arm03_closed arm_01_scarletfever arm_02_scarletfever arm_03_scarletfever
		arm_04_scarletfever arm_05_scartletfever bla_civic_props_regular bla_butcher_base bla_butcher_day abe_exterior_lights_on cat_ext_lights_on des_trn3_bridge_start des_guarma3_tower_start
		des_mob1_fence_start des_mob3_trolley_start des_wnt1_cabin_collapse_start des_utp2_rvrbed_str des_utp2_treefall_imap_start des_smg2_fortwall_start des_ntv3_fort_start des_ntv3_rail_break_start
		des_fus1_boilerhouse_start des_gry1_still des_treefall_accident_start des_ntvs2_treefall_start des_ntvs2_treefall_top_start dis_alchemist agu_02_tower the_01_gates_open the_01_boat_ipl
		the_01_boat_int_ipl tan_01_stage00 tan_01_stage00_int roc_01_garden01_nice i_15_roc_garden01_nice j_15p_garden01_nice l_05p_ladderup mer_stage01_grays01 k_12p_carvedface_00 n_1114_watertower01_default
		grh_manure_static wap_rainsfalls_base wap_rainsfalls_open sis_tower_sp_interiors sis_01_int_plug ftr_fence_up ftr_props_a1 i_12_native_01 ser_grandkr_railnormal str_03_p_millwindow_a
		str_03_p_millwindow_b str_03_p_millwindow_c str_03_p_millwindow_d dis_tal_circus_ipl dis_tal_mailwagon_ipl dis_grz_witch_ipl dis_grz_witchtree_ipl dis_bgv_conestoga dis_roa_coach_ipl
		dis_rio_oilprospector dis_hen_chinese_ipl dis_scm_ipl dis_grz_00_frozencamp01 dis_grz_00_frozencamp02 dis_grz_00_frozencamp03 dis_grz_00_frozencamp04 dis_tal_corpsepit_ipl new_com_05_poster_ghastly
		""";

	/// <summary>A piece can have others of the same name that are for seeing it from afar, or that say what it hides.</summary>
	static readonly string[] Along = ["", "_lod", "_slod", "_occ", "_occlusion"];

	// Use only stages that exist in this installation. Retain the base piece if no
	// replacement can be found, except for the temporary occupied camp.
	public static HashSet<uint> Epilogue( HashSet<uint> available )
	{
		var result = new HashSet<uint>( Pieces );
		void Select( string before, params string[] after )
		{
			var next = after.FirstOrDefault( x => available.Contains( RageHash.Of( x ) ) );
			if ( next is null ) return;
			foreach ( var suffix in Along )
			{
				result.Remove( RageHash.Of( before + suffix ) );
				result.Add( RageHash.Of( next + suffix ) );
			}
		}
		foreach ( var piece in All.Split( [' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries ) )
		{
			if ( piece.StartsWith( "hso_" ) || piece == "n_09p_hso_running_veg" )
				foreach ( var suffix in Along ) result.Remove( RageHash.Of( piece + suffix ) );
			if ( piece.StartsWith( "bee_" ) && piece != "bee_01_shack_stage01" && piece.EndsWith( "_stage01" ) )
				Select( piece, Enumerable.Range( 2, 8 ).Reverse().Select( i => $"{piece[..^2]}{i:00}" ).ToArray() );
			if ( piece.StartsWith( "p_06" ) && piece.EndsWith( "_pre" ) ) Select( piece, piece[..^4] + "_post" );
		}
		Select( "bee_01_shack_stage01", "bee_01_house_stage05", "bee_01_house_stage04", "bee_01_house_stage03" );
		Select( "bra_mansion_01", "bra_mansion_burned", "bra_mansion_burnt", "bra_mansion_02" );
		if ( !result.Contains( RageHash.Of( "bra_mansion_01" ) ) )
			foreach ( var piece in new[] { "bra_mansion_01_lights", "bra_mansion_int_01", "bra_mansion_shutters_main" } )
				foreach ( var suffix in Along ) result.Remove( RageHash.Of( piece + suffix ) );
		Select( "des_trn3_bridge_start", "des_trn3_bridge_repaired", "des_trn3_bridge_end" );
		return result;
	}

	public static readonly HashSet<uint> Pieces = [.. All.Split( [' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries ).SelectMany( x => Along.Select( y => RageHash.Of( x + y ) ) )];
}
