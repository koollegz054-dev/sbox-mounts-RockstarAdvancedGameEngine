using Sandbox.Audio;
using Sandbox.Rendering;
using RageMounts.Core.Audio;
using RageMounts.Core.Graphics;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// What only one of GTA V's three leads can do. Michael slows time down on foot, Franklin does while he drives, and Trevor
/// can't be hurt for a while and hits harder. How long it lasts, how slow things get, its colours and its sounds are all the
/// game's own.
/// </summary>
internal sealed class Special
{
	/// <summary>How a picture looks with it on, from the game's own list of ways to change its colours.</summary>
	/// <param name="Dark">What the darks are tinted with, and <paramref name="Bright"/> the brights.</param>
	/// <param name="Cutoff">How soon something counts as bright.</param>
	sealed record Look( Vector3 Dark, Vector3 Bright, float Cutoff, float Saturation )
	{
		public static Look Between( Look a, Look b, float share ) => new( Vector3.Lerp( a.Dark, b.Dark, share ), Vector3.Lerp( a.Bright, b.Bright, share ), a.Cutoff.LerpTo( b.Cutoff, share ), a.Saturation.LerpTo( b.Saturation, share ) );
	}
	sealed record Edge( Vector3 Colour, float Size, float Contrast, float Lift, float Bulge = 0, float Grain = 0 );

	/// <param name="Who">Their model.</param>
	/// <param name="Slowness">How fast time goes, and <paramref name="Harder"/> how much more their hits do.</param>
	/// <param name="Muffled">Above how many hertz nothing else can be heard.</param>
	/// <param name="After">Seconds from the start of it to the sounds that go on for as long as it does.</param>
	/// <param name="Does">What it's for, to tell whoever has never used it.</param>
	/// <param name="Then">Something else that's heard once, when those begin, and thunder with it.</param>
	sealed record Kind( string Who, string Name, bool Driving, float Slowness, float Harder, bool Unhurt, Look Day, Look Night, Edge Rim, float Muffled, (uint Name, float Loud) Start, (uint Name, float Loud) Stop, (uint[] AnyOf, float Loud)[] Hums, float After, string Does, string Wrong, uint Then = 0 );

	/// <summary>How long a full one lasts, in seconds as they really go by, and the least that's needed to start.</summary>
	const float Lasts = 30, Least = 0.05f;
	/// <summary>Seconds until one that's used up is back by itself, and what a kill, a hit in the head and being hurt give back.</summary>
	const float BackIn = 100, ForKill = 0.08f, ForHead = 0.08f, ForHurt = 0.004f;
	/// <summary>How fast Franklin has to go to get his back sooner, in inches a second, and how much sooner.</summary>
	const float Fast = 900, Sooner = 3;

