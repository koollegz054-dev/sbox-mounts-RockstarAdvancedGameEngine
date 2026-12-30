using RageMounts.Core.Graphics;
using RageMounts.Core.Weapons;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>What somebody does when there's trouble: run, hit back, draw a gun of their own, or uphold the law.</summary>
internal enum Temper { Meek, Brave, Armed, Gang, Law }

/// <summary>Who'd fight and what with, going by what each game calls its people.</summary>
internal static class Tempers
{
	static readonly string[] FiveLaw = ["s_m_y_cop", "s_f_y_cop", "s_m_y_hwaycop", "s_m_y_sheriff", "s_f_y_sheriff", "s_m_y_ranger", "s_f_y_ranger", "s_m_y_swat", "s_m_m_fibsec", "s_m_m_fiboffice", "s_m_m_snowcop", "csb_cop"];
	static readonly string[] GtaLaw = ["m_y_cop", "m_m_fatcop_01", "m_y_strooper", "m_y_swat", "m_m_fbi", "m_y_nhelipilot"];
	static readonly string[] RdrLaw = ["law_", "arm_", "misc_policeman", "anc_marshaldeputy", "com_marshal"];
	static readonly string[] RedLaw = ["s_m_m_ambientblwpolice", "s_m_m_ambientlaw", "s_m_m_dispatch", "s_m_m_marshalls", "s_m_m_pinlaw", "s_m_m_tumdeputies", "s_m_m_army", "s_m_y_army", "cs_rhodeputy", "cs_strdeputy", "cs_strsheriff", "cs_sheriff", "cs_pinkertongoon"];
	static readonly string[] RdrGangs = ["gan_", "crm_", "anc_billsgang", "anc_mullergang", "anc_outlaw"];

	static bool Any( string name, string[] starts ) => starts.Any( x => name.StartsWith( x, StringComparison.OrdinalIgnoreCase ) );

	public static bool IsLaw( RageGameMount host, string name ) => name is not null && Any( name, host.Game switch { RageGame.GtaIv => GtaLaw, RageGame.GtaV => FiveLaw, RageGame.Rdr2 => RedLaw, _ => RdrLaw } );

	/// <summary>GTA IV's gangs are called something like m_y_grus_lo_01, and GTA V's g_m_y_lost_01.</summary>
	static bool IsGang( RageGameMount host, string name ) => host.Game == RageGame.Rdr1 ? Any( name, RdrGangs ) : host.Game is RageGame.GtaV or RageGame.Rdr2 ? Any( name, ["g_"] )
		: name.Length > 8 && name[0] is 'm' or 'M' && name[4] is 'g' or 'G' && name[3] == '_' && name[8] == '_';

	/// <summary>Whose side they're on, so friends can tell each other.</summary>
	public static string Side( string name ) => name.Split( '_' ) is { Length: > 2 } parts ? parts[0].Length == 1 ? parts[2] : parts[1] : name;

	/// <summary>Different people of the same kind don't all do the same.</summary>
	public static Temper Of( RageGameMount host, string name )
	{
		if ( name is null || host is null ) return Temper.Meek;
		if ( IsLaw( host, name ) ) return Temper.Law;
		if ( IsGang( host, name ) ) return Temper.Gang;
		if ( host.IsWoman( name ) || name.Contains( "old", StringComparison.OrdinalIgnoreCase ) ) return Temper.Meek;
		var luck = Game.Random.Float();
		// Half the frontier carries a gun
		return host.Game is RageGame.Rdr1 or RageGame.Rdr2 ? luck < 0.4f ? Temper.Armed : luck < 0.6f ? Temper.Brave : Temper.Meek : luck < 0.34f ? Temper.Brave : Temper.Meek;
	}

	/// <summary>What they carry, out of what their game has.</summary>
	public static WeaponSpec Weapon( RageGameMount host, string name, int level = 0 )
	{
		var luck = Game.Random.Float();
		string[] wanted = host.Game == RageGame.GtaV
			? name.Contains( "swat", StringComparison.OrdinalIgnoreCase ) || Any( name, ["s_m_y_marine", "s_m_y_blackops", "s_m_m_marine"] ) ? ["w_ar_carbinerifle", "w_sb_smg"]
				: IsLaw( host, name ) ? [level >= 2 && luck < 0.3f ? "w_sg_pumpshotgun" : "w_pi_pistol", "w_pi_pistol"]
				: [luck < 0.55f ? "w_pi_pistol" : luck < 0.75f ? "w_sb_microsmg" : luck < 0.85f ? "w_sg_sawnoff" : "w_ar_assaultrifle", "w_pi_pistol"]
			: host.Game == RageGame.Rdr2 ? [luck < 0.5f || !IsLaw( host, name ) && !IsGang( host, name ) ? "w_revolver_cattleman" : luck < 0.85f ? "w_repeater_carbine" : "w_shotgun_pump", "w_revolver_cattleman"]
			: host.Game == RageGame.GtaIv
			? name.Contains( "swat", StringComparison.OrdinalIgnoreCase ) ? [luck < 0.6f ? "w_mp5" : "w_m4", "w_mp5"]
				: name.Contains( "fbi", StringComparison.OrdinalIgnoreCase ) ? [luck < 0.7f ? "w_m4" : "w_mp5", "w_m4"]
				: IsLaw( host, name ) ? [level >= 2 && luck < 0.3f ? "w_pumpshot" : "w_glock", "w_glock"]
				: [luck < 0.55f ? "w_glock" : luck < 0.75f ? "w_uzi" : luck < 0.85f ? "w_pumpshot" : "w_eagle", "w_glock"]
			: Any( name, ["arm_", "law_mexcorrupt"] ) ? [luck < 0.6f ? "rifle_springfield" : "revolver_cattleman", "revolver_cattleman"]
				: IsLaw( host, name ) || IsGang( host, name ) ? [luck < 0.5f ? "revolver_cattleman" : luck < 0.85f ? "repeater_" : "shotgun_", "revolver_cattleman"]
				: ["revolver_cattleman"];
		foreach ( var start in wanted )
			if ( host.Weapons.Values.Where( x => x.Model.StartsWith( start, StringComparison.OrdinalIgnoreCase ) && x.Gun && !x.Title.Contains( '(' ) ).OrderBy( x => x.Damage ).FirstOrDefault() is { } found ) return found;
		return host.Weapons.Values.FirstOrDefault( x => x.Kind == WeaponKind.Pistol );
	}
}
