using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// The round map in the corner while playing as somebody from one of the games on its own map: the game's own drawing of it,
/// turned the way the camera looks, with them in the middle.
/// </summary>
internal sealed class RageMinimap
{
	/// <summary>On a screen that's 1080 high: how far its middle is from the left and the bottom, and its radius.</summary>
	internal const float Left = 178, Bottom = 180, Radius = 122;
	/// <summary>How far its left side and its top are from the same, with what the games draw around it.</summary>
	internal const float Side = Left - Radius - 14, Top = Bottom + Radius + 22;
	const int Sides = 1;

	/// <summary>Something to find on it, in metres to the east and north.</summary>
	internal readonly record struct Blip( float East, float North, Color Colour );
	/// <summary>What's marked on it. One that's further away than it shows is at its edge.</summary>
	internal static readonly List<Blip> Blips = [];
	/// <summary>The same for whoever is after them, and the part of the map that's being searched, if one is.</summary>
	internal static readonly List<Blip> Others = [];
	internal static (float East, float North, float Metres, Color Colour)? Zone { get; set; }
	/// <summary>The way along the streets to somewhere, or null.</summary>
	internal static (List<(float East, float North)> Points, Color Colour)? Way { get; set; }
	Vector2[] line = [];

	sealed class Piece
	{
		public Texture Texture;
		public bool Reading;
		public float LastSeen;
	}

	RageGameMount game;
	MapSheet sheet;
	bool looked;
	readonly Dictionary<(int, int), Piece> pieces = [];
	Texture back, front, arrow, compass;
	float reach = 100, pace;
	(float East, float North) last;

	/// <param name="heading">Which way they look, as a yaw.</param>
	/// <param name="around">Draws what goes around it, under the lines of its frame.</param>
	/// <returns>Whether it's there.</returns>
	public bool Draw( Scene scene, Vector3 position, float heading, Action<Painter, Vector2, float> around )
	{
		if ( !RageSystem.Minimap || RageWorld.Current is not { Ready: true } world || !world.IsValid() || scene.Camera is not { } camera || !camera.IsValid() ) return false;
		if ( game != world.Host ) { Close(); game = world.Host; }
		if ( !looked ) { looked = true; _ = Open(); }
		if ( sheet is null ) return false;

		var (east, north) = MapSheet.Flat( position );
		var step = MathF.Sqrt( (east - last.East) * (east - last.East) + (north - last.North) * (north - last.North) );
		last = (east, north);
		// The faster they go, the more of it there is to see
		if ( step < 20 ) pace = pace.LerpTo( step / Math.Max( 0.002f, Time.Delta ), Math.Min( 1, Time.Delta * 2 ) );
		reach = reach.LerpTo( MathX.Lerp( sheet.Near, sheet.Far, Math.Clamp( (pace - 4) / 18, 0, 1 ) ), Math.Min( 1, Time.Delta * 1.2f ) );
		var yaw = camera.WorldRotation.Yaw();

		using var painter = camera.BeginHud();
		var scale = Screen.Size.y / 1080;
		var middle = new Vector2( Left * scale, Screen.Size.y - Bottom * scale );
		var (radius, whole) = (Radius * scale, Radius * scale / sheet.Inner);
		var frame = new Rect( middle.x - whole / 2, middle.y - whole / 2, whole, whole );
		if ( back is not null ) painter.Texture( back, frame );

		using ( painter.Scope() )
		{
			var round = new Rect( middle.x - radius, middle.y - radius, radius * 2, radius * 2 );
			painter.Clip( round, radius );
			painter.Opacity = 0.92f;
			painter.Fill = sheet.Empty;
			painter.Circle( middle, radius );
			painter.Translate( middle );
			painter.Rotate( yaw );
			painter.Scale( radius / reach );
			var (column, row) = sheet.PieceAt( east, north );
			for ( var y = row - Sides; y <= row + Sides; y++ )
				for ( var x = column - Sides; x <= column + Sides; x++ )
				{
					if ( !sheet.Has( x, y ) ) continue;
					// How far it is from here, with south down as on the screen
					var (at, down) = (sheet.West + x * sheet.Size - east, north - (sheet.North - y * sheet.Size));
					var (nearX, nearY) = (Math.Clamp( 0, at, at + sheet.Size ), Math.Clamp( 0, down, down + sheet.Size ));
					var away = MathF.Sqrt( nearX * nearX + nearY * nearY );
					// A bit before it can be seen, so it's there in time
					if ( away > reach + 60 ) continue;
					var piece = Find( x, y );
					// They overlap by a hair, or there'd be a line between them whenever they're turned
					if ( piece.Texture is not null && away < reach ) painter.Texture( piece.Texture, new Rect( at - 0.4f, down - 0.4f, sheet.Size + 0.8f, sheet.Size + 0.8f ) );
				}
			if ( Zone is { } zone )
			{
				painter.Stroke = Stroke.None;
				painter.Fill = zone.Colour;
				painter.Circle( new Vector2( zone.East - east, north - zone.North ), zone.Metres );
			}
			if ( Way is { Points.Count: > 1 } way )
			{
				if ( line.Length < way.Points.Count ) line = new Vector2[way.Points.Count + 32];
				for ( var i = 0; i < way.Points.Count; i++ ) line[i] = new Vector2( way.Points[i].East - east, north - way.Points[i].North );
				painter.Stroke = new Stroke( way.Colour, 7 * scale * reach / radius );
				painter.Line( line.AsSpan( 0, way.Points.Count ) );
				painter.Stroke = Stroke.None;
			}
		}
		around( painter, middle, whole );
		if ( front is not null ) painter.Texture( front, frame );
		var up = MathF.PI / 180 * yaw;
		Turned( painter, compass, middle + new Vector2( MathF.Sin( up ), -MathF.Cos( up ) ) * whole * sheet.Ring, sheet.CompassSize * radius, 0 );
		Turned( painter, arrow, middle, sheet.ArrowSize * radius, yaw - heading );
		foreach ( var blip in Others.Concat( Blips ) )
		{
			var (x, y) = ((blip.East - east) * radius / reach, (north - blip.North) * radius / reach);
			var at = new Vector2( x * MathF.Cos( up ) - y * MathF.Sin( up ), x * MathF.Sin( up ) + y * MathF.Cos( up ) );
			if ( at.Length > radius - 5 * scale ) at = at.Normal * (radius - 5 * scale);
			painter.Stroke = Stroke.None;
			painter.Fill = Color.Black.WithAlpha( 0.85f );
			painter.Circle( middle + at, 8.5f * scale );
			painter.Fill = blip.Colour;
			painter.Circle( middle + at, 6.5f * scale );
		}
		Forget();
		return true;
	}