	static readonly Vector3 Plain = Vector3.One, Warm = new( 1, 1, 0.682f );
	static readonly Kind[] Kinds =
	[
		new( "player_zero", "Michael", false, 0.3f, 1, false,
			new( new( 0.110f, 0.420f, 0.667f ), Warm, 4.24f, 0.688f ), new( new( 0.259f, 0.447f, 1 ), Warm, 1.75f, 0.79f ),
			new( new( 0.11f, 0.086f, 0.024f ), 6.5f, 0.178f, 1.4f ), 1500,
			(0xa5110682, 0.8f), (0x757cabc9, 0.9f), [([0xce1d9343, 0x265223f0, 0x74f0d42b, 0x2d59f25a, 0x55e3b9af], 0.22f), ([0xd2f42455, 0x3c3c76e4, 0x477b8d62, 0x20c7bffb, 0x29d1d20f], 0.7f)], 0,
			"slow time down", "Michael can only slow time down on foot" ),
		new( "player_one", "Franklin", true, 0.325f, 1, false,
			new( new( 0.690f, 1, 0.275f ), Plain, 1.75f, 0.79f ), new( new( 0.478f, 1, 0.267f ), Plain, 1.454f, 1.268f ),
			new( new( 0.11f, 0.09f, 0.027f ), 6.5f, 0.178f, 1.25f ), 1800,
			(0xe82b0578, 0.95f), (0xbb6bd141, 0.8f), [([0x720f7dbf, 0xd23d725a, 0x5ee5dd25, 0xa8127486], 0.35f), ([0x2d7991d7], 0.4f), ([0x6cb939fa], 0.4f)], 0.52f,
			"slow time down while you drive", "Franklin can only slow time down while he drives" ),
		new( "player_two", "Trevor", false, 0.8f, 2, true,
			new( new( 1, 0.145f, 0 ), new( 0.639f, 1, 0 ), 0.912f, 0.87f ), new( new( 1, 0.145f, 0 ), new( 0.639f, 1, 0 ), 0.912f, 0.87f ),
			new( new( 0.165f, 0.031f, 0.031f ), 2.5f, 0.112f, 1.7f, -0.55f, 0.03f ), 5200,
			// The two in the middle are engines, one growling so low it's more felt than heard and one that's all throat. The last is what's left of others above everything else.
			(0x127a7454, 0.9f), (0xf34ab4de, 0.65f), [([0x8d5f2b23], 0.42f), ([0x9d473496], 0.42f), ([0x9db1e37b], 0.3f), ([0x2a325223], 0.3f), ([0x1beda2ab], 0.3f), ([0x8ae0008a], 0.3f), ([0x054fe2b8], 0.7f)], 1,
			"nothing can hurt you for a while, and you hit twice as hard", "Trevor has to be on foot to lose it", 0xa17760e9 ),
	];

	/// <summary>What anybody has left of theirs, for when they're picked again.</summary>
	static readonly Dictionary<string, float> remaining = [];
	/// <summary>Whether whoever is at this PC has found out how yet.</summary>
	static bool known;
	/// <summary>How much slower everything around them sounds.</summary>
	internal static float Drag { get; private set; } = 1;

	readonly RageGameMount game;
	readonly Kind kind;
	readonly Scene scene;
	readonly List<(SoundHandle Handle, float Loud)> humming = [];
	readonly List<uint> hums = [];
	readonly LowPassProcessor muffler = new() { Frequency = 20000 };
	Mixer muffled;
	CommandList list;
	CameraComponent seenBy;
	Material picture;
	bool slowed, broken, hummed;
	RageVehicle car;
	float eased, since, wrong;

	/// <summary>How much of it is left, from 0 to 1.</summary>
	public float Left { get; private set; }
	public bool On { get; private set; }
	/// <summary>Whether nothing can hurt them now.</summary>
	public bool Unhurt => On && kind.Unhurt;
	/// <summary>How much more their hits do.</summary>
	public float Harder => On ? kind.Harder : 1;

	Special( RageGameMount game, Kind kind, Scene scene )
	{
		(this.game, this.kind, this.scene) = (game, kind, scene);
		Left = remaining.GetValueOrDefault( kind.Who, 1 );
		_ = Learn();
	}

	/// <summary>What somebody can do, or null if they can't do more than anyone else.</summary>
	public static Special Of( RageGameMount game, string who, Scene scene ) =>
		game.Game == RageGame.GtaV && Kinds.FirstOrDefault( x => x.Who.Equals( who, StringComparison.OrdinalIgnoreCase ) ) is { } kind ? new( game, kind, scene ) : null;

	/// <summary>Gets its sounds from the game, on other threads.</summary>
	async Task Learn()
	{
		if ( kind.Then != 0 && await GameTask.RunInThreadAsync( Thunder ) is { } roll ) thunder = RageSoundLoader.Create( roll, $"{game.Ident}/sounds/thunder.vsnd" );
		foreach ( var (any, _) in kind.Hums ) hums.Add( any[Game.Random.Int( 0, any.Length - 1 )] );
		await game.Sounds.Fetch( [kind.Start.Name, kind.Stop.Name, kind.Then] );
		await game.Sounds.FetchLoops( hums );
		game.SayOnce( $"{kind.Name}'s own: {kind.Does}. {new[] { kind.Start.Name, kind.Stop.Name, kind.Then }.Count( game.Sounds.Has ) + hums.Count( x => game.Sounds.Loop( x ) is not null )} of {(kind.Then == 0 ? 2 : 3) + hums.Count} sounds for it" );
	}

