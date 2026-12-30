using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RageMounts.Core.World;

/// <summary>A model placed in the world, in the game's own axes.</summary>
/// <param name="StandIn">Which placement of its map file takes over from far away, or -1.</param>
/// <param name="Reach">Metres it can be seen from if that isn't what's usual for the model, or negative.</param>
internal readonly record struct Placement( uint Model, RVec3 Position, RQuat Rotation, int StandIn = -1, float Reach = -1 );

/// <summary>What an archetype needs loading: its texture dictionary, and the drawable dictionary it lives in, if any.</summary>
/// <param name="Center">The middle of a ball that contains all of it, from its own origin.</param>
/// <param name="NightOnly">Lit windows and the like, swapped in after dark.</param>
internal sealed record Archetype( string Name, string Textures, string Dictionary, float DrawDistance, RVec3 Center, float Radius, bool NightOnly )
{
	/// <summary>A box that contains all of it, from its own origin.</summary>
	public RVec3 Min { get; init; }
	public RVec3 Max { get; init; }
	/// <summary>A bit for each hour of the day it's there, or zero if it always is.</summary>
	public uint Hours { get; init; }
	/// <summary>What the game says about it, a bit for each thing.</summary>
	public uint Flags { get; init; }
	/// <summary>It moves like a door.</summary>
	public const uint Swings = 1 << 26;
}

/// <summary>An interior: models placed relative to one world position.</summary>
internal sealed record Interior( string Name, List<Placement> Contents );

/// <summary>
/// GTA IV map definitions and placements. What surrounds a cutscene is found with <see cref="PlacementIndex"/>, and
/// <see cref="CityMap"/> makes the whole city out of them.
/// </summary>
/// <param name="below">What these add to. An episode's map changes the base game's.</param>
internal sealed class MapDefinitions( MapDefinitions below = null )
{
	public Dictionary<uint, Archetype> Archetypes { get; } = [];
	public Dictionary<uint, Interior> Interiors { get; } = [];
	/// <summary>Texture dictionaries that carry on in another one when something isn't in them.</summary>
	public Dictionary<string, string> TextureParents { get; } = new( StringComparer.OrdinalIgnoreCase );

	public Archetype FindArchetype( uint name ) => Archetypes.GetValueOrDefault( name ) ?? below?.FindArchetype( name );
	public Interior FindInterior( uint name ) => Interiors.GetValueOrDefault( name ) ?? below?.FindInterior( name );
	string ParentOf( string textures ) => TextureParents.GetValueOrDefault( textures ) ?? below?.ParentOf( textures );

	/// <summary>A texture dictionary and everything it falls back to, in order.</summary>
	public IEnumerable<string> TextureChain( string name )
	{
		// A few point back at themselves
		for ( var steps = 0; !string.IsNullOrEmpty( name ) && steps < 8; steps++, name = ParentOf( name ) ) yield return name;
	}

