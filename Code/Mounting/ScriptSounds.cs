using RageMounts.Core;
using RageMounts.Core.Audio;

namespace RageMounts.Mounting;

/// <summary>
/// Plays a game's sounds by the names its own list has for them. Each is put together from its recordings the way that
/// list says, a few times over if it's never the same twice, and kept for as long as the game is mounted.
/// </summary>
internal sealed class ScriptSounds( RageGameMount mount )
{
	const int Versions = 3;

	/// <summary>A sound that's been put together. Has none while that's still going on, or if it couldn't be.</summary>
	sealed class Made { public SoundFile[] Files = []; public float[] Loud = []; public int Last; public Task Coming; }

	readonly Dictionary<uint, Made> made = [];
	readonly object readLock = new();
	SoundScript script;
	List<SoundTable> things;

	/// <summary>Both lists, read the first time. Off the main thread, as they're large.</summary>
	public (SoundScript Script, IReadOnlyList<SoundTable> Things) Lists
	{
		get
		{
			lock ( readLock )
			{
				if ( script is null )
				{
					var (sounds, things) = mount.ReadSoundLists();
					(script, this.things) = (new SoundScript( sounds, mount.Game ), things);
				}
				return (script, things);
			}
		}
	}

	/// <summary>Gets sounds ready, so they can be played the moment they're needed. Call it on the main thread.</summary>
	public async Task Fetch( IEnumerable<uint> names )
	{
		var all = names.Where( x => x != 0 ).Distinct().ToArray();
		var wanted = all.Where( x => !made.ContainsKey( x ) ).ToArray();
		if ( wanted.Length > 0 )
		{
			var coming = Read( wanted );
			// It may be there already
			foreach ( var name in wanted ) if ( made.TryGetValue( name, out var one ) ) one.Coming = coming;
		}
		// Somebody else may have asked for some of them a moment ago
		foreach ( var task in all.Select( x => made.GetValueOrDefault( x )?.Coming ).Where( x => x is { IsCompleted: false } ).Distinct().ToArray() ) await task;
	}

	async Task Read( uint[] wanted )
	{
		foreach ( var name in wanted ) made[name] = new Made();
		var mixed = await GameTask.RunInThreadAsync( () => mount.Try( "its list of sounds", () => Mix( wanted ), [] ) );
		if ( !mount.IsMounted ) return;
		foreach ( var (name, versions) in mixed )
		{
			if ( !made.TryGetValue( name, out var into ) ) continue;
#pragma warning disable CS0618
			into.Files = [.. versions.Select( ( x, i ) => SoundFile.FromPcm( $"{mount.Ident}/sounds/{name:x8}_{i}.vsnd", Adpcm.ToBytes( x.Samples ), 1, (uint)x.Rate, 16, false ) )];
#pragma warning restore CS0618
			into.Loud = [.. versions.Select( x => Loudness( x.Loud ) )];
		}
	}

	/// <summary>
	/// How loud to play one. A shot is a hundred times louder than a round going in, which in these games is evened out
	/// before anybody hears it, so this does too.
	/// </summary>
	static float Loudness( float loud ) => Math.Clamp( MathF.Sqrt( loud ) * 0.52f, 0.1f, 1.15f );

	Dictionary<uint, List<MixedSound>> Mix( uint[] names )
	{
		var (script, _) = Lists;
		var result = new Dictionary<uint, List<MixedSound>>();
		var needed = names.ToDictionary( x => x, script.Everything );
		var waves = new Dictionary<(uint Bank, uint Wave), (short[] Samples, int Rate, float Loud)>();
		foreach ( var bank in needed.Values.SelectMany( x => x ).GroupBy( x => x.Bank ) )
		{
			if ( script.Bank( bank.Key ) is not { } called ) continue;
			foreach ( var (wave, samples, rate, loud, _) in mount.Try( called, () => mount.ReadSounds( called, [.. bank.Select( x => x.Wave )] ), [] ) ) waves[(bank.Key, wave)] = (samples, rate, loud);
		}
		foreach ( var (name, pieces) in needed )
		{
			var versions = new List<MixedSound>();
			// One that's always the same recording only needs making once, as it can be played a little higher or lower
			for ( var i = 0; i < (pieces.Count > 1 ? 12 : 1) && versions.Count < Versions; i++ )
				if ( SoundMixer.Mix( script.Pieces( name, new Random( (int)name + i * 7919 ) ), ( bank, wave ) => waves.TryGetValue( (bank, wave), out var found ) ? found : null ) is { } done ) versions.Add( done );
			if ( versions.Count > 0 ) result[name] = versions;
		}
		return result;
	}