	/// <summary>
	/// The game has a synthesizer roll for three seconds as Trevor loses it. There's no recording of that, so this is one made to
	/// the same length: a drum that keeps getting deeper, driven hard enough to be heard on small speakers too.
	/// </summary>
	static RagePcm Thunder()
	{
		const int rate = 32000;
		var samples = new short[rate * 3];
		var random = new Random( 5 );
		float phase = 0, dull = 0, duller = 0;
		for ( var i = 0; i < samples.Length; i++ )
		{
			var time = i / (float)rate;
			phase += MathF.Tau * (33 + 58 * MathF.Exp( -time * 3 )) / rate;
			var strength = Math.Min( 1, time / 0.012f ) * MathF.Exp( -time * 1.2f ) * Math.Min( 1, (3 - time) * 3 );
			dull += (random.NextSingle() * 2 - 1 - dull) * 0.09f;
			duller += (dull - duller) * 0.09f;
			var drum = MathF.Tanh( (MathF.Sin( phase ) + 0.35f * MathF.Sin( phase * 2.02f )) * 4.5f * strength );
			var gravel = duller * 5 * strength * (0.65f + 0.35f * MathF.Sin( time * MathF.Tau * 13 ));
			samples[i] = (short)(Math.Clamp( drum * 0.62f + gravel * 0.45f, -1, 1 ) * 30000);
		}
		return new( 0, rate, 1, Adpcm.ToBytes( samples ) );
	}
	SoundFile thunder;

	/// <param name="control">Whether the keys are theirs, and not some menu's.</param>
	/// <param name="driving">What they're driving, or null.</param>
	/// <param name="seated">Whether they're sitting in or on something.</param>
	public void Update( bool control, RageVehicle driving, bool seated )
	{
		// It's their time that counts, not everybody else's
		var delta = RealTime.SmoothDelta;
		since += delta;
		wrong -= delta;
		var can = Can( driving, seated );
		if ( control && (Input.Keyboard.Pressed( "CAPSLOCK" ) || Input.Keyboard.Pressed( "MOUSE3" )) )
		{
			if ( On ) End();
			else if ( !can ) wrong = 3;
			else if ( Left >= Least ) Begin();
		}
		if ( On && (!can || Left <= 0) ) End();
		var quick = kind.Driving && driving is not null && MathF.Abs( driving.Speed ) > Fast ? Sooner : 1;
		Left = Math.Clamp( Left + (On ? -delta / Lasts : delta / BackIn * quick), 0, 1 );
		remaining[kind.Who] = Left;
		if ( car != driving && car.IsValid() ) car.Nimble = 1;
		car = driving;
		if ( car is not null ) car.Nimble = On ? 1.9f : 1;

		eased = Math.Clamp( eased + delta * (On ? 3.4f : -2.4f), 0, 1 );
		var share = eased * eased * (3 - 2 * eased);
		Slow( share );
		Muffle( share );
		Show( share );
		if ( On && !hummed && since > kind.After ) Hum();
	}

	bool Can( RageVehicle driving, bool seated ) => kind.Driving ? driving is not null : !seated;

	/// <summary>Somebody died of their hits, which gives some of it back.</summary>
	public void Killed( bool head ) => Left = Math.Min( 1, Left + ForKill + (head ? ForHead : 0) );

	/// <summary>Something hurt them, or would have.</summary>
	public void Hurt( float much ) { if ( kind.Unhurt && !On ) Left = Math.Min( 1, Left + much * ForHurt ); }

