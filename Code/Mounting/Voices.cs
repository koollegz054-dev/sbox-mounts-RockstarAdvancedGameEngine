using RageMounts.Core;
using RageMounts.Core.Audio;
using RageMounts.Core.Graphics;

namespace RageMounts.Mounting;

/// <summary>Some of one person's lines, ready to be said.</summary>
internal sealed class PersonVoice
{
	readonly Dictionary<Topic, List<(SoundFile File, float Loud)>> lines = [];
	readonly Dictionary<Topic, int> last = [];
	public double Used { get; set; }
	public void Add( Topic topic, SoundFile file, float loud ) => (lines.TryGetValue( topic, out var some ) ? some : lines[topic] = []).Add( (file, loud) );
	public bool Has( Topic topic ) => lines.ContainsKey( topic );
	public int Count => lines.Sum( x => x.Value.Count );

	/// <param name="far">How far off it can be heard, in inches.</param>
	public SoundHandle Say( Topic topic, Vector3 at, float volume = 1, float far = 1700 )
	{
		if ( !lines.TryGetValue( topic, out var some ) ) return null;
		// Never the same twice running
		var i = some.Count == 1 ? 0 : (last.GetValueOrDefault( topic ) + Game.Random.Int( 1, some.Count - 1 )) % some.Count;
		last[topic] = i;
		if ( some[i].File is not { } file || Sound.PlayFile( file ) is not { } handle || !handle.IsValid() ) return null;
		(handle.Position, handle.Volume, handle.Distance) = (at, some[i].Loud * volume, far);
		return handle;
	}
}

/// <summary>
/// Everybody's voices, from the game's own recordings. Somebody's are read when they turn up, a few lines for each thing that
/// could happen, and kept for whoever else has the same voice.
/// </summary>
internal sealed class Voices( RageGameMount mount )
{
	/// <summary>How many voices to keep, and how many different lines of each for one situation.</summary>
	const int Most = 18, Each = 3;

	readonly Dictionary<string, Task<PersonVoice>> known = new( StringComparer.OrdinalIgnoreCase );
	readonly object readLock = new();
	SpeechIndex index;
	bool looked;
	int reading;

	SpeechIndex Index
	{
		get
		{
			lock ( readLock )
			{
				if ( looked ) return index;
				looked = true;
				index = mount.Try( "its list of voices", () => mount.ReadSpeechList() is { } file ? new SpeechIndex( file ) : null );
				if ( index is null && mount.Game != RageGame.Rdr2 ) mount.SayOnce( "its list of voices wasn't found, so nobody has anything to say" );
				return index;
			}
		}
	}

	static readonly Topic[] Words = [Topic.Greet, Topic.Goodbye, Topic.Bumped, Topic.Surprised, Topic.Frightened, Topic.Threatened, Topic.Robbed, Topic.Blocked, Topic.Crashed, Topic.Dodging, Topic.Talking, Topic.Angry];
	/// <summary>What whoever's likely to fight says instead.</summary>
	static readonly Topic[] Shouts = [Topic.Greet, Topic.Bumped, Topic.Angry, Topic.Arrest, Topic.Chase, Topic.Fight, Topic.Lost];
	static readonly Topic[] Cries = [Topic.Pain, Topic.Agony, Topic.Death];

	/// <summary>
	/// The recordings of what somebody says word for word, as in a mission. Each line can have several versions, which are
	/// counted from one. Reads files, so do it off the main thread.
	/// </summary>
	public List<(string Voice, string Sound, int Version, short[] Samples, int Rate, float Loud)> WordForWord( IReadOnlyList<(string Voice, string Sound)> wanted )
	{
		var result = new List<(string, string, int, short[], int, float)>();
		if ( Index is not { } list ) return result;
		var lines = wanted.SelectMany( x => list.Lines( RageHash.Of( x.Voice ), x.Sound ).Select( ( line, i ) => (x.Voice, x.Sound, Version: i + 1, Line: line) ) ).ToArray();
		foreach ( var bank in lines.GroupBy( x => x.Line.Bank ) )
		{
			var waves = mount.Try( bank.Key, () => mount.ReadSounds( bank.Key, [.. bank.Select( x => x.Line.Wave )] ), [] ).ToLookup( x => x.Wave );
			foreach ( var (voice, sound, version, line) in bank )
				if ( waves[line.Wave].FirstOrDefault() is { Samples.Length: > 500 } wave ) result.Add( (voice, sound, version, wave.Samples, wave.Rate, wave.Loud) );
		}
		return result;
	}

