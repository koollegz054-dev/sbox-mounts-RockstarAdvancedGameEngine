namespace RageMounts.Gameplay;

/// <summary>
/// Keeps whoever doesn't belong in a cutscene out of it while it plays on the map: the players, and anyone and anything loose
/// that's on the spot or between the camera and the actors. GTA IV does the same: its scenes list boxes that nobody else can be
/// in, and its missions clear the area before they start one. Everything carries on where it is and only isn't drawn, so once
/// the scene is over it's all back at once. The rest of the street is left alone.
/// </summary>
internal sealed class Clearing( Scene scene )
{
	/// <summary>What they're marked with. The camera leaves out whatever has it, but only during the scene.</summary>
	public const string Offstage = "rage_offstage";
	/// <summary>Inches past the edge of the spot that people and things are still in the way, and vehicles, which are bigger.</summary>
	const float Margin = 40, WideMargin = 160;
	/// <summary>The same before the scene starts, so that whoever is about to walk into it doesn't vanish in front of the camera.</summary>
	const float EarlyMargin = 200, EarlyWideMargin = 900;
	/// <summary>Inches to either side of the line from the camera to an actor.</summary>
	const float InTheWay = 45;
	const float Every = 0.15f;

	static readonly string[] Unseen = [Offstage, "viewmodel"];

	readonly HashSet<GameObject> hidden = [];
	readonly List<string> added = [];
	CameraComponent camera;
	float next;

	/// <summary>How many there are.</summary>
	public int Count => hidden.Count;

	/// <summary>Hides whoever turned up since the last time.</summary>
	/// <param name="own">What the cutscene itself is made of.</param>
	/// <param name="spot">Where it takes place.</param>
	/// <param name="eye">Where it's seen from.</param>
	/// <param name="actors">Where everyone in it is.</param>
	/// <param name="early">Whether it hasn't started yet.</param>
	public void Update( GameObject own, IReadOnlyList<BBox> spot, Vector3 eye, IReadOnlyList<Vector3> actors, bool early = false )
	{
		Watch();
		if ( RealTime.Now < next && !early ) return;
		next = RealTime.Now + Every;
		foreach ( var player in scene.GetAllComponents<PlayerController>() ) Hide( player.GameObject );
		foreach ( var pawn in scene.GetAllComponents<RagePawn>() ) Hide( pawn.GameObject );

		bool IsIn( Vector3 place, float size, bool wide )
		{
			var margin = size + (early ? wide ? EarlyWideMargin : EarlyMargin : wide ? WideMargin : Margin);
			foreach ( var box in spot ) if ( box.Grow( margin ).Contains( place ) ) return true;
			foreach ( var actor in actors ) if ( place.Distance( actor ) < margin || Aside( eye, actor, place ) < size + InTheWay ) return true;
			return false;
		}
		foreach ( var body in scene.GetAllComponents<RageBody>().ToArray() )
		{
			if ( hidden.Contains( body.GameObject ) || !body.Ready ) continue;
			var size = body is RageVehicle car ? car.Width * 0.5f : 12;
			if ( IsIn( body.WorldPosition, size, body is not RagePerson ) ) Hide( body );
		}
		// Whatever else can be moved, such as what somebody spawned
		foreach ( var loose in scene.GetAllComponents<Rigidbody>().ToArray() )
			if ( !hidden.Contains( loose.GameObject ) && !loose.GameObject.Tags.Has( Offstage ) && !own.IsDescendant( loose.GameObject ) && IsIn( loose.WorldPosition, 10, false ) ) Hide( loose.GameObject );
	}

	void Hide( RageBody body )
	{
		Hide( body.GameObject );
		// What's drawn isn't always part of it, and nobody stays sitting in the air
		if ( body.Renderer.IsValid() ) Hide( body.Renderer.GameObject );
		if ( body is RageVehicle car ) foreach ( var seat in car.Seats ) if ( seat.Rider.IsValid() ) Hide( seat.Rider );
		if ( body is RageAnimal { Rider: { } rider } && rider.IsValid() ) Hide( rider );
	}

	void Hide( GameObject one )
	{
		if ( one.IsValid() && hidden.Add( one ) ) one.Tags.Add( Offstage );
	}

	/// <summary>Has the camera leave them out, also if there's suddenly another one.</summary>
	void Watch()
	{
		if ( camera == scene.Camera ) return;
		Unwatch();
		camera = scene.Camera;
		if ( !camera.IsValid() ) return;
		foreach ( var tag in Unseen )
		{
			if ( camera.RenderExcludeTags.Has( tag ) ) continue;
			camera.RenderExcludeTags.Add( tag );
			added.Add( tag );
		}
	}

	void Unwatch()
	{
		if ( camera.IsValid() ) foreach ( var tag in added ) camera.RenderExcludeTags.Remove( tag );
		added.Clear();
		camera = null;
	}

	/// <summary>Everyone's back.</summary>
	public void Restore()
	{
		Unwatch();
		foreach ( var one in hidden ) if ( one.IsValid() ) one.Tags.Remove( Offstage );
		hidden.Clear();
	}

	/// <summary>How far something is from the line between two others.</summary>
	static float Aside( Vector3 from, Vector3 to, Vector3 place )
	{
		var way = to - from;
		var along = way.LengthSquared < 1 ? 0 : Math.Clamp( Vector3.Dot( place - from, way ) / way.LengthSquared, 0, 1 );
		return place.Distance( from + way * along );
	}
}
