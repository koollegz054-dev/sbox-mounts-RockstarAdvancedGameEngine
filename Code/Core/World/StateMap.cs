using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RageMounts.Core.World;

/// <summary>
/// Makes one map of San Andreas out of its four thousand pieces. Everything in it that's large has up to four simpler versions
/// for further away, each of which stands in for more of what's there than the last, and the pieces say which belongs to which.
/// </summary>
internal static class StateMap
{
	/// <summary>Metres across a room anything in it needs to be seen at most.</summary>
	const float RoomSight = 60;
	/// <summary>How big something has to be for how big what stands in for it is, and in metres, for that to wait until it's there.</summary>
	const float MinorShare = 0.06f, MinorMetres = 0.8f;
	/// <summary>Changes with what's saved.</summary>
	const int Format = 3;

	/// <param name="types">What every model is, by the hash of its name.</param>
	/// <param name="pieces">What's always there.</param>
	/// <param name="hasSet">Whether something that comes and goes is in a building, by the hash of its name.</param>
	/// <param name="called">What a model is called, from the hash of that.</param>
	public static WorldMap Build( IReadOnlyDictionary<uint, Type7> types, List<Piece7> pieces, Func<uint, bool> hasSet, Func<uint, string> called, bool frontier = false )
	{
		// Each gets a number: where its piece starts, and where it is in that
		var start = new int[pieces.Count + 1];
		var byName = new Dictionary<uint, int>();
		for ( var i = 0; i < pieces.Count; i++ ) { start[i + 1] = start[i] + pieces[i].Things.Length; byName[pieces[i].Name] = i; }
		var total = start[^1];
		var parent = new int[total];
		var children = new int[total];
		var kinds = new List<WorldKind>();
		var kindOf = new Dictionary<(uint, byte), int>();
		var stands = new HashSet<int>();

		int KindOf( uint model, byte tint )
		{
			if ( kindOf.TryGetValue( (model, tint), out var known ) ) return known;
			if ( !types.TryGetValue( model, out var type ) || type.IsInterior ) return kindOf[(model, tint)] = -1;
			kinds.Add( new WorldKind { Hash = model, Called = called, Middle = type.Center, Radius = type.Radius, Hours = type.Hours, Textures = type.Textures, Dictionary = type.Dictionary, Form = (byte)type.Kind, Tint = tint, Solid = type.Solid, Door = (type.Flags & Swings) != 0 && type.Radius < 4 } );
			return kindOf[(model, tint)] = kinds.Count - 1;
		}

		for ( var i = 0; i < pieces.Count; i++ )
			for ( var n = 0; n < pieces[i].Things.Length; n++ )
			{
				ref readonly var thing = ref pieces[i].Things[n];
				var home = thing.ParentElsewhere ? byName.GetValueOrDefault( pieces[i].Parent, -1 ) : i;
				var number = home >= 0 && thing.Parent >= 0 && thing.Parent < pieces[home].Things.Length ? start[home] + thing.Parent : -1;
				if ( (parent[start[i] + n] = number) >= 0 ) children[number]++;
			}

		// From the crudest down, with everything that has the same stand-in next to each other
		var from = new int[total];
		var next = new int[total];
		// Where the ones of each begin among all that have one
		var first = new int[total];
		var sum = 0;
		for ( var i = 0; i < total; i++ ) { first[i] = sum; sum += children[i]; }
		var sorted = new int[sum];
		var used = new int[total];
		for ( var i = 0; i < total; i++ ) if ( parent[i] is >= 0 and var p ) sorted[first[p] + used[p]++] = i;

		(int Piece, int Thing) Find( int number ) { var at = Array.BinarySearch( start, number ); if ( at < 0 ) at = ~at - 1; while ( start[at + 1] <= number ) at++; return (at, number - start[at]); }
		var nodes = new List<PackedNode>( total );
		var roots = new List<int>();
		var order = new List<int>( total );

		bool Make( int number, float larger, out PackedNode node )
		{
			var (piece, at) = Find( number );
			ref readonly var thing = ref pieces[piece].Things[at];
			node = thing.Node;
			node.Kind = thing.Seen ? KindOf( thing.Type, thing.Tint ) : -1;
			if ( node.Kind < 0 && children[number] == 0 ) return false;
			var radius = node.Kind < 0 ? 1 : kinds[node.Kind].Radius * MathF.Max( node.Across, node.Up );
			var reach = node.Reach > 0 ? node.Reach : types.GetValueOrDefault( thing.Type )?.Reach ?? 0;
			// Respect authored visibility. Only synthesize a distance when both sources omit it.
			if ( frontier && !(reach > 0) ) reach = children[number] > 0 ? Math.Max( 100, radius * 2 ) : Math.Clamp( radius * 30, 18, 85 );
			node = PackedNode.Of( node.Position, node.Rotation, node.Across, node.Up, node.Kind, reach, parent[number] < 0, parent[number] >= 0 && (radius < MinorMetres || radius < larger * MinorShare) );
			// From inside of it, what it's made of has to be there, however soon it says it gives way
			if ( children[number] > 0 ) node.Split = PackedNode.Metres( Math.Max( thing.ChildReach, radius * 1.1f ) );
			if ( children[number] > 0 && node.Kind >= 0 ) stands.Add( node.Kind );
			return true;
		}

		for ( var i = 0; i < total; i++ )
		{
			if ( parent[i] >= 0 || !Make( i, 0, out var node ) ) continue;
			roots.Add( nodes.Count );
			nodes.Add( node );
			order.Add( i );
		}
		for ( var i = 0; i < nodes.Count; i++ )
		{
			var number = order[i];
			if ( children[number] == 0 ) continue;
			var node = nodes[i];
			var larger = node.Kind < 0 ? 1 : kinds[node.Kind].Radius * MathF.Max( node.Across, node.Up );
			node.First = nodes.Count;
			for ( var n = 0; n < children[number]; n++ )
			{
				if ( !Make( sorted[first[number] + n], larger, out var child ) ) continue;
				nodes.Add( child );
				order.Add( sorted[first[number] + n] );
			}
			node.Count = (ushort)Math.Min( ushort.MaxValue, nodes.Count - node.First );
			nodes[i] = node;
		}

		var rooms = new List<WorldRoom>();
		foreach ( var (type, at, turn, sets) in pieces.SelectMany( x => x.Rooms ) ) AddRoom( type, at, turn, sets );
		foreach ( var kind in stands )
			if ( kinds[kind] is var k ) kinds[kind] = new WorldKind { Hash = k.Hash, Called = called, Middle = k.Middle, Radius = k.Radius, Hours = k.Hours, Textures = k.Textures, Dictionary = k.Dictionary, Form = k.Form, Tint = k.Tint, Solid = k.Solid, IsFar = true };
		return Finish( [.. kinds], [.. nodes], [.. roots], [.. rooms], [.. pieces.SelectMany( x => x.Walls )] );

		// What's in a building. None of it is even loaded until you're next to it.
		void AddRoom( uint type, RVec3 at, RQuat turn, uint[] sets )
		{
			if ( !types.TryGetValue( type, out var building ) || !building.IsInterior ) return;
			var inside = new List<PackedNode>();
			RVec3 min = new( float.MaxValue, float.MaxValue, float.MaxValue ), max = min * -1;
			foreach ( var thing in building.Contents.Concat( building.Sets.Where( x => sets.Contains( x.Name ) || hasSet( x.Name ) ).SelectMany( x => x.Things ) ) )
			{
				if ( !thing.IsSeen || KindOf( thing.Type, thing.Tint ) is var kind && kind < 0 ) continue;
				var what = types[thing.Type];
				var place = at + turn.Rotate( thing.Position );
				var rotation = (turn * thing.Rotation).Normalized();
				inside.Add( PackedNode.Of( place, rotation, thing.Scale.X, thing.Scale.Z, kind, MathF.Min( RoomSight, thing.Reach > 0 ? thing.Reach : what.Reach ), apart: false, minor: true ) );
				var (middle, radius) = (place + rotation.Rotate( what.Center ), what.Radius);
				min = new( MathF.Min( min.X, middle.X - radius ), MathF.Min( min.Y, middle.Y - radius ), MathF.Min( min.Z, middle.Z - radius ) );
				max = new( MathF.Max( max.X, middle.X + radius ), MathF.Max( max.Y, middle.Y + radius ), MathF.Max( max.Z, middle.Z + radius ) );
			}
			if ( inside.Count == 0 ) return;
			roots.Add( nodes.Count );
			var node = PackedNode.Of( at, turn, 1, 1, rooms.Count, 0, room: true );
			(node.First, node.Count) = (nodes.Count + 1, (ushort)Math.Min( ushort.MaxValue, inside.Count ));
			rooms.Add( new( type, called( type ) ?? $"{type:x8}", at, turn, (min + max) * 0.5f, (max - min) * 0.5f ) );
			nodes.Add( node );
			nodes.AddRange( inside );
		}
	}
	/// <summary>What a model's list says about doors.</summary>
	const uint Swings = 1 << 26;

