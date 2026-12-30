using RageMounts.Core;
using RageMounts.Core.Graphics;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Dead Eye, in either Red Dead: everything slows down, marks can be put on anybody, and then a shot goes to each of them. What it
/// costs, how slow things get, its sounds and its marks are all the game's own. It knows nothing of guns, which is up to
/// <see cref="RageArms"/>.
/// </summary>
internal sealed class DeadEye
{
	/// <summary>
	/// From the game's own settings for its player: how much of a hundred it takes each second and for each mark, how much
	/// comes back by itself and for a kill, what's needed to start, how slow everything gets, and how long one mark after
	/// another takes while sweeping over people.
	/// </summary>
	const float PerSecond = 0.05f, PerMark = 0.05f, Back = 0.0025f, ForKill = 0.05f, ForHead = 0.1f, Least = 0.05f;
	public const float Slowness = 0.1f;
	const float Between = 0.4f;

	/// <summary>What's heard as it starts and stops, for each mark, for each shot at one, and for their heart. The second game's list has the first three as what its own set for this calls them, and no heart.</summary>
	readonly record struct Noises( uint Start, uint Stop, uint Marked, uint Bang, uint Beat, (uint Name, float Loud)[] Hums );
	static readonly Noises First = new( RageHash.Of( "DEAD_EYE_START_MASTER" ), RageHash.Of( "DEAD_EYE_STOP_MASTER" ), RageHash.Of( "DEADEYE_TARGET_MASTER" ), RageHash.Of( "DEADEYE_GUN_SWEETNER_MASTER" ), RageHash.Of( "HUD_SPECIAL_DEADEYE_HEART_BEAT_MULTI_01" ),
		[(RageHash.Of( "STATIC_DEADEYE_DEADEYE_LOOP_LEFT" ), 0.5f), (RageHash.Of( "STATIC_DEADEYE_DEADEYE_NOISE_LOOP_01" ), 0.35f)]);
	static readonly Noises Second = new( 0xea724c37, 0x4dcda745, 0x0e4adc5e, 0x0c1c7fa4, 0, [] );
	readonly Noises noises;
	/// <summary>Seconds from one beat of their heart to the next.</summary>
	const float BeatEvery = 1.05f;

	/// <summary>A mark on somebody, which goes wherever that part of them does.</summary>
	internal sealed class Mark
	{
		public GameObject Who;
		SkinnedModelRenderer body;
		BoneCollection.Bone bone;
		Vector3 off;
		public int Look;
		public float Since;

		public Mark( GameObject who, Vector3 place, int look )
		{
			(Who, Look, Since) = (who, look, RealTime.Now);
			body = who.GetComponentInChildren<SkinnedModelRenderer>() ?? who.GetComponentInParent<SkinnedModelRenderer>();
			var least = 40f;
			if ( body.IsValid() && body.Model?.Bones is { } bones )
				foreach ( var each in bones.AllBones )
					if ( body.TryGetBoneTransform( each, out var at ) && at.Position.Distance( place ) is var away && away < least ) (bone, least) = (each, away);
			off = From.PointToLocal( place );
		}

		Transform From => bone is not null && body.IsValid() && body.TryGetBoneTransform( bone, out var at ) ? at.WithScale( 1 ) : Who.WorldTransform.WithScale( 1 );
		public Vector3 Place => From.PointToWorld( off );
	}

	/// <summary>Whether anybody has marked somebody yet, so they don't need telling how.</summary>
	internal static bool Known { get; private set; }

	readonly RageGameMount game;
	readonly List<Mark> marks = [];
	readonly List<SoundHandle> humming = [];
	Texture[] crosses = [];
	/// <summary>What to draw those with. Red Dead Redemption 2's are white with a black edge, and stay that way until they're on the screen.</summary>
	Color ink = Color.White;
	int made;
	float marked, beat, eased;

	/// <summary>How much of it is left, from 0 to 1.</summary>
	public float Left { get; private set; } = 1;
	public bool On { get; private set; }
	/// <summary>Whether they're firing at the marks, one after the other.</summary>
	public bool Firing { get; private set; }
	public IReadOnlyList<Mark> Marks => marks;
	/// <summary>The one they're firing at.</summary>
	public Mark Next => Firing && marks.Count > 0 ? marks[0] : null;
	public bool CanStart => !On && Left >= Least;

	public DeadEye( RageGameMount game )
	{
		this.game = game;
		noises = game.Game == RageGame.Rdr2 ? Second : First;
		if ( game.Game == RageGame.Rdr2 ) ink = new Color( 0.82f, 0.05f, 0.04f );
		if ( game.Game is RageGame.Rdr1 or RageGame.Rdr2 ) _ = Learn();
	}

	/// <summary>Gets its sounds and marks from the game, on other threads.</summary>
	async Task Learn()
	{
		var pictures = await GameTask.RunInThreadAsync( () => game.ReadMarks().Select( x => new PreparedTexture( Second == noises ? x : Reddened( x ) ) ).ToArray() );
		if ( !game.IsMounted ) return;
		crosses = [.. pictures.Select( game.Upload ).Where( x => x is not null )];
		var all = new[] { noises.Start, noises.Stop, noises.Marked, noises.Bang, noises.Beat }.Where( x => x != 0 ).ToArray();
		await game.Sounds.Fetch( all );
		if ( noises.Hums.Length > 0 ) await game.Sounds.FetchLoops( noises.Hums.Select( x => x.Name ), hidden: true );
		game.SayOnce( $"Dead Eye has {crosses.Length} marks and {all.Count( game.Sounds.Has )} of {all.Length} sounds" );
	}

