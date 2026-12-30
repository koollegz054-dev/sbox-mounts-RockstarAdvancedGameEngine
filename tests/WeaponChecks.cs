using System.Buffers.Binary;
using System.Text;
using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Graphics;
using RageMounts.Core.Weapons;

/// <summary>Checks for weapons: what they do, what they sound like and how they're used. All of the data is made up here.</summary>
static class WeaponChecks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "GTA IV's weapons are read from its own table", GtaTable ),
		( "RDR1's weapons come from its kinds and what sets each apart", RdrTable ),
		( "Lists of sounds give every recording, and how loud and high it is", Sounds ),
		( "Broken lists of sounds are turned down", BrokenSounds ),
		( "Recordings are mixed in time and at the right speed", Mixing ),
		( "GTA IV's animations say when things happen in them", Moments ),
		( "Guns fire as fast as they should, run out and are loaded again", Shooting ),
		( "Going from one gun to another is one movement", Switching ),
		( "Guns that take one round at a time can be fired halfway through", OneByOne ),
		( "Blows land once, and what's thrown leaves the hand once", BlowsAndThrows ),
		( "Riders aim to the side they look at", Riding )
	];

	const string Table = """
		<weaponinfo>
		<weapon type="PISTOL"><data slot="HANDGUN" firetype="INSTANT_HIT" damagetype="BULLET" group="PISTOL_SMALL" targetrange="45.0" weaponrange="50.0" clipsize="17" ammomax="1500" timebetweenshots="333">
		 <damage base="25" networkplayermod="3.0"/><physics force="80.0"/><reload time="2000"/><aiming accuracy="0.5"><offset x="1"/></aiming></data><assets model="w_glock"><anim group="gun@handgun"/><particles><muzzle fx="muz_pistol"/></particles></assets></weapon>
		<weapon type="SHOTGUN"><data slot="SHOTGUN" firetype="INSTANT_HIT" damagetype="BULLET" weaponrange="35.0" clipsize="8" ammomax="80" timebetweenshots="1233"><damage base="20"/><aiming accuracy="0.08"/></data><assets model="w_shotgun"><anim group="gun@shotgun"/></assets></weapon>
		<weapon type="SNIPERRIFLE"><data slot="SNIPER" damagetype="BULLET" weaponrange="1500.0" clipsize="10" ammomax="50" timebetweenshots="400"><damage base="20" fps="75"/><aiming accuracy="10.0" accuracyfps="0.0"/></data><assets model="w_psg1"><anim group="gun@rifle"/></assets></weapon>
		<weapon type="GRENADE"><data slot="THROWN" firetype="PROJECTILE" damagetype="EXPLOSIVE" clipsize="1" ammomax="25"><projectile type="GRENADE"><explosion/><thrown fusetime="2500"/></projectile></data><assets model="w_grenade"/></weapon>
		<weapon type="RLAUNCHER"><data slot="HEAVY" damagetype="EXPLOSIVE" clipsize="1" ammomax="8"/><assets model="rpg"><anim group="gun@rocket"/></assets></weapon>
		<weapon type="ROCKET"><data slot="THROWN" damagetype="EXPLOSIVE"/><assets model="cj_rpg_rocket"/></weapon>
		<weapon type="UNARMED"><data slot="UNARMED"/></weapon>
		</weaponinfo>
		""";

	static void GtaTable()
	{
		var all = GtaWeapons.Read( Table ).ToDictionary( x => x.Model );
		Check.Equal( "rpg w_glock w_grenade w_psg1 w_shotgun", string.Join( ' ', all.Keys.Order( StringComparer.Ordinal ) ) );
		var pistol = all["w_glock"];
		Check.Equal( ("Pistol", WeaponKind.Pistol, 25f, 17, 1500, 50f, "gun@handgun"), (pistol.Title, pistol.Kind, pistol.Damage, pistol.Clip, pistol.Most, pistol.Range, pistol.Group) );
		Check.Near( 0.333f, pistol.Interval );
		Check.Equal( (80f, 1, true), (pistol.Force, pistol.Pellets, pistol.Automatic) );
		// Every pellet does that much, and they spread further than bullets do
		var shotgun = all["w_shotgun"];
		Check.Equal( (8, 20f, true), (shotgun.Pellets, shotgun.Damage, shotgun.Spread > pistol.Spread) );
		Check.Equal( (75f, true), (all["w_psg1"].Damage, all["w_psg1"].Spread < 0.1f) );
		Check.Equal( (2.5f, true, 7f), (all["w_grenade"].Fuse, all["w_grenade"].Thrown, all["w_grenade"].Blast) );
		Check.Equal( ("cj_rpg_rocket", 7, true), (all["rpg"].Missile, all["rpg"].Slot, all["rpg"].Gun) );
		Check.Equal( 0, GtaWeapons.Read( null ).Count() + GtaWeapons.Read( "<weapon type=\"X\"" ).Count() );
	}

	static void RdrTable()
	{
		string Read( string file ) => file == "base_shotgun.weap" ? "\tHitPoints 30\n\tProjectileSpreadAngle\t8.0\n" : "\tMaxHitPoints 900\n\tHitPoints\t 15\n\tImpulse 40\n";
		var cattleman = RdrWeapons.For( "revolver_cattleman01x", Read );
		Check.Equal( ("Cattleman Revolver", WeaponKind.Pistol, 6, false), (cattleman.Title, cattleman.Kind, cattleman.Clip, cattleman.Automatic) );
		// Half of an ordinary person's health, before what the gun itself adds or takes off
		Check.True( cattleman.Damage is > 25 and < 80 );
		Check.True( RdrWeapons.For( "revolver_lemat01x", Read ).Damage > cattleman.Damage );
		Check.Equal( cattleman.Damage, RdrWeapons.For( "revolver_cattleman02x", Read ).Damage );
		Check.True( RdrWeapons.For( "revolver_cattleman02x", Read ).Title != cattleman.Title );
		var shotgun = RdrWeapons.For( "shotgun_pumpaction01x", Read );
		Check.Equal( (8, 4f, 6), (shotgun.Pellets, shotgun.Spread, shotgun.Clip) );
		Check.Equal( (true, 7f), (RdrWeapons.For( "throw_dynamite01x", Read ).Thrown, RdrWeapons.For( "throw_dynamite01x", _ => null ).Blast) );
		Check.Equal( null, RdrWeapons.For( "p_gen_bottle01x", Read ) );
		Check.Equal( null, RdrWeapons.For( "revolver_cattlemanholster", Read ) );
	}

	/// <summary>A list of sounds, as both games keep them.</summary>
	static byte[] List( string[] banks, params (string Name, byte[] Record)[] sounds )
	{
		var data = sounds.SelectMany( x => x.Record ).ToArray();
		var texts = new List<byte>();
		var offsets = new List<int>();
		foreach ( var bank in banks ) { offsets.Add( texts.Count ); texts.AddRange( Encoding.ASCII.GetBytes( bank + "\0" ) ); }
		var file = new List<byte>();
		void Int( int x ) => file.AddRange( BitConverter.GetBytes( x ) );
		Int( 9 ); Int( data.Length );
		file.AddRange( data );
		Int( 4 + banks.Length * 4 + texts.Count ); Int( banks.Length );
		foreach ( var x in offsets ) Int( x );
		file.AddRange( texts );
		Int( sounds.Length ); Int( 0 );
		var at = 0;
		foreach ( var (name, record) in sounds )
		{
			file.Add( (byte)name.Length );
			file.AddRange( Encoding.ASCII.GetBytes( name ) );
			Int( at ); Int( record.Length );
			at += record.Length;
		}
		return [.. file];
	}

	/// <summary>A record of one kind, with the things it changes. Those are numbered, and take up room in that order.</summary>
	static byte[] Record( byte kind, (int Which, short Value)[] changes, params byte[][] rest )
	{
		var record = new List<byte> { kind };
		record.AddRange( new byte[10] );
		record.AddRange( BitConverter.GetBytes( changes.Aggregate( 0u, ( x, c ) => x | 1u << c.Which ) ) );
		foreach ( var (_, value) in changes.OrderBy( x => x.Which ) ) record.AddRange( BitConverter.GetBytes( value ) );
		record.Add( 0 );
		foreach ( var part in rest ) record.AddRange( part );
		return [.. record];
	}
	static byte[] Named( string name ) => BitConverter.GetBytes( RageHash.Of( name ) );
	static byte[] Chance( string name ) => [.. Named( name ), .. BitConverter.GetBytes( 1f )];

	static SoundTable Shots() => new( List( ["SFX\\GUNS"],
		( "SHOT", Record( 13, [(0, -600)], [2], Chance( "BANG" ), Chance( "ECHO" ) ) ),
		( "BANG", Record( 14, [], [2], Chance( "BANG_A" ), Chance( "BANG_B" ) ) ),
		( "BANG_A", Record( 12, [], Named( "SFX\\GUNS" ), BitConverter.GetBytes( 1u ) ) ),
		( "BANG_B", Record( 12, [(2, 1200)], Named( "SFX\\GUNS" ), BitConverter.GetBytes( 2u ) ) ),
		( "ECHO", Record( 12, [(0, -600), (6, 250)], Named( "SFX\\GUNS" ), BitConverter.GetBytes( 3u ) ) ),
		( "ROUND", Record( 1, [], Named( "ROUND" ) ) ) ) );

	static void Sounds()
	{
		var script = new SoundScript( [Shots()], RageGame.GtaIv );
		Check.Equal( "SFX\\GUNS", script.Bank( RageHash.Of( "SFX\\GUNS" ) ) );
		var shot = RageHash.Of( "SHOT" );
		Check.Equal( "1 2 3", string.Join( ' ', script.Everything( shot ).Select( x => x.Wave ).Order() ) );
		var bangs = new HashSet<uint>();
		for ( var i = 0; i < 40; i++ )
		{
			var pieces = script.Pieces( shot, new Random( i ) );
			Check.Equal( 2, pieces.Count );
			bangs.Add( pieces[0].Wave );
			// Six decibels down is half as loud, and six more half of that
			Check.True( MathF.Abs( pieces[0].Loud - 0.501f ) < 0.01f && MathF.Abs( pieces[1].Loud - 0.251f ) < 0.01f );
			Check.Near( pieces[0].Wave == 2 ? 2 : 1, pieces[0].Fast );
			Check.Near( 0.25f, pieces[1].Delay );
		}
		Check.Equal( 2, bangs.Count );
		// One that's made of itself doesn't go on for ever
		Check.Equal( 0, script.Pieces( RageHash.Of( "ROUND" ), new Random( 1 ) ).Count + script.Everything( RageHash.Of( "ROUND" ) ).Count );
		Check.Equal( (shot, 0u), (script.Near( shot + 90 ), script.Near( shot + 5000 )) );
	}

	static void BrokenSounds()
	{
		var good = List( ["A"], ( "SHOT", Record( 12, [], Named( "A" ), new byte[4] ) ) );
		Check.Throws<RageFormatException>( () => new SoundTable( [] ) );
		Check.Throws<RageFormatException>( () => new SoundTable( good[..^6] ) );
		Check.Throws<RageFormatException>( () => new SoundTable( [.. new byte[4], 255, 255, 255, 127, .. new byte[64]] ) );
	}

	static void Mixing()
	{
		var tone = new short[22050];
		for ( var i = 0; i < tone.Length; i++ ) tone[i] = 8000;
		(short[], int, float)? Find( uint bank, uint wave ) => wave == 9 ? null : (tone, 22050, 1);
		Check.Equal( null, SoundMixer.Mix( [new( 1, 9, 1, 1, 0, 0 )], Find ) );
		// Half a second later, twice as fast, so it's done at the same time as one that starts at once
		var made = SoundMixer.Mix( [new( 1, 1, 1, 1, 0.2f, 0 ), new( 1, 2, 1, 2, 0.7f, 0 )], Find );
		Check.Equal( (44100, 44100), (made.Rate, made.Samples.Length) );
		Check.True( made.Samples[30000] > made.Samples[10000] * 1.9f );
		Check.True( SoundMixer.Mix( [new( 1, 1, 1, 1, 0, 0.75f )], Find ).Samples.Length is > 11020 and < 11030 );
	}

	/// <summary>One of GTA IV's, whose switches come on for a frame each.</summary>
	static RageClip Marked( string name, float seconds, params (float At, int Flags)[] marks ) => MovementChecks.Clip( name, seconds,
		(TrackId.MoverPosition, 0, _ => [0, 0, 0]), (TrackId.Switches, 0, t => [marks.Where( x => MathF.Abs( x.At - t ) < 0.01f ).Sum( x => x.Flags )]) );

	static readonly List<RageClip> Handgun =
	[
		Marked( "fire", 2, (0.2f, CueFlags.Aimed), (1, CueFlags.LoopStart), (1.1f, CueFlags.Shot), (1.3f, CueFlags.LoopEnd) ), Marked( "reload", 1.5f, (1, CueFlags.LoopStart) ),
		Marked( "unholster", 0.6f, (0.3f, CueFlags.Shown) ), Marked( "holster", 0.6f, (0.4f, CueFlags.Hidden) )
	];

	static WeaponSpec Pistol( int clip = 3, float interval = 0.25f ) => new( RageGame.GtaIv, "w_test", "TEST", "Test", WeaponKind.Pistol ) { Clip = clip, Most = 10, Interval = interval, Automatic = true, Group = "gun@test" };

	static ArmSet Arms( WeaponSpec spec, List<RageClip> clips ) => ArmSet.Build( spec?.Game ?? RageGame.GtaIv, spec?.Game == RageGame.Rdr1 ? RageAxes.YUp : RageAxes.ZUp, new RageSkeleton { Bones = [] }, spec,
		( _, wanted ) => clips.Where( x => wanted is null || wanted( x.Name ) ).ToList() );

	static void Moments()
	{
		var arms = Arms( Pistol(), Handgun );
		Check.Equal( "fire fire fire fire", string.Join( ' ', new[] { arms.Raise, arms.Hold, arms.Fire, arms.Lower }.Select( x => x.Clip.Name ) ) );
		Check.True( MathF.Abs( arms.Raise.Duration - 0.2f ) < 0.02f && MathF.Abs( arms.Fire.From - 1.1f ) < 0.02f && MathF.Abs( arms.Lower.From - 1.3f ) < 0.02f );
		Check.True( MathF.Abs( arms.Load.Moment - 1 ) < 0.02f && MathF.Abs( arms.Draw.Shown - 0.3f ) < 0.02f );
		Check.True( arms.Works && !Arms( Pistol(), [] ).Works );
	}

	/// <summary>Someone with a weapon, stepped along at sixty frames a second.</summary>
	sealed class Hands( WeaponSpec spec, ArmSet arms, int loaded, int spare )
	{
		public readonly Gunplay Play = Take( spec, arms, loaded, spare );
		public readonly List<(float At, Happens What)> Did = [];
		readonly List<Layer> layers = [];
		public float Now;
		bool held;

		static Gunplay Take( WeaponSpec spec, ArmSet arms, int loaded, int spare ) { var play = new Gunplay(); play.Take( spec, arms, loaded, spare ); return play; }

		public Hands For( float seconds, bool aim = false, bool fire = false, bool reload = false, float? side = null )
		{
			var happenings = new List<Happening>();
			for ( var t = 0f; t < seconds - 0.001f; t += 1 / 60f, Now += 1 / 60f )
			{
				Play.Advance( 1 / 60f, new Order( aim, fire, fire && !held, reload, false, false, side ), happenings );
				(held, reload) = (fire, false);
				foreach ( var x in happenings ) Did.Add( (Now, x.What) );
				happenings.Clear();
				Play.Collect( layers );
				if ( layers.Count > 0 && MathF.Abs( layers.Sum( x => x.Weight ) - 1 ) > 0.01f ) throw new InvalidOperationException( $"{Play.State} is shown {layers.Sum( x => x.Weight ):0.00} times over" );
			}
			return this;
		}
		public string Showing => layers.Count == 0 ? "" : layers[0].Clip.Name;
		public int Count( Happens what ) => Did.Count( x => x.What == what );
	}

	static void Shooting()
	{
		var spec = Pistol();
		var hands = new Hands( spec, Arms( spec, Handgun ), 3, 4 ).For( 0.8f );
		Check.Equal( (1, true, Gunplay.Doing.Ready), (hands.Count( Happens.Shown ), hands.Play.InHand, hands.Play.State) );
		hands.For( 0.5f, aim: true );
		Check.Equal( (Gunplay.Doing.Aiming, 0), (hands.Play.State, hands.Count( Happens.Shot )) );
		hands.For( 0.74f, aim: true, fire: true );
		var shots = hands.Did.Where( x => x.What == Happens.Shot ).Select( x => x.At ).ToArray();
		Check.Equal( 3, shots.Length );
		// No sooner than it can, and at most a frame later
		for ( var i = 1; i < shots.Length; i++ ) Check.True( shots[i] - shots[i - 1] is >= 0.249f and < 0.285f );
		// Out, so it's loaded without being asked, with all there is left
		hands.For( 3, aim: true );
		Check.Equal( (3, 1, 1), (hands.Play.Loaded, hands.Play.Spare, hands.Count( Happens.Loaded )) );
		hands.For( 0.3f, aim: true, fire: true ).For( 0.1f, aim: true, reload: true ).For( 2, aim: true );
		Check.Equal( 0, hands.Play.Spare );
		// Nothing left at all only clicks
		hands.For( 3, aim: true, fire: true ).For( 0.2f, aim: true );
		var before = hands.Count( Happens.Shot );
		hands.For( 0.1f, aim: true, fire: true );
		Check.Equal( (0, before, true), (hands.Play.Loaded, hands.Count( Happens.Shot ), hands.Count( Happens.Click ) > 0) );
		// It comes down again, and goes away when it's told to
		hands.For( 1.5f );
		Check.Equal( (Gunplay.Doing.Ready, 0f), (hands.Play.State, hands.Play.Up) );
		var over = new List<Happening>();
		for ( var i = 0; i < 90 && !hands.Play.PutAway( over ); i++ ) hands.For( 1 / 60f );
		Check.Equal( (false, 1), (hands.Play.InHand, hands.Count( Happens.Hidden ) + over.Count( x => x.What == Happens.Hidden )) );
	}

	static void Switching()
	{
		var spec = Pistol();
		var hands = new Hands( spec, Arms( spec, Handgun ), 3, 4 ).For( 0.8f );
		var (over, layers, was, put) = (new List<Happening>(), new List<Layer>(), new Dictionary<string, float>(), false);
		// Nothing they show comes or goes at once, whichever half of it they're at
		for ( var i = 0; i < 120; i++ )
		{
			if ( !put && hands.Play.PutAway( over ) ) { put = true; hands.Play.Take( spec, Arms( spec, [.. Handgun.Select( x => Marked( "other_" + x.Name, x.Duration, (0.3f, CueFlags.Shown), (0.4f, CueFlags.Hidden) ) )] ), 3, 4 ); }
			hands.Play.Advance( 1 / 60f, new Order( false, false, false, false, false, false, null ), over );
			hands.Play.Collect( layers );
			var now = layers.GroupBy( x => x.Clip.Name ).ToDictionary( x => x.Key, x => x.Sum( y => y.Weight ) );
			foreach ( var name in now.Keys.Union( was.Keys ) )
				if ( now.Count > 0 && was.Count > 0 && MathF.Abs( now.GetValueOrDefault( name ) - was.GetValueOrDefault( name ) ) > 0.3f )
					throw new InvalidOperationException( $"{name} goes from {was.GetValueOrDefault( name ):0.00} to {now.GetValueOrDefault( name ):0.00} at once" );
			was = now;
		}
		Check.Equal( (true, true, Gunplay.Doing.Ready), (put, hands.Play.InHand, hands.Play.State) );
	}

	static RageClip Plain( string name, float seconds ) => MovementChecks.Clip( name, seconds, (TrackId.MoverPosition, 0, _ => [0, 0, 0]) );

	static void OneByOne()
	{
		var spec = new WeaponSpec( RageGame.Rdr1, "repeater_test01x", "test", "Test", WeaponKind.Rifle ) { Clip = 5, Most = 20, Interval = 0.5f, Group = "rfl", Quick = 1 };
		var arms = Arms( spec, [.. new[] { "mid_for_fir", "rld_pre", "rld_mid", "rld_pst", "hld_mid_fir" }.Select( x => Plain( $"gent_nor_rfl_stn_{x}", 0.4f ) )] );
		Check.True( arms.ByOne && arms.HipHold is not null );
		var hands = new Hands( spec, arms, 0, 20 ).For( 0.4f, aim: true ).For( 0.05f, aim: true, reload: true ).For( 0.95f, aim: true );
		// One round for each time round, and two are in by now
		Check.Equal( (Gunplay.Doing.Loading, true), (hands.Play.State, hands.Play.Loaded is 1 or 2) );
		var had = hands.Play.Loaded;
		hands.For( 1.2f, aim: true, fire: true );
		Check.Equal( (1, true), (hands.Count( Happens.Shot ), hands.Play.Loaded <= had) );
		var left = hands.Play.Loaded + hands.Play.Spare;
		Check.Equal( 19, left );
		// Left alone it's filled to the brim
		hands.For( 0.05f, aim: true, reload: true ).For( 5, aim: true );
		Check.Equal( (5, 14), (hands.Play.Loaded, hands.Play.Spare) );
		// One press without taking aim first is one shot, once it's up
		var before = hands.For( 2 ).Count( Happens.Shot );
		hands.For( 0.03f, fire: true ).For( 2 );
		Check.Equal( before + 1, hands.Count( Happens.Shot ) );
	}

	static void BlowsAndThrows()
	{
		var fists = new Hands( null, Arms( null, [Marked( "jab", 0.6f, (0.2f, CueFlags.Hit) ), Marked( "cross_r", 0.6f, (0.3f, CueFlags.Hit) )] ), 0, 0 );
		fists.For( 0.05f, fire: true ).For( 1 );
		Check.Equal( 1, fists.Count( Happens.Hit ) );
		fists.For( 0.05f, fire: true ).For( 1 );
		Check.Equal( (2, 0f), (fists.Count( Happens.Hit ), fists.Play.Up) );

		var spec = new WeaponSpec( RageGame.GtaIv, "w_grenade", "GRENADE", "Grenades", WeaponKind.Grenade ) { Clip = 1, Most = 25, Interval = 0.4f, Group = "grenade", Blast = 7 };
		var thrower = new Hands( spec, Arms( spec, [Marked( "aim_partial_trigger", 1, (0.2f, CueFlags.Aimed), (0.8f, CueFlags.LoopStart) ), Marked( "grenade_throw_overarm", 0.8f, (0.4f, CueFlags.Thrown) ), Marked( "unholster", 0.4f, (0.2f, CueFlags.Shown) )] ), 1, 2 );
		thrower.For( 0.6f ).For( 0.6f, aim: true ).For( 0.05f, aim: true, fire: true ).For( 0.5f, aim: true );
		Check.Equal( (1, false), (thrower.Count( Happens.Thrown ), thrower.Play.InHand) );
		// Another comes out of their pocket
		thrower.For( 2 );
		Check.Equal( (true, 1, 1), (thrower.Play.InHand, thrower.Play.Loaded, thrower.Play.Spare) );
	}

	static void Riding()
	{
		var spec = new WeaponSpec( RageGame.Rdr1, "revolver_test01x", "test", "Test", WeaponKind.Pistol ) { Clip = 6, Most = 60, Interval = 0.4f, Group = "ptl", Quick = 1 };
		var arms = Arms( spec, [.. new[] { "gent_nor_ptl_stn_mid_for_fir", "gent_hrs_ptl_stn_mid_for_fir", "gent_hrs_ptl_stn_mid_lft_fir", "gent_nor_ptl_stn_rld_mid", "gent_hrs_ptl_stn_lft_rld_mid" }.Select( x => Plain( x, 0.4f ) )] );
		var hands = new Hands( spec, arms, 6, 60 ).For( 0.8f, aim: true );
		Check.Equal( "gent_nor_ptl_stn_mid_for_fir", hands.Showing );
		Check.Equal( "gent_hrs_ptl_stn_mid_for_fir", hands.For( 0.8f, aim: true, side: 10 ).Showing );
		// They don't change over until they're well past it
		Check.Equal( "gent_hrs_ptl_stn_mid_for_fir", hands.For( 0.8f, aim: true, side: 55 ).Showing );
		Check.Equal( "gent_hrs_ptl_stn_mid_lft_fir", hands.For( 0.8f, aim: true, side: 90 ).Showing );
		Check.Equal( "gent_hrs_ptl_stn_mid_lft_fir", hands.For( 0.8f, aim: true, side: 55 ).Showing );
		// Straight behind them, either side will do
		Check.Equal( "gent_hrs_ptl_stn_mid_lft_fir", hands.For( 0.8f, aim: true, side: -178 ).Showing );
		// The game has nothing for the right with a pistol, as that's where the one for ahead reaches
		Check.Equal( "gent_hrs_ptl_stn_mid_for_fir", hands.For( 0.8f, aim: true, side: -90 ).Showing );
		hands.For( 0.3f, aim: true, side: 90 ).For( 0.05f, aim: true, fire: true, side: 90 ).For( 0.7f, aim: true, side: 90 ).For( 0.05f, aim: true, reload: true, side: 90 ).For( 0.2f, aim: true, side: 90 );
		Check.Equal( (Gunplay.Doing.Loading, "gent_hrs_ptl_stn_lft_rld_mid"), (hands.Play.State, hands.Showing) );
	}
}
