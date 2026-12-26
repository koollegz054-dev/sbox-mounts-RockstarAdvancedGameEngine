using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Cutscenes;

/// <summary>
/// RDR1's cutscenes call characters by what they are, as "gang_indianraider_hard02", and their files are named
/// differently, as "gan_dutchs_h_02". These are the rules that connect them. Anything they suggest still has to exist,
/// so a wrong guess finds nothing.
/// </summary>
internal static class RdrActorNames
{
	/// <summary>Characters whose two names have nothing in common.</summary>
	static readonly (string Scene, string File)[] People =
	[
		("companion_foreman", "com_leadranchworker"), ("companion_daughter02", "com_ranchersdaughter"), ("companion_daughter", "com_ranchersdaughter"),
		("companion_rebel", "com_mexicanrebelleader"), ("companion_fbi", "com_firstfbiagent"),
		("misc_fbi_agent01", "rcm_bureauagent"), ("misc_fbi_agent02", "rcm_bureauagent"), ("misc_fbi_agent03", "rcm_bureauagent"), ("misc_fbi_clerk", "misc_govermentclerk"),
		("misc_john_dead", "player_default_cs"), ("companion_nativefriend", "anc_nastas"),
		("misc_drew_macfarlane", "anc_drewmcfarlane"), ("misc_mexgirl_sister", "anc_mexsister"), ("misc_mexgirl_mother", "anc_mex_mom"), ("misc_mexgirl_father", "anc_mexdad"),
		("misc_caucasian_wife", "com_wife"), ("misc_deputy_marshal", "anc_marshaldeputy_"), ("misc_peasnatgirl", "anc_peasantgirl_"), ("misc_precher", "anc_preacher"),
		("misc_shaky", "anc_shakey"), ("misc_jennysick", "anc_jenny_sick"), ("misc_gywnphilips", "anc_gwynphilips"),
		("caucasian_male_police", "misc_policeman_"), ("rcm_foreman", "rcm_railroadforeman"), ("rcm_5_cannibal_injured_man", "rcm_injuredman01"),
		("rcm_5_victim_relative_01", "rcm_desperateman01"), ("rcm_5_victim_relative_02", "rcm_desperatewoman01"), ("rcm_5_victim_relative_03", "rcm_desperatewoman02"),
		("rcm_1_woman", "rcm_woman01"), ("rcm_blackmail_victim", "rcm_victim01"), ("rcm_zhou_stoned", "rcm_zhou"), ("rcm_16_mario", "rcm_mariopimp"), ("rcm_16_eva_whore", "rcm_eva"),
		("rcm_edgarrosshunter", "com_firstfbiagenthunter"), ("rideable_animal_buffalo", "buffalonorth"), ("rideable_animal_mex_mule", "mulemexico"), ("rideable_animal_horse", "horsestandard"),
		("rideable_animal_unicorn", "unicornstandard"), ("player_jack", "player_jack_default"), ("player", "player_default")
	];

	static readonly (string Scene, string File)[] Prefixes = [("companion_", "com_"), ("misc_", "anc_"), ("rideable_animal_", ""), ("dead_", "dea_")];

	static readonly Dictionary<string, string> Gangs = new() { ["indianraider"] = "dutchs", ["cattlerustler"] = "cattlerustlers", ["drunkndirty"] = "drunk_n_dirty", ["crazyminer"] = "treasurehunter" };
	static readonly Dictionary<string, string> Origins = new() { ["asian"] = "a", ["black"] = "b", ["caucasian"] = "c", ["hispanic"] = "h", ["mexican"] = "h" };
	static readonly string[] Ranks = ["easy", "medium", "hard"];

	/// <summary>File names to try, best first.</summary>
	public static IEnumerable<string> Candidates( string name )
	{
		var single = WithoutCopyNumber( name );
		var names = new[] { name, single }.Distinct().SelectMany( Renamed ).SelectMany( x => new[] { x, SplitNumber( x ) } ).ToList();
		names.InsertRange( 0, [name, single] );
		// The everyday version of someone will do if their cutscene version isn't found
		names.AddRange( names.Where( x => x.EndsWith( "_cs", StringComparison.Ordinal ) ).Select( x => x[..^3] ).ToArray() );
		// Most horses differ only in coat, and a horse of the wrong colour is better than none
		if ( name.StartsWith( "rideable_animal_horse", StringComparison.Ordinal ) ) names.Add( "horsestandard01" );
		if ( name is "rideable_animal_buffalo" or "rideable_animal_bull" ) names.Add( name == "rideable_animal_bull" ? "bull01" : "buffalonorth01" );
		return names.Distinct();
	}

