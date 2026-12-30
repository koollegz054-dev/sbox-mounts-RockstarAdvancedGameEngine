namespace RageMounts.Gameplay;

/// <summary>
/// How fast time goes. More than one thing can slow it down at once, as a wheel that's open while Michael has already
/// slowed everything, so whoever wants to says so here and the slowest of them counts.
/// </summary>
internal static class Pace
{
	static readonly Dictionary<string, float> asked = [];
	static Scene last;

	/// <summary>Only the player at this PC may slow a game down, and only while nobody else is in it.</summary>
	public static bool May => !Networking.IsActive || Connection.All.Count <= 1;

	/// <param name="why">Who's asking, each of whom has only one say.</param>
	/// <param name="speed">1 for as fast as ever, which is also how to stop.</param>
	public static void Ask( Scene scene, string why, float speed )
	{
		if ( !scene.IsValid() ) return;
		if ( scene != last ) { asked.Clear(); last = scene; }
		if ( speed < 1 && May ) asked[why] = speed;
		// Whatever else has changed it since stays as it is
		else if ( !asked.Remove( why ) ) return;
		scene.TimeScale = asked.Count == 0 ? 1 : asked.Values.Min();
	}
}
