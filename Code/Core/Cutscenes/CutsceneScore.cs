using System;
using System.Collections.Generic;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Cutscenes;

/// <summary>A picture shown over a cutscene, such as who made the game.</summary>
/// <param name="Picture">The game's own file for it.</param>
/// <param name="At">Seconds into the cutscene.</param>
/// <param name="Window">Whether the picture is all black but for its letters, which the scene is seen through.</param>
internal sealed record TitleCard( string Picture, float At, float For, bool Window = false );

/// <summary>
/// What RDR1's scripts add to some of its cutscenes, which the cutscenes themselves know nothing of: a song that isn't in
/// their recording, titles, and the credits. GTA IV has everything in the recordings.
/// </summary>
/// <param name="Song">The file it's in.</param>
/// <param name="From">Seconds into it that the cutscene starts at. The three at the start of the game share one.</param>
internal sealed record CutsceneScore( string Song, float From )
{
	public IReadOnlyList<TitleCard> Titles { get; init; } = [];
	/// <summary>Whether it stops on its last picture, and the credits roll.</summary>
	public bool Credits { get; init; }
	/// <summary>The song after that, or null. The credits take a good deal longer than one.</summary>
	public string Then { get; init; }

	/// <summary>
	/// The start of the game is one song over three cutscenes, with a look at the ship before the first, the docks before the
	/// second and the train before the third. These are how many seconds the game's script gives each of those.
	/// </summary>
	public const float Ship = 5.5f, Docks = 10, Train = 12;
	public const string Opening = "intro_sequence_01", Ending = "ross_endcredits_stereo_song";
	/// <summary>What the game's own name is asked for by, in white, as the credits have it.</summary>
	public const string Name = "credits/name";

	/// <param name="lengthOf">How long another cutscene is, in seconds. Only asked when it matters.</param>
	public static CutsceneScore For( RageGame game, string cutscene, Func<string, float> lengthOf )
	{
		if ( game != RageGame.Rdr1 ) return null;
		switch ( cutscene.ToLowerInvariant().Replace( "_", "" ) )
		{
			case "introsequence1": return new( Opening, Ship );
			case "introsequence2": return new( Opening, Ship + lengthOf( "intro_sequence_1" ) + Docks ) { Titles = [new( "rockstargames", 2, 4.5f ), new( "rockstarsandiego", 8, 4.5f ), new( "rdrlogo", 14, 4, Window: true )] };
			case "introsequence3": return new( Opening, Ship + lengthOf( "intro_sequence_1" ) + Docks + lengthOf( "intro_sequence_2" ) + Train );
			case "rcm32cs04end": return new( Ending, 0 ) { Credits = true, Then = "endcredits_stereo_song" };
			default: return null;
		}
	}
}