	void Begin()
	{
		(On, since, hummed, known) = (true, 0, false, true);
		if ( kind.Unhurt ) LeadVoice.Current?.Snaps();
		Hear( kind.Start );
	}

	void Hum()
	{
		hummed = true;
		if ( kind.Then != 0 ) Hear( (kind.Then, 0.45f) );
		if ( thunder is not null && Sound.PlayFile( thunder ) is { } roll && roll.IsValid() )
		{
			DeadEye.Inside( roll );
			(roll.TargetMixer, roll.Volume) = (Clear, 0.8f);
		}
		for ( var i = 0; i < hums.Count; i++ )
		{
			if ( game.Sounds.Loop( hums[i] ) is not { } round || Sound.PlayFile( round.File ) is not { } handle || !handle.IsValid() ) continue;
			DeadEye.Inside( handle );
			handle.TargetMixer = Clear;
			(handle.Volume, handle.Pitch) = (0, round.Fast);
			humming.Add( (handle, kind.Hums[i].Loud) );
		}
	}

	/// <summary>Has it end at once, without a sound, for when there's something to watch.</summary>
	public void Stop() => End( quietly: true );

	void End( bool quietly = false )
	{
		if ( !On ) return;
		On = false;
		foreach ( var (hum, _) in humming ) if ( hum.IsValid() ) hum.Stop( 0.35f );
		humming.Clear();
		if ( !quietly ) Hear( kind.Stop );
	}

	/// <summary>Takes back everything it does, for when nobody is playing any more.</summary>
	public void Remove()
	{
		End( quietly: true );
		if ( car.IsValid() ) car.Nimble = 1;
		eased = 0;
		Slow( 0 );
		Muffle( 0 );
		Show( 0 );
	}

	// ---- What it does to everything around them

	/// <summary>Only the player at this PC may slow a game down, and only while nobody else is in it.</summary>
	void Slow( float share )
	{
		if ( !scene.IsValid() || share <= 0 && !slowed ) return;
		var speed = share > 0 && Pace.May ? MathX.Lerp( 1, kind.Slowness, share ) : 1;
		slowed = speed < 1;
		Pace.Ask( scene, "special", speed );
		Drag = MathF.Pow( speed, 0.35f );
	}

	/// <summary>Whatever they hear of their own isn't muffled along with the rest.</summary>
	static Mixer Clear => Mixer.FindMixerByName( "UI" ) ?? Mixer.Master;

	void Muffle( float share )
	{
		foreach ( var (hum, loud) in humming ) if ( hum.IsValid() ) hum.Volume = loud * share;
		if ( share <= 0 )
		{
			muffled?.RemoveProcessor( muffler );
			muffled = null;
			return;
		}
		// By octaves, as ears do
		muffler.Frequency = 18000 * MathF.Pow( kind.Muffled / 18000, share );
		if ( muffled is not null ) return;
		muffled = Mixer.FindMixerByName( "Game" ) ?? Mixer.Default;
		muffled?.AddProcessor( muffler );
	}

	/// <summary>Colours the whole picture on top of whatever else does, on any map.</summary>
	void Show( float share )
	{
		var camera = scene.IsValid() ? scene.Camera : null;
		if ( seenBy is not null && (share <= 0 || seenBy != camera) )
		{
			if ( seenBy.IsValid() ) seenBy.RemoveCommandList( list );
			seenBy = null;
		}
		if ( share <= 0 || broken || !camera.IsValid() ) return;
		if ( picture is null )
		{
			picture = Material.Create( "rage_special", "shaders/rage_special.shader" );
			if ( !picture.IsValid() || picture.IsError ) { (broken, picture) = (true, null); return; }
			list = new CommandList( "RAGE special" );
			list.Attributes.GrabFrameTexture( "ColorBuffer" );
			list.Blit( picture );
		}
		// The game has one for the day and another for the night
		var look = Look.Between( kind.Day, kind.Night, WorldAir.Current is { } air ? Darkness( air.Hour ) : 0 );
		picture.Set( "g_flShare", share );
		picture.Set( "g_vDark", look.Dark );
		picture.Set( "g_vBright", look.Bright );
		picture.Set( "g_flCutoff", look.Cutoff );
		picture.Set( "g_flSaturation", look.Saturation );
		picture.Set( "g_vEdge", kind.Rim.Colour );
		picture.Set( "g_flEdgeSize", kind.Rim.Size );
		picture.Set( "g_flEdgeContrast", kind.Rim.Contrast );
		picture.Set( "g_flLift", kind.Rim.Lift );
		picture.Set( "g_flBulge", kind.Rim.Bulge );
		picture.Set( "g_flGrain", kind.Rim.Grain );
		picture.Set( "g_flFlash", On ? 0.9f * MathF.Exp( -since * 7 ) : 0 );
		picture.Set( "g_flSeed", RealTime.Now % 7 );
		if ( seenBy is not null ) return;
		seenBy = camera;
		seenBy.AddCommandList( list, Stage.AfterPostProcess, 4000 );
	}

