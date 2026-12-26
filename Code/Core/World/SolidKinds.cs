using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RageMounts.Core.World;

/// <summary>
/// What the numbers on the triangles of a game's collision mean. s&amp;box has surfaces of its own that say how something
/// sounds underfoot and what a bullet does to it, so each is matched with the closest of those by its name.
/// </summary>
internal static class SolidKinds
{
	/// <summary>Words in the games' names, and the surfaces to try for them, best first. The first word that fits counts.</summary>
	static readonly (string Word, string[] Surfaces)[] Words =
	[
		("glass", ["glass"]), ("window", ["glass"]), ("perspex", ["glass"]), ("skylight", ["glass"]), ("windscreen", ["glass"]), ("tvscreen", ["glass"]), ("videowall", ["glass"]),
		("rail_sleeper", ["wood"]), ("on_wood", ["wood"]), ("snow", ["snow", "dirt"]), ("puddle", ["water", "concrete"]), ("gravel", ["gravel", "dirt"]), ("ballast", ["gravel", "dirt"]), ("chipping", ["gravel", "dirt"]),
		("wood", ["wood"]), ("laminate", ["wood"]), ("polished_court", ["wood"]), ("bark", ["wood"]), ("twig", ["foliage", "grass"]), ("piano", ["wood"]), ("wheelbarrow", ["wood"]),
		("metal", ["metal"]), ("aircon", ["metal.sheet", "metal"]), ("iron", ["metal.sheet", "metal"]), ("rail", ["metal"]), ("treadplate", ["metal"]), ("tin_", ["metal.sheet", "metal"]), ("electric", ["metal"]), ("lead_", ["metal"]), ("billboard", ["metal"]), ("roller_door", ["metal.sheet", "metal"]), ("car", ["metal"]),
		("sand", ["sand", "dirt"]), ("mud", ["mud", "dirt"]), ("dirt", ["dirt"]), ("clay", ["dirt"]), ("grain", ["dirt"]),
		("grass", ["grass", "dirt"]), ("hay", ["grass", "dirt"]), ("bush", ["foliage", "grass"]), ("flower", ["foliage", "grass"]), ("leaves", ["foliage", "grass"]), ("plant", ["foliage", "grass"]), ("cactus", ["foliage", "grass"]), ("tumbleweed", ["foliage", "grass"]),
		("carpet", ["carpet", "fabric"]), ("rug", ["carpet", "fabric"]), ("fabric", ["fabric", "carpet"]), ("cloth", ["fabric", "carpet"]), ("mattress", ["fabric", "carpet"]), ("pillow", ["fabric", "carpet"]), ("leather", ["fabric", "carpet"]), ("pooltable_surface", ["fabric", "carpet"]),
		("plastic", ["plastic"]), ("fibreglass", ["plastic"]), ("tarpaulin", ["plastic"]), ("linoleum", ["plastic"]), ("trash", ["plastic"]), ("rubber", ["rubber"]), ("felt", ["rubber", "plastic"]), ("cardboard", ["cardboard", "plastic"]), ("paper", ["paper", "plastic"]),
		("ceramic", ["ceramic", "concrete"]), ("marble", ["marble", "ceramic", "concrete"]), ("rooftile", ["ceramic", "concrete"]), ("pottery", ["ceramic", "concrete"]), ("plaster", ["plaster", "concrete"]), ("adobe", ["plaster", "concrete"]),
		("brick", ["brick", "concrete"]), ("rock", ["rock", "stone", "concrete"]), ("stone", ["stone", "rock", "concrete"]), ("water", ["water", "concrete"])
	];

	static readonly string[] Usual = ["concrete"];

	/// <summary>The names of s&amp;box surfaces to try for one of the game's materials, best first.</summary>
	public static string[] SurfacesFor( string material )
	{
		if ( string.IsNullOrEmpty( material ) ) return Usual;
		var name = material.ToLowerInvariant();
		foreach ( var (word, surfaces) in Words ) if ( name.Contains( word ) ) return surfaces;
		return Usual;
	}

	/// <summary>Whether it's only there for the game's own use, and nothing you could bump into.</summary>
	public static bool IsNothing( string material ) => material?.ToLowerInvariant() is "water" or "air" or "procedural_blocker" or "terrain_water_general" or "prop_water";

	/// <summary>GTA IV's materials.dat: one on each line, numbered in order.</summary>
	public static string[] ReadList( string text )
	{
		var result = new List<string>();
		var started = false;
		foreach ( var raw in (text ?? "").Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( line.Length == 0 || line[0] == '#' ) continue;
			// The first is the version of the file
			if ( !started && (started = true) && char.IsDigit( line[0] ) ) continue;
			result.Add( line.Split( [' ', '\t'], 2 )[0] );
		}
		return [.. result];
	}

	/// <summary>RDR1's materials.list, which includes others. A name only gets a number if it has a file of its own.</summary>
	/// <param name="read">Reads another list, or null if there isn't one.</param>
	/// <param name="has">Whether the game has a file.</param>
	public static string[] ReadLists( string file, Func<string, byte[]> read, Func<string, bool> has )
	{
		var result = new List<string>();
		var known = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		void Add( string list, int depth )
		{
			if ( depth > 4 || read( list ) is not { } data ) return;
			foreach ( var raw in Encoding.Latin1.GetString( data ).Split( '\n' ) )
			{
				var line = raw.Trim();
				if ( line.StartsWith( "#include" ) ) { Add( line[8..].Trim( ' ', '\t', '"' ), depth + 1 ); continue; }
				if ( line.Length == 0 || line[0] is '#' or '/' or ';' ) continue;
				var name = line.Split( [' ', '\t'], 2 )[0];
				if ( has( $"{name}.mtl" ) && known.Add( name ) ) result.Add( name );
			}
		}
		Add( file, 0 );
		return [.. result];
	}
}
