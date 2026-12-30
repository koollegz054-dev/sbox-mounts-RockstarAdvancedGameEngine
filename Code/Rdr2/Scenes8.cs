using System;

namespace RageMounts.Rdr2;

/// <summary>
/// What the cutscenes of Red Dead Redemption 2 are called. The game only has the hashes of these, so without a list there'd be no
/// telling what's what. "int" is how a mission begins, "mcs" is in the middle of one, and "ext" is how it ends.
/// </summary>
internal static class Scenes8
{
	public static readonly string[] All = """
		bou1_ext bou1_mcs1 bou1_mcs2 brt1_ext brt1_int brt1_mcs2 brt1_mcs3 brt1_mcs_1 brt2_int brt2_mcs1 brt3_ext brt3_int brt3_mcs2 cabll_crob3_int cachr_ext
		cachr_hnt2 cachr_int cachr_mcs1 cachr_mcs2 cajav_fsh1_int cajav_fsh1_mcs1 cakie_fsh2 calen_fff1 calny_crob4_ext calny_crob4_int camch_crob1_ext camch_crob2
		caprs_hnt6_ext caprs_hnt6_int casen_crob2_int catll_dmno1 caunc_rust2_ext caunc_rust2_int ccmrb_ext cctll_ext crn1_ext crn1_int crn1_mcs1 crn1_mcs2 dst5_ext
		dst5_ext2 dst5_int dst5_mcs1 dst5_mcs3 fin1_ext fin1_ext2 fin1_int fin1_mcs1 fin1_mcs10 fin1_mcs11 fin1_mcs2 fin1_mcs3 fin1_mcs4 fin1_mcs5 fin1_mcs6 fin1_mcs7
		fin1_mcs8 fin1_mcs9 fin2_ext_p0p1 fin2_ext_p10 fin2_ext_p11 fin2_ext_p12 fin2_ext_p13 fin2_ext_p15 fin2_ext_p16 fin2_ext_p17 fin2_ext_p18 fin2_ext_p19
		fin2_ext_p2 fin2_ext_p3 fin2_ext_p4 fin2_ext_p5 fin2_ext_p6 fin2_ext_p8 fin2_ext_p9 fin2_int fin2_mcs1 fin2_mcs2 fin2_mcs3 fin2_mcs4 fud1_ext fud1_mcs1
		fud1_mcs2 fud1_mcs3 fus1_ext fus1_int fus1_mcs1 fus1_mcs2 fus2_ext fus2_mcs3 gng1_ext gng1_int gng1_mcs1 gng2_ext gng2_int gng2_mcs1 gng2_mcs2 gng2_mcs3
		gng3_ext gng3_ext2 gng3_int gng3_mcs1 gng3_mcs2 gng3_mcs3 gng3_mcs4 gry1_ext gry1_ext2 gry1_int gry2_ext gry2_int gry2_mcs2 gry3_ext gry3_int gua1_ext
		gua1_int gua2_ext gua2_int gua2_mcs2 gua3_ext gua3_int gua3_mcs1 gua3_mcs2 gua3_mcs3 gua3_mcs5 ind1_ext ind1_extb ind1_int ind1_mcs2 ind1_mcs3 ind1_mcs4
		ind1_mcs5 ind1_mcs6 ind1_mcs_1 ind3_ext ind3_int ind3_mcs1 ind3_mcs2 ind3_mcs3 ind3_mcs4 ind3_mcs5 ind3_mcs7 ind3_mcs8 jbo10_ext jbo11_ext jbo1_ext jbo2_ext
		jbo3_ext jbo4_ext jbo5_ext jbo6_ext jbo7_ext jbo8_ext jbo9_ext lar1_mcs1 lar1_mcs2 lcmp_int lsemr_mcs1 lshnt2_mcs1 lshss_mcs1 lsmin_ext lsmin_int lsmin_mcs1
		lssol_ext lssol_int mar1_ext mar1_int mar1_mcs2 mar1_mcs3 mar1_mcs4 mar24_ptl mar2_ext mar2_int mar2_mcs2 mar2_mcs3 mar2_mcs4 mar4_ext mar4_int mar4_mcs1
		mar4_mcs2 mar4_mcs4 mar5_int mar5_mcs1 mar5_mcs10 mar5_mcs11 mar5_mcs12 mar5_mcs14 mar5_mcs2 mar5_mcs4 mar5_mcs5 mar5_mcs7 mar5_mcs8 mar6_rsc3 mar7_ext
		mar7_int mar7_mcs1 mar7_mcs2 mar7_mcs3 mar8_ext mar8_int mar8_mcs2 mob1_ext mob1_int mob1_mcs2 mob1_mcs3 mob1_mcs3a mob1_mcs_1 mob2_ext mob2_ext2 mob2_int
		mob2_mcs_1 mob3_ext mob3_int mob3_mcs1 mob3_mcs2 mob4_ext mob4_int mob4_mcs1 mob4_mcs2 mob5_ext mob5_int mry1_ext mry1_int mry1_mcs1 mry1_mcs2 mry1_mcs3
		mry1_mcs4 mry3_ext mry3_int mry3_mcs1 mry3_mcs2 mud1_ext mud1_int mud1_mcs5 mud1_mcs_2a mud1_mcs_2b mud2_ext mud2_int mud2_mcs_1 mud3_ext mud3_int mud3_mcs2
		mud3_mcs3 mud3b_ext mud3b_int mud3b_mcs1 mud3b_mcs2 mud4_int mud4_mcs2 mud4_mcs3 mud4_mcs4 mud5_ext mud5_int mud5_mcs1 mud5_mcs2 mud5_mcs3 nbd1_ext nbd1_int
		nbd1_mcs2 nbd1_mcs3 nbd1_mcs5 nts1_ext nts1_int nts1_mcs1 nts1_mcs4 nts2_ext nts2_int nts2_mcs1 nts2_mcs2 nts2_mcs3 nts2_mcs4 nts3_ext nts3_int nts3_mcs0
		nts3_mcs1 nts3_mcs2 ntv1_ext ntv1_int ntv2_ext ntv2_int ntv2_mcs1 ntv2_mcs3 ntv3_ext ntv3_int ntv3_mcs1 ntv3_mcs2 ntv3_mcs3 ntv3_mcs4 ntv3_mcs5 ntv3_mcs6
		ntv3_mcs7 odr1_ext odr1_int odr1_mcs1 odr3_ext odr3_ext2 odr3_int odr3_mcs1 odr3_mcs2 odr4_ext odr4_int prhm6_ext prhm6_int prhma_mcs1 prhmls_mcs1 prhmr_mcs1
		prhmr_mcs2 prhmr_mcs3 prhmr_mcs5 prhmr_mcs6 ptl_mcs1 ptl_mcs2 ptl_mcs3 ptl_mcs4 ptl_mcs5 rabi1_rsc2 rabi1_rsc4 rabi1_rsc_1 rabi21_int rabi21_mcs1 rabi2_rsc1
		rabi2_rsc1b rabi2_rsc2 rabi3_rsc1 rabi3_s1_ext rabi3_s1_extb rabi3_s1_mcs1 rabi3_s1_mcs2 rabi3_s1_mcs4 rbch1_rsc1 rbch1_rsc2 rbch1_rsc4 rbch1_rsc6
		rbch1_rsc6_ptl rbch2_rsc1 rbch2_rsc11 rbch2_rsc3 rbch2_rsc5 rbch3_rsc1 rbdul_mcs1 rbnp1_rc1 rbnp1_rc2 rbnp1_rc3 rbnp1_s2_ext rbnp1_s2_mcs1 rbnp1_s2_mcs2
		rbnp2_s1_ext rbnp2_s1_int rbnp2_s1_mcs1 rbnp2_s1_mcs2 rbsos_int rbwcg_rc1 rbwcg_rc2 rbwcg_rc3 rbwcg_rc4 rbwcg_rc5 rcal_rc1 rcal_rc2 rcal_rc3 rcal_rc4
		rcal_s3_int rccig_rsc1 rcdin_rsc1 rcdin_rsc2 rcexo_rsc1 rcexo_rsc2 rcexo_rsc3 rcexo_rsc4 rcexo_rsc5 rcexo_rsc6 rcfsh_ext rcfsh_rsc1 rcfsh_rsc2 rcfsh_rsc3
		rchnt1_ext rchnt1_int rchnt1_mcs1a rchnt1_mcs1b rchnt1_mcs2 rchnt1_mcs3 rchnt1_mcs4 rchrb_rc1 rchrb_rc2 rchrb_s1_ext rchrb_s1_mcs1 rckpt_s1_ext rckpt_s1_int
		rckpt_s2_ext rckpt_s2_int rckpt_s2_mcs1 rcld2_rsc1 rcldn_rsc1 rcldn_rsc3 rcldn_rsc4 rcldn_rsc6 rcldn_rsc_5 rcmp_int rcmp_mcs1 rcrkf_rsc1 rcrkf_rsc2
		rcrle_s1_int rcrle_s2_ext rctxd_rsc1 rctxd_rsc2 rdopn_rsc_1 rdopn_rsc_1a rdopn_rsc_2 rdown_rsc2 rdown_rsc_1 rdown_rsc_3 rdown_rsc_4 rdst2_rsc2 rdst2_rsc3
		rdst2_rsc_1 rdst6_rsc1 rdst6_rsc1b rdst6_rsc3 rdtc1_rsc2 rdtc1_rsc4 rdtc1_rsc5 rdtc1_rsc6 rdtc1_rsc_1 rdtc2_rsc1 rdtc2_rsc3a rdtc2_rsc4 rdtc3_rsc1 rdtc3_rsc2
		rdtc3_rsc3 rdtc3_rsc4 rdtc3_rsc5 rdtc3_rsc5b redw0_rsc_1 redw2_rsc_1 redw2_s1_ext redw2_s1_mcs1 redw2_s2_ext redw2_s2_int redw2_s2_mcs1 reth_int rev1_ext
		rev1_mcs1 rev1_mcs3 rfma_rc1 rfma_rc2 rfma_rc4 rfma_rc6 rfma_rc7 rfud2_rsc_2 rgng0_rsc1 rgng0_rsc2 rgng0_s2_int rgun1_s1_int rgun1_s2_mcs1 rgun1_s2_mcs2
		rgun2_s1_mcs1 rgun3_s1_mcs1 rgun5_s1_ext rgun5_s1_int rgun5_s1_mcs1 rhlp2_rsc1 rhlp2_rsc2 rhlp2_rsc3 rhlp2_rsc4 rhmr0_int1 rhmr0_mcs1 rhmr0_mcs2 rhmrb_rsc1
		rhntn_s1_ext rhntn_s1_int rhntn_s1_mcs1 rhntn_s2_ext rhntn_s2_int rhntn_s4_int rhntn_s5_mcs1 rhntn_s6_int rjck2_rsc1 rjck2_rsc2 rjck2_rsc3 rjck2_rsc5
		rktty_s1_int rktty_s2_ext rktty_s3_ext rktty_s3_int rktty_s3_mcs1 rktty_s4_mcs1 rktty_s5_int rmasn_rc1 rmasn_rc2 rmasn_rc3 rmasn_rc4 rmasn_rc5 rmasn_rc6
		rmasn_rc7 rmasn_rc8 rmasn_rc9 rmayr_s1_ext rmayr_s1_int rmayr_s1_mcs1 rmayr_s1_mcs2 rmayr_s2_int rmayr_s3_ext rmayr_s3_mcs1 rmayr_s4_int rmayr_s4_mcs1
		rmayr_s4_mcs2 rmllr_rc1 rmllr_rc2 rmllr_rc2a rmllr_rc5 rmllr_rc6 rmnr1_rsc1 rmnr1_rsc2 rmnr1_rsc4 rmry0b_rsc1 rmud3_s1_int rmud3_s2_int rmud3_s3_int
		rmud3_s3_int2 rnatv_s1_int rnatv_s2_ext rnatv_s2_int robt_s1_ext robt_s1_int robt_s1_mcs1 robt_s1_mcs2 robt_s2_ext robt_s2_int robt_s3_ext robt_s3_int
		robt_s3_mcs1 roddf_s1_ext roddf_s1_int roddf_s2_ext roddf_s2_int rprsn_ext rprsn_rsc_1 rprsn_rsc_2 rrfa_s1_int rrtl_rc_1 rrtl_rc_4 rrtl_rc_5 rrtl_rc_6
		rrtl_s3_ext rrvrd_rsc_1 rsad1_rsc1 rsad1_rsc4 rsklr_s1_ext rslvc_s1_int rslvc_s2_mcs1 rslvc_s3_int rstr1_rsc_1 rstr2_rsc_1 rstr3_rsc1 rstr3_rsc2 rwarv_s1_ext
		rwarv_s1_int rwarv_s2_ext rwarv_s2_int rwarv_s3_ext rwarv_s3_int rwarv_s3_mcs1 rwarv_s4_int rwarv_s4_mcs1 rxcf1_rsc1 rxcf1_rsc4 sad2_ext sad2_int sad3_ext
		sad3_int sad3_mcs1 sad3_mcs2 sad3_mcs3 sad3_mcs4 sad3_mcs5 sad4_ext sad4_int sad4_mcs1 sad4_mcs2 sad5_ext sad5_int sal1_ext sal1_int sal1_mcs1 sal1_mcs2
		sal1_mcs3 sal1_mcs4 sen1_ext sen1_int smg2_ext smg2_int smg2_mcs2 smg2_mcs3 smg2_mcs4 sus1_ext sus1_int sus1_mcs1 tre1_ext tre1_mcs0 tre1_mcs1 tre1_mcs2
		trn1_ext trn1_int trn1_mcs1 trn1_mcs2 trn2_ext trn2_int trn2_mcs1 trn3_ext trn3_int trn3_mcs1 trn3_mcs2 trn4_ext trn4_int trn4_mcs1 trn4_mcs2 trn4_mcs3
		trn4_mcs4 utp1_ext utp1_int utp1_mcs_1 utp1_mcs_1a utp2_ext utp2_int utp2_mcs1 utp2_mcs2 wnt1_ext wnt1_int_cabin wnt1_int_wagon wnt1_mcs1 wnt1_mcs2 wnt2_ext
		wnt2_int wnt2_mcs_2 wnt4_ext2 wnt4_int wnt4_mcs7 wnt4_mcs_3 wnt4_mcs_5 wnt4_mcs_6
		""".Split( [' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries );
}