	/// <summary>The game keeps its marks in white, and has them red on the screen.</summary>
	internal static RageTexture Reddened( RageTexture white )
	{
		var data = white.Format == RageTextureFormat.Bgra8 ? white.Pixels.ToArray() : TextureMask.Unpack( white.Format, white.Width, white.Height, white.Pixels );
		for ( var i = 0; i + 3 < white.Width * white.Height * 4; i += 4 )
		{
			var light = Math.Max( data[i], Math.Max( data[i + 1], data[i + 2] ) );
			(data[i], data[i + 1], data[i + 2]) = ((byte)(light * 0.05f), (byte)(light * 0.07f), (byte)(light * 0.8f));
		}
		return new RageTexture { Name = white.Name + "_red", Width = white.Width, Height = white.Height, Mips = 1, Format = RageTextureFormat.Bgra8, Data = data };
	}

	public void Begin()
	{
		if ( !CanStart ) return;
		(On, Firing, beat, marked, downed) = (true, false, 0.4f, 0, 0);
		marks.Clear();
		Hear( noises.Start );
		foreach ( var (name, loud) in noises.Hums )
		{
			if ( game.Sounds.Loop( name ) is not { } round || Sound.PlayFile( round.File ) is not { } handle || !handle.IsValid() ) continue;
			Inside( handle );
			(handle.Volume, handle.Pitch) = (round.Loud * loud, round.Fast);
			humming.Add( handle );
		}
	}

	/// <summary>Everything goes on as usual again. Whatever is still marked isn't any more.</summary>
	public void End( bool quietly = false )
	{
		if ( !On ) return;
		(On, Firing) = (false, false);
		marks.Clear();
		foreach ( var hum in humming ) if ( hum.IsValid() ) hum.Stop( 0.3f );
		humming.Clear();
		if ( quietly ) return;
		Hear( noises.Stop );
		LeadVoice.Current?.Refocused( downed );
	}
	/// <summary>How many died in it.</summary>
	int downed;

	/// <summary>Has them fire at everything that's marked. False if nothing is.</summary>
	public bool Fire()
	{
		if ( !On || marks.Count == 0 ) return false;
		return Firing = true;
	}

	/// <summary>Puts a mark on somebody.</summary>
	/// <param name="most">How many there can be, which is how many rounds are in their gun.</param>
	/// <param name="sweeping">Whether the key is only held down, which marks everybody once and not the same one over and over.</param>
	public bool Put( GameObject who, Vector3 place, int most, bool sweeping )
	{
		if ( !On || Firing || marks.Count >= most || Left < PerMark ) return false;
		if ( RealTime.Now - marked < (sweeping ? Between : 0.09f) ) return false;
		if ( sweeping && marks.Any( x => x.Who == who ) ) return false;
		(marked, Known) = (RealTime.Now, true);
		Left = Math.Max( 0, Left - PerMark );
		marks.Add( new Mark( who, place, made++ ) );
		Hear( noises.Marked );
		return true;
	}

	/// <summary>A shot went to the one that was next.</summary>
	public void Done()
	{
		if ( marks.Count > 0 ) marks.RemoveAt( 0 );
		Hear( noises.Bang );
	}

	/// <summary>Somebody died of their shots, which gives some of it back.</summary>
	public void Killed( bool head )
	{
		Left = Math.Min( 1, Left + ForKill + (head ? ForHead : 0) );
		if ( On ) downed++;
	}

	/// <param name="delta">Seconds as they really go by.</param>
	public void Advance( float delta )
	{
		marks.RemoveAll( x => !x.Who.IsValid() );
		Left = Math.Clamp( Left + delta * (On ? Firing ? 0 : -PerSecond : Back), 0, 1 );
		eased = Math.Clamp( eased + delta * (On ? 5 : -4), 0, 1 );
		WorldAir.Eye = eased * eased * (3 - 2 * eased);
		if ( !On || (beat -= delta) > 0 ) return;
		beat = BeatEvery;
		Hear( noises.Beat, 1.2f );
	}

	/// <summary>Takes back what it does to the picture and the sound, for when nobody is playing any more.</summary>
	public void Remove()
	{
		End( quietly: true );
		WorldAir.Eye = 0;
	}

	void Hear( uint name, float volume = 1 )
	{
		if ( name != 0 && game.Sounds.Play( name, 0, volume ) is { } handle ) Inside( handle );
	}

	/// <summary>It's in their head, and not somewhere around them.</summary>
	internal static void Inside( SoundHandle handle )
	{
		handle.ListenLocal = true;
		handle.Position = Vector3.Forward * 10;
		handle.SpacialBlend = 0;
		handle.DistanceAttenuation = handle.OcclusionEnabled = handle.ReverbEnabled = false;
	}

	/// <summary>The marks, wherever those who have them are on the screen.</summary>
	public void Draw( Painter painter, CameraComponent camera, float scale )
	{
		foreach ( var mark in marks )
		{
			var at = camera.PointToScreenPixels( mark.Place, out var behind );
			if ( behind ) continue;
			// Each lands on them, rather than being there
			var landed = Math.Clamp( (RealTime.Now - mark.Since) / 0.14f, 0, 1 );
			var size = (noises == Second ? 33 : 46) * scale * (1.9f - 0.9f * landed);
			if ( crosses.Length > 0 ) { painter.Texture( crosses[mark.Look % crosses.Length], new Rect( at.x - size / 2, at.y - size / 2, size, size ), ink ); continue; }
			var arm = size * 0.3f;
			var red = new Color( 0.8f, 0.07f, 0.05f );
			foreach ( var way in new[] { new Vector2( 1, 1 ), new Vector2( 1, -1 ) } )
			{
				painter.Stroke = new Stroke( red, 5 * scale );
				painter.Line( at - way * arm, at + way * arm );
				painter.Stroke = Stroke.None;
			}
		}
	}
}