	/// <summary>The voice of somebody in the game, or null if they have none. Main thread only.</summary>
	/// <param name="model">What the game calls them.</param>
	public Task<PersonVoice> Of( string model, bool woman )
	{
		if ( known.TryGetValue( model, out var coming ) ) return coming;
		// Enough people are talking already. Whoever sounds most like them will do.
		if ( known.Count >= Most && known.Where( x => x.Value is { IsCompletedSuccessfully: true, Result: not null } ).ToArray() is { Length: > 0 } others )
		{
			var oldest = others.MinBy( x => x.Value.Result.Used );
			if ( RealTime.Now - oldest.Value.Result.Used < 40 ) return Game.Random.FromArray( others ).Value;
			known.Remove( oldest.Key );
		}
		return known[model] = Read( model, () => Choose( model, woman ), Gameplay.Tempers.Of( mount, model ) is Gameplay.Temper.Law or Gameplay.Temper.Gang ? Shouts : Words, Cries );
	}

	/// <summary>The noises an animal makes when it's hurt, or null.</summary>
	public Task<PersonVoice> OfAnimal( string kind ) => known.TryGetValue( kind, out var coming ) ? coming
		: known[kind] = Read( kind, () => [.. new[] { $"PAIN_{kind}", $"PAIN_{kind}_01" }.Select( RageHash.Of ).Where( Index.Has ).Take( 1 )], [], Cries );

	/// <summary>Theirs first, and then whoever does their screaming for them, which in both games is somebody else.</summary>
	uint[] Choose( string model, bool woman )
	{
		uint[] own = mount.Game == RageGame.GtaIv ? Index.VoicesOf( model, mount.Sounds.Lists.Things ) : Index.Closest( model, woman ) is { } name ? [RageHash.Of( name )] : [];
		var sex = woman ? "FEMALE" : "MALE";
		var pick = RageHash.Of( model );
		if ( mount.Game == RageGame.GtaIv && own.Length == 0 )
		{
			// Somebody without a voice of their own borrows that of a passer-by
			var others = Index.Banks.Where( x => x.StartsWith( woman ? "SPEECH\\F_Y_" : "SPEECH\\M_Y_", StringComparison.OrdinalIgnoreCase ) ).Select( x => RageHash.Of( x[7..] ) ).Where( x => Index.Lines( x, "GENERIC_HI" ).Count > 0 ).ToArray();
			if ( others.Length > 0 ) own = [others[pick % others.Length]];
		}
		else if ( own.Length > 1 )
		{
			// Whoever has the most to say
			var able = own.Select( x => (Voice: x, Much: Words.Count( topic => Index.Lines( x, topic, mount.Game ).Count > 0 )) ).ToArray();
			var most = able.Max( x => x.Much );
			var best = able.Where( x => x.Much >= most - 1 ).ToArray();
			own = [best[pick % best.Length].Voice];
		}
		var cries = mount.Game == RageGame.GtaIv ? $"PAIN_{sex}_{1 + pick % (woman ? 15 : 22):00}" : $"PAIN_{sex}";
		return [.. own, RageHash.Of( cries )];
	}

	async Task<PersonVoice> Read( string who, Func<uint[]> choose, Topic[] words, Topic[] cries )
	{
		while ( reading >= 1 ) await GameTask.DelayRealtime( 40 );
		reading++;
		try
		{
			var found = await GameTask.RunInThreadAsync( () => mount.Try( $"the voice of '{who}'", () => Gather( choose, words, cries ), null ) );
			if ( !mount.IsMounted || found is null || found.Count == 0 ) return null;
			var voice = new PersonVoice { Used = RealTime.Now };
			var made = 0;
			foreach ( var (topic, line, samples, rate, loud) in found )
			{
#pragma warning disable CS0618
				voice.Add( topic, SoundFile.FromPcm( $"{mount.Ident}/voices/{who}/{line.Wave:x8}.vsnd", Adpcm.ToBytes( samples ), 1, (uint)rate, 16, false ), Math.Clamp( loud * 0.95f, 0.35f, 1.3f ) );
#pragma warning restore CS0618
				if ( ++made % 6 == 0 ) await GameTask.DelayRealtime( 1 );
			}
			return voice;
		}
		finally { reading--; }
	}

	/// <summary>GTA V keeps those as MP3, which s&amp;box unpacks when they're played. Red Dead Redemption 2's are unpacked already by then.</summary>
	async Task<List<(SoundFile File, float Loud)>> SomeFive( string voice, string situation, int most, int pick )
	{
		var found = await GameTask.RunInThreadAsync( () => mount.Try( $"'{situation}' of '{voice}'", () => mount.ReadLines( voice, situation, most, pick ), [] ) );
		var result = new List<(SoundFile, float)>();
		if ( !mount.IsMounted ) return result;
		if ( found.Count == 0 ) mount.SayOnce( $"'{voice}' has nothing to say for '{situation}'" );
		foreach ( var line in found )
		{
			var name = $"{mount.Ident}/voices/{voice}/{line.Id:x8}.vsnd";
#pragma warning disable CS0618
			var file = line.Mp3 is { Length: > 200 } packed ? SoundFile.FromMp3( name, packed ) : line.Samples is { Length: > 500 } plain ? SoundFile.FromPcm( name, Adpcm.ToBytes( plain ), 1, (uint)line.Rate, 16, false ) : null;
#pragma warning restore CS0618
			if ( file is not null ) result.Add( (file, Math.Clamp( MathF.Pow( 10, line.Louder / 2000f ), 0.35f, 1.3f )) );
			await GameTask.DelayRealtime( 1 );
		}
		return result;
	}