	static void Turned( Painter painter, Texture picture, Vector2 at, float size, float degrees )
	{
		if ( picture is null ) return;
		using var _ = painter.Scope();
		painter.Translate( at );
		painter.Rotate( degrees );
		painter.Texture( picture, new Rect( -size / 2, -size / 2, size, size ) );
	}

	async Task Open()
	{
		var (host, found) = (game, game.MapSheet);
		if ( found is null ) return;
		try
		{
			var read = await GameTask.RunInThreadAsync( () => new[] { found.Back, found.Front, found.Arrow, found.Compass }.Select( x => host.Try( x, () => found.Picture( x ) ) ).ToArray() );
			if ( game != host ) return;
			var made = read.Select( x => x is null ? null : host.Upload( new PreparedTexture( x ) ) ).ToArray();
			(back, front, arrow, compass, sheet, reach) = (made[0], made[1], made[2], made[3], found, found.Near);
		}
		catch ( Exception e ) when ( e is not TaskCanceledException ) { host.Warn( $"its small map couldn't be opened: {e.Message}" ); }
	}

	Piece Find( int column, int row )
	{
		if ( !pieces.TryGetValue( (column, row), out var piece ) ) { pieces[(column, row)] = piece = new Piece(); _ = Read( piece, column, row ); }
		piece.LastSeen = RealTime.Now;
		return piece;
	}

	async Task Read( Piece piece, int column, int row )
	{
		var (host, from) = (game, sheet);
		piece.Reading = true;
		try
		{
			var read = await GameTask.RunInThreadAsync( () => host.Try( "a piece of its small map", () => from.Read( column, row ) ) );
			if ( game == host && read is not null ) piece.Texture = host.Upload( new PreparedTexture( read ) );
		}
		catch ( Exception e ) when ( e is not TaskCanceledException ) { host.Warn( $"a piece of its small map couldn't be read: {e.Message}" ); }
		piece.Reading = false;
	}

	/// <summary>Lets go of the pieces that haven't been near for a while.</summary>
	void Forget()
	{
		if ( pieces.Count < 9 ) return;
		foreach ( var (at, piece) in pieces.Where( x => !x.Value.Reading && RealTime.Now - x.Value.LastSeen > 20 ).ToList() ) { piece.Texture?.Dispose(); pieces.Remove( at ); }
	}

	public void Close()
	{
		foreach ( var piece in pieces.Values ) piece.Texture?.Dispose();
		pieces.Clear();
		foreach ( var picture in new[] { back, front, arrow, compass } ) picture?.Dispose();
		(back, front, arrow, compass, sheet, game, looked) = (null, null, null, null, null, null, false);
	}
}