	static IEnumerable<string> Renamed( string name )
	{
		yield return name;
		foreach ( var (scene, file) in People )
			if ( name.StartsWith( scene, StringComparison.Ordinal ) )
			{
				yield return file + name[scene.Length..];
				yield return (file + name[scene.Length..]).Replace( "__", "_" );
			}
		foreach ( var (scene, file) in Prefixes )
			if ( name.StartsWith( scene, StringComparison.Ordinal ) ) yield return file + name[scene.Length..];

		var v = name.Split( '_' );
		if ( v[0] == "rcm" && v.Length > 1 ) yield return "rcm_" + string.Concat( v.Skip( 1 ).Where( x => !x.All( char.IsAsciiDigit ) ) );

		// Everyone with a rank: gangs, armies, criminals and lawmen
		var at = Array.FindIndex( v, x => Ranks.Any( r => x.StartsWith( r, StringComparison.Ordinal ) && x.Length > r.Length ) );
		if ( at is 2 or 3 )
		{
			var number = v[at].TrimStart( [.. Enumerable.Range( 'a', 26 ).Select( x => (char)x )] );
			var rest = string.Concat( v.Skip( at + 1 ).Select( x => $"_{x}" ) );
			var ranked = $"_{v[at][0]}_{number}{rest}";
			var origin = v[at - 2] == "mexican" ? "hispanic" : v[at - 2];
			if ( v[0] == "gang" ) yield return $"gan_{Gangs.GetValueOrDefault( v[1], v[1] )}{ranked}";
			else if ( v[0] == "law" ) foreach ( var o in new[] { origin, "mex" } ) yield return $"law_{o}{(v[2] == "usmarshal" ? "marshall" : v[2])}_{number}{rest}";
			else if ( v[1] == "army" ) yield return $"arm_{origin}{ranked}";
			else if ( v[1] == "genericcriminal" ) yield return $"crm_{origin}{ranked}";
			yield break;
		}

		// Townsfolk: where they're from, their age, sex and job
		var old = v.Length > 1 && v[1] == "old" ? 1 : 0;
		if ( v.Length < 3 + old || !Origins.TryGetValue( v[0], out var letter ) || v[1 + old] is not ("male" or "female") ) yield break;
		var job = string.Join( "_", v.Skip( 2 + old ) );
		if ( job.EndsWith( "_tux", StringComparison.Ordinal ) ) job += "edo";
		foreach ( var x in new[] { job, job.Replace( "generic_", "" ).Replace( "generic", "" ) }.Distinct() )
		{
			yield return $"amb_{v[1 + old][0]}{letter}_{(old == 1 ? "old" : "")}{x}";
			yield return $"misc_{v[0]}{x}";
		}
	}

	/// <summary>"misc_newlyweds01_cs" as "misc_newlyweds_01_cs".</summary>
	static string SplitNumber( string name )
	{
		var end = name.EndsWith( "_cs", StringComparison.Ordinal ) ? name.Length - 3 : name.Length;
		var at = end;
		while ( at > 0 && char.IsAsciiDigit( name[at - 1] ) ) at--;
		return at > 0 && at < end && name[at - 1] != '_' ? $"{name[..at]}_{name[at..]}" : name;
	}

	/// <summary>Several of the same prop are told apart by a number or letter, as "p_gen_chair01x_2" or "p_gen_haybale03x 1".</summary>
	static string WithoutCopyNumber( string name )
	{
		var at = name.LastIndexOfAny( ['_', ' '] );
		var copy = at > 0 ? name[(at + 1)..] : "";
		return copy.Length is 1 or 2 && (copy.All( char.IsAsciiDigit ) || (copy.Length == 1 && char.IsAsciiLetter( copy[0] ))) ? name[..at] : name;
	}
}
