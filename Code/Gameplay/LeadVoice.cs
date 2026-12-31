using RageMounts.Core;
using RageMounts.Core.Audio;
using RageMounts.Core.Graphics;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// What whoever is being played says in a fight, in their own voice: to those they shoot at, when they're hit or miss, run
/// out of bullets or are the last one standing. Niko, John and Jack have a few hundred lines for it. Anybody else has
/// whatever they'd say as one of the people on the street.
/// </summary>
internal sealed class LeadVoice
{
	/// <summary>How many different lines of each kind are kept. Once all of them were heard others take their place.</summary>
	const int Each = 9;
	/// <summary>Seconds they're quiet for after a line, at least and at most.</summary>
	const float Quiet = 4.5f, Quietest = 9;
	/// <summary>Inches within which somebody is part of the fight.</summary>
	const float Near = 3200;

	sealed class Lines { public List<(SoundFile File, float Loud)> Some = []; public int Next; public SoundFile Last; public bool Reading, None; }

	public static LeadVoice Current { get; private set; }

	readonly RagePawn pawn;
	readonly PlayerController player;
	readonly RageGameMount game;
	readonly LeadLines lead;
	readonly Dictionary<string, Lines> lines = [];
	PersonVoice other;
	SoundHandle saying, crying;
	float quietUntil, cried, looked;
	/// <summary>What they'll say in a moment, if nothing else comes up.</summary>
	(Moment What, Rival Whom, float At)? later;
	int missed, killed, foes;
	readonly Queue<float> innocents = [];
	float lastKill = -99, lastBlood = -99, lastHunted = -99, lastMenace = -99;
	Rival against;
	GameObject menaced;

	/// <summary>When they last had enough, after which Niko is angry for a while.</summary>
	float enraged = -99;

	public LeadVoice( RagePawn pawn, PlayerController player, RageGameMount game, string model )
	{
		(this.pawn, this.player, this.game) = (pawn, player, game);
		lead = LeadLines.Of( game.Game, model, Game.Random.Int( 0, 14 ) );
		if ( lead is null ) _ = Borrow( model );
		else foreach ( var moment in new[] { Moment.Cries, Moment.Shoots, Moment.Bleeds } ) Get( moment, Rival.Somebody );
		Current = this;
	}

	async Task Borrow( string model ) => other = await game.Voices.Of( model, game.IsWoman( model ) );

	public void Remove()
	{
		if ( Current == this ) Current = null;
		if ( saying.IsValid() ) saying.Stop( 0.2f );
		if ( crying.IsValid() ) crying.Stop( 0.2f );
	}

	static float Often => Math.Clamp( RageSystem.CombatLines, 0, 3 );
	bool Hushed => RageCutscenePlayer.Showing || RageMission.Holds || Often <= 0;
	Vector3 Mouth => pawn.WorldPosition + Vector3.Up * (pawn.Height - 8);

	// ---- What happens to them

	/// <summary>They fired a shot.</summary>
	/// <param name="hits">Whether it hit anybody.</param>
	/// <param name="aimed">Whether there was somebody to hit.</param>
	/// <param name="hiding">Whether they're behind something.</param>
	public void Fired( bool hits, bool aimed, bool hiding )
	{
		if ( hits ) missed = 0;
		else if ( aimed && ++missed >= 3 ) { missed = 0; if ( Say( Moment.Misses, against, 0.45f ) ) return; }
		if ( foes == 0 && RealTime.Now - lastBlood > 6 ) return;
		Say( hiding && foes > 1 ? Moment.Hides : Moment.Shoots, foes > 2 && Game.Random.Float() < 0.5f ? Rival.Many : against, 0.4f );
	}

	/// <summary>They pulled the trigger, and there was nothing left.</summary>
	public void Clicked( bool nothing ) { if ( nothing ) Say( Moment.Empty, against, 0.8f ); }
	public void Threw() => Say( Moment.Throws, against, 0.6f );
	/// <summary>They're reloading, with others around who aren't.</summary>
	public void Loads() { if ( foes > 0 ) Say( Moment.Loads, against, 0.45f ); }
	/// <summary>Trevor is losing it.</summary>
	public void Snaps() { enraged = RealTime.Now; if ( Game.Random.Float() < 0.75f ) later = (Moment.Rampages, Rival.Somebody, RealTime.Now + 0.8f); }
	/// <summary>They swung at somebody.</summary>
	public void Swung( bool hits, bool knife )
	{
		if ( Game.Random.Float() < 0.5f ) Cry( Moment.Strains );
		if ( hits && (knife || game.Game != RageGame.Rdr1) ) Say( Moment.Brawls, against, 0.35f );
	}
	/// <summary>Dead Eye is over.</summary>
	public void Refocused( int hits ) { if ( hits > 0 && Game.Random.Float() < 0.65f ) later = (Moment.Focused, against, RealTime.Now + 0.7f); }