	static WorldMap Finish( WorldKind[] kinds, PackedNode[] nodes, int[] roots, WorldRoom[] rooms, WorldWall[] walls ) => new WorldMap
	{
		Name = "Los Santos", ZUp = true, Kinds = kinds, Nodes = new PackedNodes( nodes, kinds, rooms ), Roots = roots, Rooms = rooms, Walls = walls
	}.Sorted();

	/// <summary>All of it in one piece, to have it back in no time. Nothing of the game's own is in it but where things are.</summary>
	public static void Save( WorldMap map, BinaryWriter to )
	{
		var nodes = ((PackedNodes)map.Nodes).All;
		to.Write( Format );
		to.Write( map.Kinds.Length );
		foreach ( var k in map.Kinds )
		{
			to.Write( k.Hash ); to.Write( k.Textures ); to.Write( k.Dictionary ); to.Write( k.Middle.X ); to.Write( k.Middle.Y ); to.Write( k.Middle.Z ); to.Write( k.Radius );
			to.Write( k.Hours | (k.IsFar ? 1u << 24 : 0) | (k.Door ? 1u << 25 : 0) | (uint)k.Form << 26 | (k.Solid ? 1u << 28 : 0) );
			to.Write( k.Tint );
		}
		to.Write( map.Roots.Length );
		foreach ( var x in map.Roots ) to.Write( x );
		to.Write( map.Rooms.Length );
		foreach ( var x in map.Rooms ) { to.Write( x.Model ); to.Write( x.Name ); foreach ( var v in new[] { x.Position.X, x.Position.Y, x.Position.Z, x.Rotation.X, x.Rotation.Y, x.Rotation.Z, x.Rotation.W, x.Middle.X, x.Middle.Y, x.Middle.Z, x.Half.X, x.Half.Y, x.Half.Z } ) to.Write( v ); }
		to.Write( map.Walls.Length );
		foreach ( var x in map.Walls ) foreach ( var v in new[] { x.Middle.X, x.Middle.Y, x.Middle.Z, x.Half.X, x.Half.Y, x.Half.Z, x.Sin, x.Cos } ) to.Write( v );
		to.Write( nodes.Length );
		var block = new byte[Together * PackedNode.Bytes];
		for ( var i = 0; i < nodes.Length; i += Together )
		{
			var many = Math.Min( Together, nodes.Length - i );
			for ( var k = 0; k < many; k++ ) nodes[i + k].Write( block.AsSpan( k * PackedNode.Bytes ) );
			to.Write( block, 0, many * PackedNode.Bytes );
		}
	}

