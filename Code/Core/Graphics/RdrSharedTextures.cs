using System;
using System.Collections.Generic;
using System.Text;

namespace RageMounts.Core.Graphics;

/// <summary>
/// RDR1 keeps textures that several models use in files of their own, and lists which model takes from which in
/// smicToFragMap.txt. Map sectors are in the same list with a dollar sign in front.
/// </summary>
internal static class RdrSharedTextures
{
	public static Dictionary<string, string[]> Read( byte[] file )
	{
		var result = new Dictionary<string, string[]>( StringComparer.OrdinalIgnoreCase );
		foreach ( var line in Encoding.Latin1.GetString( file ).Split( '\n' ) )
		{
			// A name, how many files follow, then the files
			var words = line.Split( [' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries );
			if ( words.Length >= 3 && int.TryParse( words[1], out _ ) ) result[words[0]] = words[2..];
		}
		return result;
	}
}