	/// <summary>They were hit themselves.</summary>
	public void Bled( float damage )
	{
		lastBlood = RealTime.Now;
		if ( RealTime.Now - cried < 0.35f ) return;
		cried = RealTime.Now;
		Cry( damage > 14 ? Moment.Screams : Moment.Cries );
		if ( Game.Random.Float() < 0.3f ) later = (Moment.Bleeds, against, RealTime.Now + 0.9f);
	}

	/// <summary>A shot went right past them.</summary>
	public void Whistled() => Say( Moment.Whistles, against, 0.1f );

	/// <summary>They point a gun at somebody who wasn't after them.</summary>
	public void Menaces( RagePerson who )
	{
		if ( who.GameObject == menaced || who.Fight is not null || RealTime.Now - lastMenace < 9 ) return;
		(menaced, lastMenace) = (who.GameObject, RealTime.Now);
		Say( Moment.Menaces, Of( who ), 0.7f );
	}

	/// <summary>They hurt somebody.</summary>
	public void Hurt( RagePerson who, bool dead, bool blow )
	{
		lastBlood = RealTime.Now;
		if ( who.Fight is not null ) against = Of( who );
		if ( !dead ) return;
		(lastKill, killed) = (RealTime.Now, killed + 1);
		if ( blow ) { Say( Moment.Floors, Of( who ), 0.7f ); return; }
		if ( who.Fight is not null || who.Temper is Temper.Law or Temper.Gang ) return;
		innocents.Enqueue( RealTime.Now );
		while ( innocents.Count > 0 && RealTime.Now - innocents.Peek() > 45 ) innocents.Dequeue();
		if ( innocents.Count >= 4 ) { enraged = RealTime.Now; innocents.Clear(); later = (Moment.Rampages, Rival.Somebody, RealTime.Now + 0.5f); }
		else if ( Game.Random.Float() < 0.4f ) later = (Moment.Slaughters, Of( who ), RealTime.Now + 0.7f);
	}

	/// <summary>They killed an animal.</summary>
	public void Hunted( bool horse ) => later = Game.Random.Float() < 0.5f ? (horse ? Moment.Horse : Moment.Animal, Rival.Somebody, RealTime.Now + 0.8f) : later;

	Rival Of( RagePerson who )
	{
		var name = who.Named.ToLowerInvariant();
		if ( who.Temper == Temper.Law ) return Rival.Law;
		if ( name.Contains( "army" ) ) return Rival.Army;
		if ( name.Contains( "mex" ) || name.Contains( "_mh_" ) || name.Contains( "bandit" ) || name.Contains( "rebel" ) ) return Rival.Mexicans;
		if ( who.Temper == Temper.Gang ) return Rival.Outlaws;
		return who.Source?.IsWoman( who.Named ) == true ? Rival.Woman : Rival.Somebody;
	}

	/// <summary>Keeps up with who they're up against. Call it every frame.</summary>
	public void Update()
	{
		if ( saying.IsValid() ) { if ( saying.IsPlaying ) saying.Position = Mouth; else saying = null; }
		if ( crying.IsValid() ) { if ( crying.IsPlaying ) crying.Position = Mouth; else crying = null; }
		var now = RealTime.Now;
		if ( later is { } next && now >= next.At ) { later = null; Say( next.What, next.Whom, 1 ); }
		if ( now < looked ) return;
		looked = now + 0.4f;
		var men = pawn.Scene.GetAllComponents<RagePerson>().Where( x => !x.Dead && x.Fight is { } fight && fight.Foe == player.GameObject && x.WorldPosition.Distance( pawn.WorldPosition ) < Near ).ToArray();
		if ( men.Length > 0 ) against = men.Select( Of ).GroupBy( x => x ).MaxBy( x => x.Count() ).Key;
		// The last of several is down
		if ( men.Length == 0 && foes > 0 && killed >= 2 && now - lastKill < 5 ) later = (Moment.Wins, against, now + 1.1f);
		if ( men.Length == 0 && now - lastKill > 20 ) (killed, against) = (0, Rival.Somebody);
		foes = men.Length;
		if ( foes > 3 ) enraged = now;
		if ( RageLaw.Current is { Wanted: true } law && law.IsValid() && foes > 0 && Foe.Seat( player.GameObject ) is RageBody seat && Foe.Velocity( player.GameObject ).Length > 260 && now - lastHunted > 16 )
		{
			lastHunted = now + Game.Random.Float( 0, 14 );
			Say( Moment.Hunted, against, 0.8f );
		}
	}