	// ---- Sounds that go on and on

	/// <summary>One that has no end, how loud it is and how fast it's meant to be played.</summary>
	public sealed record Round( SoundFile File, float Loud, float Fast );

	readonly Dictionary<uint, (Task Coming, Round Made)> rounds = [];

	/// <summary>A sound that goes round, if it's been fetched and there is one.</summary>
	public Round Loop( uint name ) => rounds.GetValueOrDefault( name ).Made;

	/// <summary>Gets sounds that go round ready. Call it on the main thread.</summary>
	/// <param name="hidden">Whether to blend their ends together, for those that weren't recorded to go round.</param>
	public async Task FetchLoops( IEnumerable<uint> names, bool hidden = false )
	{
		var all = names.Where( x => x != 0 ).Distinct().ToArray();
		var wanted = all.Where( x => !rounds.ContainsKey( x ) ).ToArray();
		if ( wanted.Length > 0 )
		{
			foreach ( var name in wanted ) rounds[name] = default;
			var coming = ReadLoops( wanted, hidden );
			foreach ( var name in wanted ) if ( !coming.IsCompleted && rounds.TryGetValue( name, out var one ) ) rounds[name] = (coming, one.Made);
		}
		foreach ( var task in all.Select( x => rounds.GetValueOrDefault( x ).Coming ).Where( x => x is { IsCompleted: false } ).Distinct().ToArray() ) await task;
	}

	async Task ReadLoops( uint[] wanted, bool hidden )
	{
		var found = await GameTask.RunInThreadAsync( () => mount.Try( "its list of sounds", () =>
		{
			var (script, _) = Lists;
			var result = new List<(uint Name, short[] Samples, int Rate, float Loud, float Fast)>();
			var pieces = wanted.Select( x => (Name: x, Piece: script.Pieces( x, new Random( 7 ) ).FirstOrDefault()) ).Where( x => x.Piece.Wave != 0 ).ToArray();
			foreach ( var bank in pieces.GroupBy( x => x.Piece.Bank ) )
			{
				if ( script.Bank( bank.Key ) is not { } called ) continue;
				var waves = mount.Try( called, () => mount.ReadSounds( called, [.. bank.Select( x => x.Piece.Wave )] ), [] ).ToLookup( x => x.Wave );
				foreach ( var (name, piece) in bank )
					if ( waves[piece.Wave].FirstOrDefault() is { Samples.Length: > 400 } wave ) result.Add( (name, SoundMixer.FilterRound( SoundMixer.Round( wave.Samples, wave.Loop, hidden ), wave.Rate, piece.Above, piece.Below ), wave.Rate, wave.Loud * piece.Loud, piece.Fast) );
			}
			return result;
		}, [] ) );
		if ( !mount.IsMounted ) return;
		foreach ( var (name, samples, rate, loud, fast) in found )
#pragma warning disable CS0618
			rounds[name] = (null, new( SoundFile.FromPcm( $"{mount.Ident}/sounds/{name:x8}_round.vsnd", Adpcm.ToBytes( samples ), 1, (uint)rate, 16, true ), Loudness( loud ), fast ));
#pragma warning restore CS0618
	}

	/// <summary>What there is of a sound, once it's been fetched.</summary>
	public async Task<SoundFile[]> Files( uint name )
	{
		await Fetch( [name] );
		return made.TryGetValue( name, out var known ) ? known.Files : [];
	}

	/// <summary>Whether there's something to hear by a name.</summary>
	public bool Has( uint name ) => name != 0 && made.TryGetValue( name, out var known ) && known.Files.Length > 0;

	/// <param name="far">How far off it can be heard, in inches.</param>
	public SoundHandle Play( uint name, Vector3 at, float volume = 1, float far = 2500 )
	{
		if ( name == 0 || !made.TryGetValue( name, out var known ) || known.Files.Length == 0 ) return null;
		// Never the same twice running
		var i = known.Files.Length == 1 ? 0 : (known.Last + Game.Random.Int( 1, known.Files.Length - 1 )) % known.Files.Length;
		known.Last = i;
		if ( known.Files[i] is not { } file || Sound.PlayFile( file ) is not { } handle || !handle.IsValid() ) return null;
		(handle.Position, handle.Volume, handle.Pitch, handle.Distance) = (at, known.Loud[i] * volume, Game.Random.Float( 0.97f, 1.03f ) * Gameplay.Special.Drag, far);
		return handle;
	}

	public void Clear()
	{
		made.Clear();
		rounds.Clear();
		lock ( readLock ) (script, things) = (null, null);
	}
}