	/// <summary>How much of a night it is at an hour, from 0 to 1.</summary>
	internal static float Darkness( float hour ) => Math.Clamp( (MathF.Abs( hour - 13 ) - 5.5f) / 2, 0, 1 );

	void Hear( (uint Name, float Loud) what )
	{
		if ( game.Sounds.Play( what.Name, 0, 1 ) is not { } handle ) return;
		DeadEye.Inside( handle );
		(handle.TargetMixer, handle.Volume, handle.Pitch) = (Clear, what.Loud, 1);
	}

	// ---- What's on the screen

	static readonly Color Yellow = new( 0.94f, 0.78f, 0.31f );

	/// <summary>Whether to show how much is left here, for when it isn't next to their health.</summary>
	public bool ShowsLeft { get; set; } = true;

	/// <summary>How much of it is left, and how to use it for whoever hasn't.</summary>
	public void Draw( RageVehicle driving, bool seated )
	{
		var can = Can( driving, seated );
		if ( !scene.IsValid() || scene.Camera is not { } camera || !camera.IsValid() ) return;
		if ( wrong <= 0 && !On && !can && Left > 0.99f ) return;
		using var painter = camera.BeginHud();
		var size = Screen.Size;
		var scale = size.y / 1080;
		// Without its picture there has to be something to see it by
		if ( broken && eased > 0 ) Block( painter, new Rect( 0, 0, size.x, size.y ), new Color( kind.Day.Dark.x, kind.Day.Dark.y, kind.Day.Dark.z, 0.22f * eased ) );
		var bar = new Rect( size.x / 2 - 90 * scale, size.y - 46 * scale, 180 * scale, 7 * scale );
		if ( ShowsLeft )
		{
			Block( painter, bar, Color.Black.WithAlpha( 0.5f ) );
			var glow = On ? 0.75f + 0.25f * MathF.Sin( RealTime.Now * 9 ) : 1;
			Block( painter, new Rect( bar.Left, bar.Top, bar.Width * Left, bar.Height ), Yellow.WithAlpha( glow ) );
		}
		var says = wrong > 0 ? kind.Wrong : known || On || !can ? null : $"CAPS LOCK: {kind.Does}";
		if ( says is null ) return;
		var style = TextStyle.Default.WithSize( 18 * scale ).WithBold().WithAlignment( TextFlag.Center );
		var box = new Rect( size.x / 2 - 500 * scale, bar.Top - 40 * scale, 1000 * scale, 28 * scale );
		painter.TextStyle = style.WithColor( Color.Black.WithAlpha( 0.7f ) );
		painter.Text( says, new Rect( box.Left + 1.5f * scale, box.Top + 1.5f * scale, box.Width, box.Height ) );
		painter.TextStyle = style.WithColor( Color.White );
		painter.Text( says, box );
	}

	static void Block( Painter painter, Rect rect, Color colour ) { painter.Stroke = Stroke.None; painter.Fill = colour; painter.Rect( rect ); }
}