	// ---- Saying it

	/// <param name="chance">How likely they are to say something about it at all, from 0 to 1.</param>
	bool Say( Moment moment, Rival rival, float chance )
	{
		if ( Hushed || RealTime.Now < quietUntil || saying.IsValid() && saying.IsPlaying || RageMission.Current is { Speaking: true } ) return false;
		if ( chance < 1 && Game.Random.Float() > chance * Math.Min( 1, Often ) ) return false;
		var said = lead is null ? Borrowed( moment ) : Get( moment, rival ) is { } some ? Play( some ) : null;
		if ( said is null ) return false;
		saying = said;
		quietUntil = RealTime.Now + Game.Random.Float( Quiet, Quietest ) / Math.Max( 0.5f, Often );
		return true;
	}

	/// <summary>A cry doesn't wait for anything, but it doesn't end what they're saying either.</summary>
	void Cry( Moment moment )
	{
		if ( Hushed || crying.IsValid() && crying.IsPlaying ) return;
		crying = lead is null ? Borrowed( moment ) : Get( moment, Rival.Somebody ) is { } some ? Play( some ) : null;
	}

	SoundHandle Borrowed( Moment moment )
	{
		Topic? topic = moment switch
		{
			Moment.Cries => Topic.Pain, Moment.Screams => Topic.Agony, Moment.Menaces or Moment.Bleeds or Moment.Floors => Topic.Angry,
			Moment.Shoots or Moment.Hides or Moment.Brawls => Topic.Fight, _ => null
		};
		return topic is { } it && other is not null ? other.Say( it, Mouth, 1, 2400 ) : null;
	}

	SoundHandle Play( Lines from )
	{
		if ( from.Some.Count > 1 && from.Some[from.Next].File == from.Last )
			from.Next = (from.Next + 1) % from.Some.Count;
		var (file, loud) = from.Some[from.Next++];
		from.Last = file;
		if ( from.Next >= from.Some.Count ) from.Next = 0;
		if ( Sound.PlayFile( file ) is not { } handle || !handle.IsValid() ) return null;
		(handle.Position, handle.Volume, handle.Distance) = (Mouth, loud, 2600);
		return handle;
	}

	/// <summary>Some lines for that, or null if they aren't here yet or there are none. Whatever isn't here is read for the next time.</summary>
	Lines Get( Moment moment, Rival rival )
	{
		var cry = moment is Moment.Cries or Moment.Screams;
		var voice = cry ? lead.Cry : moment == Moment.Strains ? lead.Strain : lead.Angry is not null && RealTime.Now - enraged < 60 ? lead.Angry : lead.Voice;
		if ( voice is null ) return null;
		return Get( voice, moment, rival ) ?? (voice == lead.Angry ? Get( lead.Voice, moment, rival ) : null);
	}

	Lines Get( string voice, Moment moment, Rival rival )
	{
		var cry = moment is Moment.Cries or Moment.Screams;
		var situations = LeadLines.Situations( game.Game, moment, rival );
		var start = cry || situations.Length < 2 ? 0 : Game.Random.Int( 0, situations.Length - 1 );
		bool queued = false;
		for ( var i = 0; i < situations.Length; i++ )
		{
			var situation = situations[(start + i) % situations.Length];
			var name = $"{voice}|{situation}";
			if ( !lines.TryGetValue( name, out var some ) ) lines[name] = some = new();
			if ( some.None ) continue;
			// All of them were heard, so it's time for some others
			if ( !queued && !some.Reading && some.Next == 0 && (some.Some.Count == 0 || !cry && some.Last is not null) )
			{
				queued = true;
				_ = Read( some, voice, situation );
			}
			if ( some.Some.Count > 0 ) return some;
		}
		return null;
	}

	async Task Read( Lines into, string voice, string situation )
	{
		into.Reading = true;
		try
		{
			var found = await game.Voices.Some( voice, situation, Each );
			if ( found.Count == 0 ) { into.None = into.Some.Count == 0; return; }
			(into.Some, into.Next) = (found.DistinctBy( x => x.Item1 ).ToList(), 0);
		}
		finally { into.Reading = false; }
	}
}
