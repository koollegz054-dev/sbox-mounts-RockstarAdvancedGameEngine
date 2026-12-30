using System;
using System.Collections.Generic;
using System.Globalization;

namespace RageMounts.Core.Missions;

/// <summary>One line of a conversation.</summary>
/// <param name="Speaker">Which of the people in it says it, by the number the mission gave them.</param>
/// <param name="Sound">What the recording is called, without its number. Null for a pause.</param>
/// <param name="Text">What's said, to show underneath.</param>
/// <param name="Pause">Seconds of silence, for a pause.</param>
internal sealed record DialogueLine( int Speaker, string Sound, string Text, float Pause = 0 );

/// <summary>
/// GTA IV's conversations, put together the way its own script speechcontrol does it. All of that is in the texts: for a
/// conversation X, X_1A is the name of the first line's recording and X_1 what it says, and XSL has three digits for each
/// line, who speaks, who to and how loud. One with a single line that has several versions is XA, with the versions' texts
/// at X_01, X_02 and so on.
/// </summary>
internal static class Dialogue
{
	const string PauseMark = "SFX_PAUSE_";
	/// <summary>More than any of them has.</summary>
	const int Most = 200;

	public static List<DialogueLine> Read( GameTexts texts, string name )
	{
		var result = new List<DialogueLine>();
		var who = texts[name + "SL"] ?? "";
		int Speaker( int line ) => line * 3 < who.Length && char.IsAsciiDigit( who[line * 3] ) ? who[line * 3] - '0' : 0;
		if ( texts[name + "A"] is { } single ) result.Add( new( Speaker( 0 ), single, null ) );
		for ( var i = 1; i < Most && result.Count == i - 1 && texts[$"{name}_{i}A"] is { } sound; i++ )
			result.Add( sound.StartsWith( PauseMark, StringComparison.OrdinalIgnoreCase )
				? new( Speaker( i - 1 ), null, null, float.TryParse( sound.AsSpan( PauseMark.Length ), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms ) ? ms / 1000 : 1 )
				: new( Speaker( i - 1 ), sound, Wording.Plain( texts[$"{name}_{i}"] ) ) );
		return result;
	}

	/// <summary>What one of the versions of a conversation with a single line says.</summary>
	/// <param name="version">Counted from 1, like the recordings.</param>
	public static string Version( GameTexts texts, string name, int version ) => texts[$"{name}_{version:00}"] is { } text ? Wording.Plain( text ) : null;

	/// <summary>How long a line takes to read, for when it can't be heard.</summary>
	public static float Takes( string text ) => 1.1f + (text?.Length ?? 0) * 0.052f;
}
