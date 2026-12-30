namespace RageMounts.Gameplay;

/// <summary>
/// How much a map may use. There's a limit for the graphics card, and one for the PC's own memory, which s&amp;box keeps two more
/// copies of every model in. Each time that runs out, both are turned down, and what was learned is kept for the next time.
/// </summary>
internal static class Room
{
	/// <summary>How many copies of a model are kept in the PC's own memory.</summary>
	const int Copies = 2;
	/// <summary>The least of the usual that's left after running out again and again, and seconds without that before a little more is tried.</summary>
	const float Least = 0.4f, Later = 900;

	static double fine = double.MaxValue;

	/// <summary>Gigabytes of memory this PC has. A lot if that isn't known.</summary>
	static float Gigabytes => Sandbox.Engine.SystemInfo.TotalMemory is > 0 and var bytes ? bytes / 1073741824f : 16;
	static float Share => Math.Clamp( RageSystem.MemoryShare, Least, 1 );

	/// <summary>Bytes it may use on the graphics card. Windows sets the same aside in the PC's own memory, so one with little of that gets less.</summary>
	public static long Card => (long)(Math.Clamp( RageSystem.Memory, 200, 6000 ) * Share * Math.Clamp( (Gigabytes - 1) / 9, 0.6f, 1 )) << 20;

	/// <summary>Whether it has little enough memory that something large had better be a little less good.</summary>
	public static bool IsSmall => Gigabytes < 11;

	/// <summary>Bytes of the PC's own memory that the models' copies may use: about a fifth of what Windows, s&amp;box and the rest leave.</summary>
	static long Own => (long)(Math.Clamp( (Gigabytes - 4) * 190, 380, 4000 ) * Share) << 20;

	/// <summary>How full it is: 1 is all there is.</summary>
	/// <param name="wasted">Bytes of pages that are held on to without being used. See <see cref="PageBook"/>.</param>
	public static float Filled( long textures, long models, long wasted = 0 ) => Math.Max( (textures + models + wasted) / (float)Card, models * Copies / (float)Own );

	/// <summary>The PC has run out.</summary>
	public static void RanOut()
	{
		RageSystem.MemoryShare = Math.Max( Least, Share * 0.8f );
		fine = RealTime.Now + Later;
	}

	/// <summary>Call it now and then while a map's open. After a good while without running out it's worth trying a little more.</summary>
	public static void Tick()
	{
		if ( fine == double.MaxValue ) fine = RealTime.Now + Later;
		if ( Share >= 1 || RealTime.Now < fine ) return;
		RageSystem.MemoryShare = Math.Min( 1, Share + 0.1f );
		fine = RealTime.Now + Later;
	}
}