	/// <summary>A few of what a voice has to say in one situation, different ones each time. Main thread only.</summary>
	public async Task<List<(SoundFile File, float Loud)>> Some( string voice, string situation, int most )
	{
		while ( reading >= 2 ) await GameTask.DelayRealtime( 40 );
		reading++;
		try
		{
			var pick = Game.Random.Int( 0, 1 << 20 );
			if ( mount.Game is RageGame.GtaV or RageGame.Rdr2 ) return await SomeFive( voice, situation, most, pick );
			var found = await GameTask.RunInThreadAsync( () => mount.Try( $"'{situation}' of '{voice}'", () =>
			{
				if ( Index?.Lines( RageHash.Of( voice ), situation ) is not { Count: > 0 } all ) return [];
				var random = new Random( pick );
				var some = all.OrderBy( _ => random.Next() ).Take( most ).ToArray();
				return some.GroupBy( x => x.Bank ).SelectMany( x => mount.ReadSounds( x.Key, [.. x.Select( line => line.Wave )] ) ).Where( x => x.Samples.Length > 500 && x.Samples.Length < x.Rate * 9 ).ToList();
			}, [] ) );
			if ( !mount.IsMounted ) return [];
			if ( found.Count == 0 ) mount.SayOnce( $"'{voice}' has nothing to say for '{situation}'" );
			var result = new List<(SoundFile, float)>();
			foreach ( var wave in found )
			{
#pragma warning disable CS0618
				if ( SoundFile.FromPcm( $"{mount.Ident}/voices/{voice}/{wave.Wave:x8}.vsnd", Adpcm.ToBytes( wave.Samples ), 1, (uint)wave.Rate, 16, false ) is { } file ) result.Add( (file, Math.Clamp( wave.Loud * 0.95f, 0.35f, 1.3f )) );
#pragma warning restore CS0618
			}
			return result;
		}
		finally { reading--; }
	}

	List<(Topic Topic, SpokenLine Line, short[] Samples, int Rate, float Loud)> Gather( Func<uint[]> choose, Topic[] words, Topic[] cries )
	{
		if ( Index is null ) return null;
		var voices = choose();
		var wanted = new List<(Topic Topic, SpokenLine Line)>();
		var random = new Random( (int)voices.FirstOrDefault() );
		foreach ( var topic in words.Concat( cries ) )
			foreach ( var voice in cries.Contains( topic ) ? voices.Reverse() : voices )
			{
				var lines = Index.Lines( voice, topic, mount.Game );
				if ( lines.Count == 0 ) continue;
				// All from one file where that's possible, as reading each takes a while
				var bank = lines.GroupBy( x => x.Bank ).MaxBy( x => x.Count() );
				wanted.AddRange( bank.OrderBy( _ => random.Next() ).Take( cries.Contains( topic ) ? Each + 1 : Each ).Select( x => (topic, x) ) );
				break;
			}
		var result = new List<(Topic, SpokenLine, short[], int, float)>();
		foreach ( var bank in wanted.GroupBy( x => x.Line.Bank ) )
		{
			var waves = mount.Try( bank.Key, () => mount.ReadSounds( bank.Key, [.. bank.Select( x => x.Line.Wave )] ), [] ).ToLookup( x => x.Wave );
			foreach ( var (topic, line) in bank )
				if ( waves[line.Wave].FirstOrDefault() is { Samples.Length: > 500 } wave && wave.Samples.Length < wave.Rate * 9 ) result.Add( (topic, line, wave.Samples, wave.Rate, wave.Loud) );
		}
		return result;
	}

	// ---- Who's talking

	/// <summary>Everyone at once is only noise. There's room for a few, and for whoever is being hurt.</summary>
	readonly List<SoundHandle> talking = [];
	public bool Room( bool urgent )
	{
		talking.RemoveAll( x => !x.IsValid() || !x.IsPlaying );
		return talking.Count < (urgent ? 5 : 2);
	}
	public void Heard( SoundHandle handle ) { if ( handle.IsValid() ) talking.Add( handle ); }

	public void Clear()
	{
		known.Clear();
		talking.Clear();
		lock ( readLock ) (index, looked) = (null, false);
	}
}