	/// <summary>How many places go in or out at once.</summary>
	const int Together = 4096;

	/// <returns>Null if it was saved another way.</returns>
	public static WorldMap Load( BinaryReader from, Func<uint, string> called )
	{
		if ( from.ReadInt32() != Format ) return null;
		float F() => from.ReadSingle();
		RVec3 V() => new( F(), F(), F() );
		int Count( int most ) => from.ReadInt32() is >= 0 and var n && n <= most ? n : throw new IOException( "saved map is damaged" );
		void Fill( Span<byte> into ) { while ( into.Length > 0 ) { var got = from.Read( into ); if ( got <= 0 ) throw new IOException( "saved map ends early" ); into = into[got..]; } }
		var kinds = new WorldKind[Count( 2_000_000 )];
		for ( var i = 0; i < kinds.Length; i++ )
		{
			var (hash, textures, dictionary, middle, radius, marks) = (from.ReadUInt32(), from.ReadUInt32(), from.ReadUInt32(), V(), F(), from.ReadUInt32());
			var tint = from.ReadByte();
			kinds[i] = new WorldKind { Hash = hash, Called = called, Textures = textures, Dictionary = dictionary, Middle = middle, Radius = radius, Hours = marks & 0xFFFFFF, IsFar = (marks & 1u << 24) != 0, Door = (marks & 1u << 25) != 0, Form = (byte)(marks >> 26 & 3), Tint = tint, Solid = (marks & 1u << 28) != 0 };
		}
		var roots = new int[Count( 4_000_000 )];
		for ( var i = 0; i < roots.Length; i++ ) roots[i] = from.ReadInt32();
		var rooms = new WorldRoom[Count( 100_000 )];
		for ( var i = 0; i < rooms.Length; i++ ) rooms[i] = new( from.ReadUInt32(), from.ReadString(), V(), new( F(), F(), F(), F() ), V(), V() );
		var walls = new WorldWall[Count( 1_000_000 )];
		for ( var i = 0; i < walls.Length; i++ ) walls[i] = new( V(), V(), F(), F() );
		var nodes = new PackedNode[Count( 4_000_000 )];
		var block = new byte[Together * PackedNode.Bytes];
		for ( var i = 0; i < nodes.Length; i += Together )
		{
			var many = Math.Min( Together, nodes.Length - i );
			Fill( block.AsSpan( 0, many * PackedNode.Bytes ) );
			for ( var k = 0; k < many; k++ ) nodes[i + k] = PackedNode.Read( block.AsSpan( k * PackedNode.Bytes ) );
		}
		foreach ( ref readonly var node in nodes.AsSpan() )
			if ( node.Kind >= (node.Room ? rooms.Length : kinds.Length) || node.First < 0 || node.First + node.Count > nodes.Length ) throw new IOException( "saved map is damaged" );
		return Finish( kinds, nodes, roots, rooms, walls );
	}
}