	public void AddIde( byte[] file )
	{
		string section = null;
		Interior interior = null;
		var expectHeader = false;
		var inContents = false;
		foreach ( var raw in Encoding.Latin1.GetString( file ).Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( line.Length == 0 || line[0] == '#' ) continue;
			var lower = line.ToLowerInvariant();
			if ( section is null ) { section = lower; expectHeader = lower == "mlo"; continue; }
			if ( lower == "end" ) { section = null; interior = null; continue; }

			var v = line.Split( ',', StringSplitOptions.TrimEntries );
			if ( section is "objs" or "tobj" or "anim" or "tanm" )
			{
				var at = section is "anim" or "tanm" ? 1 : 0;
				if ( v.Length < 5 + at ) continue;
				var dictionary = 15 + at < v.Length && v[15 + at].Length > 0 && !IsNumber( v[15 + at] ) && !v[15 + at].Equals( "null", StringComparison.OrdinalIgnoreCase ) ? v[15 + at].ToLowerInvariant() : null;
				// Timed ones end with a bit for each hour they're out
				var hours = (section is "tobj" or "tanm" && uint.TryParse( v[^1], out var bits ) ? bits : uint.MaxValue) & AllDay;
				Archetypes[RageHash.Of( v[0] )] = new Archetype( v[0].ToLowerInvariant(), v[1].ToLowerInvariant(), dictionary, F( v, 2 + at ), new( F( v, 11 + at ), F( v, 12 + at ), F( v, 13 + at ) ), F( v, 14 + at ), (hours & 1 << 12) == 0 )
					{ Min = new( F( v, 5 + at ), F( v, 6 + at ), F( v, 7 + at ) ), Max = new( F( v, 8 + at ), F( v, 9 + at ), F( v, 10 + at ) ), Hours = hours == AllDay ? 0 : hours, Flags = uint.TryParse( v[3 + at], out var flags ) ? flags : 0 };
			}
			else if ( section == "txdp" )
			{
				if ( v.Length >= 2 && v[0].Length > 0 && v[1].Length > 0 ) TextureParents[v[0]] = v[1].ToLowerInvariant();
			}
			else if ( section == "mlo" )
			{
				if ( lower is "mloroomstart" or "mloportalstart" ) { inContents = false; continue; }
				if ( lower == "mloportalend" ) { expectHeader = true; continue; }
				if ( lower is "mloroomend" or "roomend" or "mloend" ) { if ( lower == "mloend" ) expectHeader = true; continue; }
				if ( expectHeader )
				{
					Interiors[RageHash.Of( v[0] )] = interior = new Interior( v[0].ToLowerInvariant(), [] );
					expectHeader = false;
					inContents = true;
				}
				// The ninth number is only set on the interior's own blurry stand-ins, for when it's seen from far away
				else if ( inContents && interior is not null && v.Length >= 8 && F( v, 8 ) == 0 )
					interior.Contents.Add( new Placement( RageHash.Of( v[0] ), new( F( v, 1 ), F( v, 2 ), F( v, 3 ) ), Stored( F( v, 4 ), F( v, 5 ), F( v, 6 ), F( v, 7 ) ) ) );
			}
		}
	}

	static bool IsNumber( string s ) => float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out _ );
	static float F( string[] v, int i ) => i < v.Length && float.TryParse( v[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : 0;

	/// <summary>Placements store the inverse of the rotation to apply, as every GTA of this era does.</summary>
	static RQuat Stored( float x, float y, float z, float w ) => new RQuat( -x, -y, -z, w ).Normalized();

	const int WplHeader = 68, WplItem = 48;
	const uint AllDay = 0xFFFFFF;

	/// <summary>Throws if this isn't a whole binary placement file. Gives how many placements it has.</summary>
	public static int CheckWpl( byte[] file )
	{
		if ( file.Length < WplHeader || BinaryPrimitives.ReadUInt32LittleEndian( file ) != 3 ) throw new RageFormatException( "not a binary placement file" );
		var count = BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( 4 ) );
		return WplHeader + (long)count * WplItem <= file.Length ? (int)count : throw new RageFormatException( "placement file is truncated" );
	}

	/// <summary>Reads the instances of a binary placement file (.wpl) that fall inside a sphere.</summary>
	public static List<Placement> ReadWpl( byte[] file, RVec3 center, float radius )
	{
		var count = CheckWpl( file );
		var result = new List<Placement>();
		for ( var i = 0; i < count; i++ )
		{
			var s = file.AsSpan( WplHeader + i * WplItem, WplItem );
			float At( ReadOnlySpan<byte> d, int n ) => BinaryPrimitives.ReadSingleLittleEndian( d[(n * 4)..] );
			var position = new RVec3( At( s, 0 ), At( s, 1 ), At( s, 2 ) );
			if ( !((position - center).LengthSquared <= radius * radius) ) continue;
			result.Add( new Placement( BinaryPrimitives.ReadUInt32LittleEndian( s[28..] ), position, Stored( At( s, 3 ), At( s, 4 ), At( s, 5 ), At( s, 6 ) ), BinaryPrimitives.ReadInt32LittleEndian( s[36..] ), At( s, 11 ) ) );
		}
		return result;
	}

	/// <summary>
	/// Replaces interiors with their contents and keeps what's in reach, nearest first, up to a budget. This is the whole
	/// set a cutscene loads. Distances are to the edge of each model, since a building's own position can be far from its walls.
	/// </summary>
	public List<Placement> Expand( IEnumerable<Placement> placements, RVec3 center, float radius, int budget )
	{
		var result = new List<(Placement Piece, float Distance)>();
		void Add( Placement p )
		{
			if ( FindArchetype( p.Model ) is not { NightOnly: false } type || type.Name.StartsWith( "lod" ) ) return;
			var distance = MathF.Sqrt( (p.Position + p.Rotation.Rotate( type.Center ) - center).LengthSquared ) - type.Radius;
			if ( distance <= radius ) result.Add( (p, Math.Max( 0, distance )) );
		}
		foreach ( var p in placements )
		{
			if ( FindInterior( p.Model ) is not { } interior ) { Add( p ); continue; }
			// Interiors are the exception, theirs is stored the right way round. Checked against the furniture positions
			// cutscene scripts give, which land within centimetres this way and metres off the other.
			var turn = p.Rotation.Inverse();
			foreach ( var c in interior.Contents )
				Add( new Placement( c.Model, p.Position + turn.Rotate( c.Position ), (turn * c.Rotation).Normalized() ) );
		}
		return [.. result.OrderBy( x => x.Distance ).Take( budget ).Select( x => x.Piece )];
	}
}

