using RageMounts.Core;
using RageMounts.Core.Missions;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Everything that's said in a mission, with its own texts and recordings from the player's copy of the game. Only one
/// conversation goes on at a time. One can be held when something else comes up, and goes on later with the line after that.
/// </summary>
internal sealed class MissionTalk( RageGameMount mount )
{
	/// <summary>Seconds between one line and the next.</summary>
	const float Breath = 0.14f;

	sealed class Recording { public SoundFile File; public float Loud, Lasts; public int Version; }

	sealed class Conversation
	{
		public string Name;
		public List<DialogueLine> Lines;
		/// <summary>The line it goes on with.</summary>
		public int Next;
	}

	readonly Dictionary<string, Conversation> known = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(string Voice, string Sound), List<Recording>> recordings = [];
	readonly Dictionary<string, int> last = [];
	string[] voices = [];
	Conversation current;
	SoundHandle handle;
	int speaker;
	float left;

	public GameTexts Texts { get; private set; }

	/// <summary>Whether anybody is talking.</summary>
	public bool Busy => current is not null;
	/// <summary>Whether that's what's being talked about.</summary>
	public bool Is( string name ) => current is not null && current.Name.Equals( name, StringComparison.OrdinalIgnoreCase );

	/// <summary>Reads all of it. Call it on the main thread.</summary>
	/// <param name="parts">Which parts of the game's texts it needs.</param>
	/// <param name="names">Every conversation there is.</param>
	/// <param name="who">Whose voice each of the numbers in them is.</param>
	public Task Load( string[] parts, string[] names, string[] who ) => Load( () =>
		{
			if ( mount.ReadTexts( parts ) is not { } texts ) return default;
			var all = names.Select( x => new Conversation { Name = x, Lines = Dialogue.Read( texts, x ) } ).ToList();
			var wanted = all.SelectMany( x => x.Lines ).Where( x => x.Sound is not null && x.Speaker < who.Length ).Select( x => (Voice: who[x.Speaker], x.Sound) ).Distinct().ToArray();
			return (texts, all, mount.Try( "what's said in it", () => mount.Voices.WordForWord( wanted ), [] ));
		}, who );

	/// <summary>The same for Red Dead Redemption, whose scripts put every line together themselves. All of a mission's recordings are in one file.</summary>
	/// <param name="said">Every conversation: who says which line of it. A line can also be a pause, as "SFX_PAUSE_1200" is one of 1.2 seconds.</param>
	/// <param name="bank">What that file's called.</param>
	public Task Load( string[] parts, (string Name, (int Speaker, string Line)[] Lines)[] said, string bank )
	{
		string[] who = ["John", "other"];
		return Load( () =>
		{
			// Every line has a number for the take it is, which the scripts leave out
			const string pause = "SFX_PAUSE_", take = "_01";
			if ( mount.ReadTexts( parts ) is not { } texts ) return default;
			var all = said.Select( x => new Conversation { Name = x.Name, Lines = [.. x.Lines.Select( l => l.Line.StartsWith( pause ) ? new DialogueLine( l.Speaker, null, null, float.Parse( l.Line[pause.Length..], System.Globalization.CultureInfo.InvariantCulture ) / 1000 ) : new( l.Speaker, l.Line, texts[l.Line] ?? texts[l.Line + take], 0 ) )] } ).ToList();
			var lines = new Dictionary<uint, (int Speaker, string Line)>();
			foreach ( var x in said.SelectMany( x => x.Lines ).Where( x => !x.Line.StartsWith( pause ) ) ) (lines[RageHash.Of( x.Line )], lines[RageHash.Of( x.Line + take )]) = (x, x);
			var sounds = mount.Try( "what's said in it", () => mount.ReadSounds( bank, [.. lines.Keys] ), [] );
			return (texts, all, [.. sounds.Select( ( x, i ) => (who[Math.Min( lines[x.Wave].Speaker, 1 )], lines[x.Wave].Line, i, x.Samples, x.Rate, x.Loud) )]);
		}, who );
	}

