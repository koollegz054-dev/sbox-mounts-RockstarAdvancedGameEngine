namespace RageMounts.Gameplay;

/// <summary>
/// Keeps an eye on how much room on the graphics card is taken without being used. s&amp;box puts models into pages one after another,
/// and only gives a page back once everything in it is gone, so a single house that's still there holds on to megabytes of what was
/// driven past long ago. Nothing says what's where, but as they fill up in turn it can be worked out closely enough, and then
/// the few that are left on an old page can be moved off it.
/// </summary>
internal sealed class PageBook
{
	/// <summary>Bytes to go by. It's more than one of its pages, as it fills a few at a time.</summary>
	public const long Page = 12 << 20;
	/// <summary>Moving something isn't free, so a page has to be this empty, and there has to be this much to gain altogether.</summary>
	const float MostLeft = 0.6f, MostWasted = 0.15f;
	const long LeastWasted = 24 << 20;

	readonly Dictionary<int, (long Page, long Bytes)> models = [];
	readonly SortedDictionary<long, (long Bytes, HashSet<int> Models)> pages = [];
	long built;

	/// <summary>Bytes of models that are there, and of the pages they're on.</summary>
	public long Live { get; private set; }
	public long Held => Math.Max( Live, pages.Count * Page );
	public long Wasted => Held - Live;
	public bool IsWasteful => Wasted > LeastWasted && Wasted > Held * MostWasted;

	/// <summary>Something was built, or built again.</summary>
	public void Add( int number, long bytes )
	{
		Remove( number );
		var page = built / Page;
		built += bytes;
		// Something larger than one has pages of its own
		var there = pages.TryGetValue( page, out var known ) ? known : (0, []);
		there.Models.Add( number );
		pages[page] = (there.Bytes + bytes, there.Models);
		models[number] = (page, bytes);
		Live += bytes;
	}

	public void Remove( int number )
	{
		if ( !models.Remove( number, out var there ) ) return;
		Live -= there.Bytes;
		var (bytes, on) = pages[there.Page];
		on.Remove( number );
		if ( on.Count == 0 ) pages.Remove( there.Page );
		else pages[there.Page] = (bytes - there.Bytes, on);
	}

	/// <summary>What's left on the emptiest page there is, if it's worth moving. None of them if any can't be.</summary>
	public int[] Worst( Func<int, bool> canMove )
	{
		if ( !IsWasteful ) return [];
		var (least, best) = ((long)(Page * MostLeft), (HashSet<int>)null);
		foreach ( var (page, (bytes, on)) in pages )
		{
			// Those are still being filled
			if ( page >= built / Page - 1 ) break;
			if ( bytes < least && on.All( canMove ) ) (least, best) = (bytes, on);
		}
		return best is null ? [] : [.. best];
	}
}