/// <summary>
/// Every placement in the game, sorted into squares of map. Reading all the placement files once and keeping this is
/// far cheaper than searching them again for each part of each cutscene.
/// </summary>
internal sealed class PlacementIndex
{
	const float CellSize = 128;

	readonly Dictionary<(int X, int Y), List<(Placement Placed, string Area)>> cells = [];

	public int Count { get; private set; }
	/// <summary>The parts of the city there's anything for, as "bronx_e".</summary>
	public HashSet<string> Areas { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Adds every placement file. Each area has a main one, and some that stream in with names like "bronx_e_stream3".
	/// Their placements point to the stand-ins for when they're far away, which are all in the main file. Those are left
	/// out, or they'd poke through the real thing.
	/// </summary>
	/// <param name="files">Name without extension, and contents.</param>
	public void Add( IEnumerable<(string Name, byte[] Data)> files )
	{
		var areas = new Dictionary<string, (List<Placement> Main, List<Placement> Streamed)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, data) in files )
		{
			var area = AreaOf( name );
			if ( !areas.TryGetValue( area, out var known ) ) areas[area] = known = ([], []);
			(area.Length < name.Length ? known.Streamed : known.Main).AddRange( MapDefinitions.ReadWpl( data, RVec3.Zero, float.MaxValue ) );
		}
		foreach ( var (area, (main, streamed)) in areas )
		{
			Areas.Add( area );
			var standIns = main.Concat( streamed ).Select( x => x.StandIn ).Where( x => x >= 0 ).ToHashSet();
			for ( var i = 0; i < main.Count; i++ ) if ( !standIns.Contains( i ) ) Add( main[i], area );
			foreach ( var p in streamed ) Add( p, area );
		}
	}

	/// <summary>The part of the city a placement file is for.</summary>
	/// <param name="name">Without extension, as "bronx_e_stream3".</param>
	public static string AreaOf( string name ) => name.IndexOf( "_str", StringComparison.OrdinalIgnoreCase ) is var split and > 0 ? name[..split] : name;

	void Add( Placement p, string area )
	{
		if ( !p.Position.IsFinite ) return;
		var cell = (Cell( p.Position.X ), Cell( p.Position.Y ));
		if ( !cells.TryGetValue( cell, out var list ) ) cells[cell] = list = [];
		list.Add( (p, area) );
		Count++;
	}

	/// <param name="except">Areas to leave out, as something else has its own version of them.</param>
	public List<Placement> Near( RVec3 center, float radius, IReadOnlySet<string> except = null )
	{
		var result = new List<Placement>();
		if ( !center.IsFinite || !(radius > 0) ) return result;
		for ( var x = Cell( center.X - radius ); x <= Cell( center.X + radius ); x++ )
			for ( var y = Cell( center.Y - radius ); y <= Cell( center.Y + radius ); y++ )
			{
				if ( !cells.TryGetValue( (x, y), out var list ) ) continue;
				foreach ( var (p, area) in list ) if ( (p.Position - center).LengthSquared <= radius * radius && except?.Contains( area ) != true ) result.Add( p );
			}
		return result;
	}

	/// <summary>Clamped, so a nonsense position lands in an edge square instead of overflowing.</summary>
	static int Cell( float v ) => (int)MathF.Floor( Math.Clamp( v, -100000f, 100000f ) / CellSize );
}