	async Task Load( Func<(GameTexts Texts, List<Conversation> All, List<(string Voice, string Sound, int Version, short[] Samples, int Rate, float Loud)> Sounds)> reads, string[] who )
	{
		voices = who;
		var read = await GameTask.RunInThreadAsync( () => mount.Try( "its texts", reads ) );
		if ( read.Texts is null ) { mount.Warn( "its texts weren't found, so nobody has anything to say" ); return; }
		Texts = read.Texts;
		foreach ( var one in read.All ) if ( one.Lines.Count > 0 ) known[one.Name] = one;
		var made = 0;
		foreach ( var (voice, sound, version, samples, rate, loud) in read.Sounds )
		{
			if ( !recordings.TryGetValue( (voice, sound), out var some ) ) recordings[(voice, sound)] = some = [];
#pragma warning disable CS0618
			some.Add( new() { File = SoundFile.FromPcm( $"{mount.Ident}/missions/{voice}_{sound}_{version}.vsnd".ToLowerInvariant(), Core.Audio.Adpcm.ToBytes( samples ), 1, (uint)rate, 16, false ), Loud = Math.Clamp( loud * 1.05f, 0.4f, 1.4f ), Lasts = samples.Length / (float)rate, Version = version } );
#pragma warning restore CS0618
			if ( ++made % 6 == 0 ) await GameTask.DelayRealtime( 1 );
		}
		var lines = known.Values.Sum( x => x.Lines.Count( l => l.Sound is not null ) );
		mount.Say( $"{known.Count} conversations with {lines} lines, {made} recordings{(made == 0 ? ". They weren't found, so what's said is only written down" : "")}" );
	}

	/// <summary>Starts a conversation, whatever else is being said.</summary>
	public void Say( string name ) { if ( known.TryGetValue( name, out var one ) ) { one.Next = 0; Resume( name ); } }

	/// <summary>Goes on with one from where it was held.</summary>
	public void Resume( string name )
	{
		Stop();
		if ( !known.TryGetValue( name, out var one ) || one.Next >= one.Lines.Count ) return;
		current = one;
		left = 0;
	}

	/// <summary>Leaves off, to go on with it later.</summary>
	public void Hold() => Stop();

	public void Stop()
	{
		if ( handle.IsValid() ) handle.Stop( 0.08f );
		(handle, current) = (null, null);
	}

	/// <summary>Goes on with what's being said. Call it every frame.</summary>
	/// <param name="mouth">Where each of them is talking from, or null for somebody who's right here.</param>
	/// <param name="show">Shows what's said underneath, for so many seconds.</param>
	public void Update( Func<int, Vector3?> mouth, Action<string, float> show )
	{
		if ( current is null ) return;
		if ( handle.IsValid() && mouth( speaker ) is { } place ) handle.Position = place;
		if ( (left -= Time.Delta) > 0 ) return;
		if ( current.Next >= current.Lines.Count ) { (handle, current) = (null, null); return; }
		var line = current.Lines[current.Next++];
		if ( line.Sound is null ) { left = line.Pause; return; }
		speaker = line.Speaker;
		var some = recordings.GetValueOrDefault( (speaker < voices.Length ? voices[speaker] : "", line.Sound) );
		// Never the same version twice running
		var pick = 0;
		if ( some is { Count: > 1 } ) pick = last.TryGetValue( line.Sound, out var before ) ? (before + Game.Random.Int( 1, some.Count - 1 )) % some.Count : Game.Random.Int( some.Count - 1 );
		last[line.Sound] = pick;
		var heard = some is { Count: > 0 } ? some[pick] : null;
		var text = line.Text ?? Dialogue.Version( Texts, current.Name, heard?.Version ?? 1 );
		left = (heard?.Lasts ?? Dialogue.Takes( text )) + Breath;
		if ( !string.IsNullOrEmpty( text ) ) show( text, left );
		if ( heard?.File is null ) return;
		handle = Sound.PlayFile( heard.File );
		if ( !handle.IsValid() ) return;
		handle.Volume = heard.Loud;
		if ( mouth( speaker ) is { } from ) (handle.Position, handle.Distance) = (from, 2600);
		else
		{
			handle.ListenLocal = true;
			handle.SpacialBlend = 0;
			handle.DistanceAttenuation = handle.OcclusionEnabled = handle.ReverbEnabled = handle.AirAbsorption = false;
		}
	}
}
