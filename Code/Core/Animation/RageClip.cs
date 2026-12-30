using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;

namespace RageMounts.Core.Animation;

/// <summary>What an animation track drives. Only the ones used here are named.</summary>
internal static class TrackId
{
	public const byte BonePosition = 0, BoneRotation = 1, MoverPosition = 5, MoverRotation = 6;
	public const byte CameraPosition = 7, CameraRotation = 8, CameraFov = 27;
	/// <summary>What the controls of a face are set to in RDR1. The first kind are one number each, the second go across and up. <see cref="FaceControls"/> says what they do.</summary>
	public const byte FaceShape = 24, FaceMove = 25;
	/// <summary>GTA IV's cutscene cameras store their field of view here instead.</summary>
	public const byte CutsceneCameraFov = 136;
	/// <summary>Where GTA IV says what happens when.</summary>
	public const byte Switches = 128, Sound = 131;
	public const byte LightColour = 139, LightStrength = 140, LightRange = 141, LightCone = 142, LightDirection = 143;
}

internal enum ChannelKind : byte
{
	RawFloat = 1, StaticFloat = 4, QuantizedFloat = 6, RawInt = 7, StaticQuaternion = 9, StaticInt = 11, RunLengthInt = 12, StaticVector = 13, SmallestThree = 14
}

/// <summary>One compressed component stream of a track.</summary>
internal sealed class RageChannel
{
	public ChannelKind Kind;
	float[] values = [];
	float[][] quaternion;
	int missing;

	public int Components => Kind switch { ChannelKind.StaticVector => 3, ChannelKind.StaticQuaternion or ChannelKind.SmallestThree => 4, _ => 1 };

	/// <summary>One whose numbers are there already, as many as there are frames unless they never change.</summary>
	public static RageChannel Of( ChannelKind kind, float[] values ) => new() { Kind = kind, values = values };

	/// <summary>A rotation from three of its numbers. The other is worked out from those.</summary>
	/// <param name="missing">Which one that is.</param>
	public static RageChannel Rest( RageChannel a, RageChannel b, RageChannel c, int missing ) => new() { Kind = ChannelKind.SmallestThree, quaternion = [a.values, b.values, c.values], missing = missing };

	public static RageChannel Read( RageResource r, uint p )
	{
		var channel = new RageChannel { Kind = (ChannelKind)r.U8( p + 5, "channel type" ) };
		switch ( channel.Kind )
		{
			case ChannelKind.StaticFloat: channel.values = [r.F32( p + 8 )]; break;
			case ChannelKind.StaticInt: channel.values = [r.I32( p + 8 )]; break;
			case ChannelKind.StaticVector: { var v = r.Vec3( r.U32( p + 8 ), "static vector" ); channel.values = [v.X, v.Y, v.Z]; break; }
			case ChannelKind.StaticQuaternion: { var q = r.Vec4( r.U32( p + 8 ), "static quaternion" ); channel.values = [q.X, q.Y, q.Z, q.W]; break; }
			case ChannelKind.RawFloat: channel.values = [.. r.Array32( p + 8, "raw floats" ).Select( BitConverter.UInt32BitsToSingle )]; break;
			case ChannelKind.RawInt: channel.values = [.. r.Array32( p + 8, "raw ints" ).Select( x => (float)(int)x )]; break;
			case ChannelKind.QuantizedFloat: channel.values = Packed( r, p + 8, r.F32( p + 20 ), r.F32( p + 24 ) ); break;
			case ChannelKind.RunLengthInt: channel.values = RunLength( r, p + 8 ); break;
			case ChannelKind.SmallestThree:
				channel.quaternion = new float[3][];
				for ( uint i = 0; i < 3; i++ )
				{
					var offset = r.F32( p + 8 + i * 8, "quaternion" );
					var packed = r.U32( p + 12 + i * 8, "quaternion" );
					channel.quaternion[i] = packed == 0 ? [offset] : Packed( r, packed + 4, r.F32( packed ), offset );
				}
				channel.missing = (int)r.U32( p + 32, "quaternion order" );
				break;
			default: throw new RageFormatException( $"animation channel type {(byte)channel.Kind} isn't supported" );
		}
		return channel;
	}

	/// <summary>A bit-packed array: data pointer, bits per element, element count.</summary>
	static float[] Packed( RageResource r, uint header, float scale, float offset )
	{
		var size = r.U32( header + 4, "packed size" );
		var count = r.U32( header + 8, "packed count" );
		if ( size > 32 || count > 65536 ) throw new RageFormatException( $"packed array is {count}x{size} bits" );
		if ( size == 0 || count == 0 ) return [offset];
		var bytes = (int)((size * count + 31 >> 5) * 4);
		var data = r.Slice( r.U32( header ), bytes, "packed values" );
		var mask = size == 32 ? uint.MaxValue : (1u << (int)size) - 1;
		var result = new float[count];
		for ( uint i = 0; i < count; i++ )
		{
			var bit = i * size;
			var word = (int)(bit >> 5) * 4;
			ulong window = BinaryPrimitives.ReadUInt32LittleEndian( data[word..] );
			if ( word + 8 <= bytes ) window |= (ulong)BinaryPrimitives.ReadUInt32LittleEndian( data[(word + 4)..] ) << 32;
			result[i] = ((uint)(window >> (int)(bit & 31)) & mask) * scale + offset;
		}
		return result;
	}

	/// <summary>Integer values and Rice-coded run lengths, expanded to one value per frame.</summary>
	static float[] RunLength( RageResource r, uint p )
	{
		var runs = r.Array32( p, "run values" );
		var bits = r.U32( p + 12, "run bits" );
		var divisor = (int)r.U32( p + 16, "run divisor" );
		if ( runs.Length == 0 || bits == 0 ) return [0];
		if ( divisor > 15 || bits > 1 << 20 ) throw new RageFormatException( "run-length channel is invalid" );
		var words = r.Items32( r.U32( p + 8 ), (int)(bits + 31 >> 5), "run lengths" );
		uint at = 0;
		uint Bit() => at < bits ? words[at >> 5] >> (int)(at++ & 31) & 1 : throw new RageFormatException( "run-length channel is truncated" );
		var result = new List<float>();
		foreach ( var value in runs )
		{
			if ( at >= bits ) break;
			var length = 0;
			while ( Bit() == 0 ) length++;
			for ( var i = 0; i < divisor; i++ ) length = i == 0 ? length << divisor | (int)Bit() : length | (int)Bit() << i;
			if ( length != 0 ) Bit(); // Sign, runs are never negative
			if ( length > 65536 - result.Count ) throw new RageFormatException( "run-length channel is too long" );
			for ( var i = 0; i < length; i++ ) result.Add( (int)value );
		}
		return result.Count == 0 ? [(int)runs[0]] : [.. result];
	}

	static float At( float[] v, int frame ) => v.Length == 0 ? 0 : v[Math.Min( frame, v.Length - 1 )];

	public void Evaluate( int frame, Span<float> output )
	{
		if ( Kind is ChannelKind.StaticVector or ChannelKind.StaticQuaternion ) { values.CopyTo( output ); return; }
		if ( Kind != ChannelKind.SmallestThree ) { output[0] = At( values, frame ); return; }
		float a = At( quaternion[0], frame ), b = At( quaternion[1], frame ), c = At( quaternion[2], frame );
		var d = MathF.Sqrt( Math.Max( 0, 1 - a * a - b * b - c * c ) );
		(output[0], output[1], output[2], output[3]) = missing switch { 0 => (d, a, b, c), 1 => (a, d, b, c), 2 => (a, b, d, c), _ => (a, b, c, d) };
	}
}

/// <summary>
/// Something that happens at a moment in an animation. GTA IV keeps switches and sounds among its tracks, and RDR1 keeps
/// a list of them with the clip.
/// </summary>
/// <param name="Sound">The hash of the sound to play, or nothing.</param>
/// <param name="Name">What it's called, where the game says.</param>
/// <param name="Flags">GTA IV's switches, which <see cref="CueFlags"/> gives names to.</param>
internal readonly record struct Cue( float Time, uint Sound, string Name, int Flags );

/// <summary>What the switches in GTA IV's weapon animations mean, going by what's happening when each is on.</summary>
internal static class CueFlags
{
	public const int Aimed = 0x1, LoopStart = 0x2, Shot = 0x4, Lowered = 0x8, Hit = 0x10, Recoil = 0x200, Swinging = 0x400, Shown = 0x800, Hidden = 0x1000, Thrown = 0x210, LoopEnd = 0x8000;
}

/// <summary>One animation: blocks of consecutive frames, each holding every track's channels for those frames.</summary>
internal sealed class RageClip
{
	public string Name = "";
	public uint Hash;
	public int Frames;
	public float Duration;
	public bool Looped;
	/// <summary>
	/// Set for GTA V's, which begin turned any way at all and a metre off the ground, where the middle of whoever is in it
	/// is. Neither is meant to show.
	/// </summary>
	public bool Loose;
	/// <summary>Other names this goes by. RDR1's clips point to animations that can be called something else.</summary>
	public List<(uint Hash, string Name)> Aliases = [];
	/// <summary>What RDR1 lists with it.</summary>
	List<Cue> listed = [];
	int framesPerBlock = 1;
	Dictionary<(byte Track, ushort Bone), RageChannel[]>[] blocks = [];
	/// <summary>
	/// For a clip of GTA V's that plays several animations at once, the others. Each moves what the ones before it don't, has
	/// frames of its own, and runs as fast as it takes to end together with this one.
	/// </summary>
	RageClip[] others = [];

	/// <summary>One of the stretches that a long animation is kept in. It isn't there until it's been read.</summary>
	/// <param name="start">Seconds into the whole.</param>
	/// <param name="length">How long it takes.</param>
	internal sealed class Stretch( float start, float length )
	{
		public float Start => start;
		public float Length => length;
		public RageClip Clip;
	}
	/// <summary>For a long one of Red Dead Redemption 2's, what plays one after another. If the next isn't there yet, the last one holds still.</summary>
	Stretch[] stretches = [];
	/// <summary>Seconds of those that come before it.</summary>
	float ahead;

	/// <summary>One that goes on for several stretches. The first of them has to be there.</summary>
	public static RageClip Lasting( string name, uint hash, Stretch[] stretches )
	{
		var length = stretches[^1].Start + stretches[^1].Length;
		return new() { Name = name, Hash = hash, stretches = stretches, Duration = length, Frames = (int)MathF.Round( length * stretches[0].Clip.FrameRate ) + 1 };
	}

	public RageClip() { }

	/// <summary>One of GTA V's.</summary>
	/// <param name="blocks">What each stretch of it has, by track and bone.</param>
	/// <param name="perBlock">Frames in each of them.</param>
	public RageClip( Dictionary<(byte Track, ushort Bone), RageChannel[]>[] blocks, int perBlock ) => (this.blocks, framesPerBlock) = (blocks, perBlock);

	/// <summary>All or part of this under another name.</summary>
	public RageClip Named( string name, uint hash, float start, float end )
	{
		var made = Part( name, hash, start, end );
		made.Loose = Loose;
		return made;
	}

	RageClip Part( string name, uint hash, float start, float end )
	{
		var whole = !float.IsFinite( start ) || !float.IsFinite( end ) || start <= 0.001f && end >= Duration - 0.001f || end <= start;
		return whole ? new RageClip { Name = name, Hash = hash, Looped = Looped, first = first, Frames = Frames, Duration = Duration, framesPerBlock = framesPerBlock, blocks = blocks, others = others, stretches = stretches, ahead = ahead } : Cut( name, hash, Math.Max( 0, start ), Math.Min( end, Duration ) );
	}

	/// <summary>Several that play at once, as one. The one with the most frames goes first.</summary>
	/// <param name="length">Seconds all of it takes.</param>
	public static RageClip Together( List<RageClip> parts, float length )
	{
		var main = parts.MaxBy( x => x.FrameRate );
		main.others = [.. parts.Where( x => x != main )];
		// How fast each goes only makes up for the frames it's stored with
		if ( length > 0 ) main.Duration = length;
		return main;
	}

	public float FrameRate => Duration > 0 && Frames > 1 ? (Frames - 1) / Duration : 30f;
	public IEnumerable<(byte Track, ushort Bone)> Tracks => blocks.SelectMany( x => x.Keys ).Concat( others.SelectMany( x => x.Tracks ) ).Concat( stretches.Where( x => x.Clip is not null ).SelectMany( x => x.Clip.Tracks ) ).Distinct();
	/// <remarks>Asked for every bone of everybody in every frame, so nothing may be made for it, which a lambda would.</remarks>
	public bool Has( byte track, ushort bone = 0 )
	{
		if ( blocks.Length > 0 && blocks[0].ContainsKey( (track, bone) ) ) return true;
		foreach ( var other in others )
			if ( other.Has( track, bone ) ) return true;
		foreach ( var stretch in stretches )
			if ( stretch.Clip is { } clip && clip.Has( track, bone ) ) return true;
		return false;
	}
	public bool HasTrack( byte track )
	{
		if ( blocks.Length > 0 )
			foreach ( var key in blocks[0].Keys )
				if ( key.Track == track ) return true;
		foreach ( var other in others )
			if ( other.HasTrack( track ) ) return true;
		foreach ( var stretch in stretches )
			if ( stretch.Clip is { } clip && clip.HasTrack( track ) ) return true;
		return false;
	}

	/// <summary>
	/// Finds what a cutscene calls an animation. RDR1 names people with the node they hang from, as
	/// "player:character_root", and adds to the animation's name which take it is, which part of the scene it's in and
	/// how it was packed, as "player-0-2_dual_zip". The closest match wins.
	/// </summary>
	public static RageClip Find( List<RageClip> set, string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		var hash = RageHash.Of( name );
		if ( set.FirstOrDefault( x => x.Hash == hash || x.Aliases.Any( a => a.Hash == hash ) ) is { } exact ) return exact;

		var wanted = name.Split( ':' )[0];
		RageClip best = null;
		var closest = int.MaxValue;
		foreach ( var clip in set )
			foreach ( var called in clip.Aliases.Select( x => x.Name ).Prepend( clip.Name ) )
				if ( Distance( called.Split( ':' )[0], wanted ) is var distance && distance < closest ) (best, closest) = (clip, distance);
		return best;
	}

	/// <summary>How many additions have to come off the end of a name to make it match.</summary>
	static int Distance( string called, string wanted )
	{
		for ( var steps = 0; ; steps++ )
		{
			if ( called.Equals( wanted, StringComparison.OrdinalIgnoreCase ) ) return steps;
			var end = called.EndsWith( "_zip" ) ? 4 : called.EndsWith( "_dual" ) ? 5 : 0;
			if ( end == 0 )
			{
				while ( end < called.Length && char.IsAsciiDigit( called[^(end + 1)] ) ) end++;
				if ( end == 0 || end == called.Length || called[^++end] != '-' ) return int.MaxValue;
			}
			called = called[..^end];
		}
	}

	/// <summary>How long the longest animation runs, without decoding any.</summary>
	public static float ReadLength( RageResource r, RageGame game )
	{
		if ( game == RageGame.GtaV ) return Clip7Reader.ReadLength( r );
		var longest = 0f;
		foreach ( var (_, pointer) in Pointers( r, game ) )
			if ( pointer != 0 && r.F32( pointer + 12, "duration" ) is var length && float.IsFinite( length ) ) longest = Math.Max( longest, length );
		return longest;
	}

	/// <summary>Reads an animation dictionary (.wad, .wcdt, or the one inside a .was) into clips by name hash.</summary>
	/// <param name="wanted">Which to read, by name. The rest are skipped, as decoding hundreds takes a while.</param>
	/// <param name="inside">If it's one of Red Dead Redemption 2's with several in it, the name of the one to read.</param>
	public static List<RageClip> ReadDictionary( RageResource r, RageGame game, Action<string> report = null, Func<string, bool> wanted = null, string inside = null )
	{
		if ( game == RageGame.GtaV ) return Clip7Reader.ReadDictionary( r, report, wanted );
		if ( game == RageGame.Rdr2 ) return Clip8Reader.ReadDictionary( r, report, wanted, inside: inside );
		var result = new List<RageClip>();
		var byPointer = new Dictionary<uint, RageClip>();
		RageClip Get( uint pointer, uint hash )
		{
			if ( pointer == 0 ) return null;
			if ( byPointer.TryGetValue( pointer, out var known ) ) return known;
			try { return byPointer[pointer] = Read( r, pointer, hash, game ); }
			catch ( RageFormatException e ) { report?.Invoke( $"animation 0x{hash:x8}: {e.Message}" ); return byPointer[pointer] = null; }
		}
		var hashes = new Dictionary<uint, uint>();
		foreach ( var (hash, pointer) in Pointers( r, game ) )
		{
			hashes.TryAdd( pointer, hash );
			if ( pointer != 0 && (wanted is null || wanted( NameOf( r, pointer, hash ) )) && Get( pointer, hash ) is { } clip ) result.Add( clip );
		}
		if ( game == RageGame.GtaIv || ClipDictionary( r ) is not (var clips and not 0) ) return result;

		foreach ( var (hash, clip) in Map( r, clips + 20, "clip map" ) )
		{
			// Only clips that play one animation as it is, blends of several aren't used by cutscenes
			if ( clip == 0 || r.U8( clip + 4, "clip type" ) != 1 ) continue;
			var pointer = r.U32( clip + 40, "clip animation" );
			var name = CleanName( r.String( r.U32( clip + 8, "clip name" ) ) ?? "" );
			List<Cue> Listed( float length ) => Cues( r, clip, length );
			if ( !byPointer.TryGetValue( pointer, out var animation ) || animation is null )
			{
				if ( wanted is null || !wanted( name ) || !hashes.TryGetValue( pointer, out var own ) || (animation = Get( pointer, own )) is null ) continue;
			}
			// Short ones are often kept one after the other in a single long animation
			float start = r.F32( clip + 44, "clip start" ), end = r.F32( clip + 48, "clip end" );
			if ( float.IsFinite( start ) && float.IsFinite( end ) && start >= 0 && end > start && (start > 0.02f || end < animation.Duration - 0.05f) )
			{
				if ( wanted is not null && !wanted( name ) ) continue;
				var part = animation.Cut( name, hash, start, Math.Min( end, animation.Duration ) );
				part.listed = Listed( part.Duration );
				result.Add( part );
			}
			else
			{
				animation.Aliases.Add( (hash, name) );
				if ( animation.listed.Count == 0 ) animation.listed = Listed( animation.Duration );
				if ( wanted is not null && !result.Contains( animation ) ) result.Add( animation );
			}
		}
		return result;
	}

	/// <summary>
	/// What a clip of RDR1's says happens in it: each has when it starts and ends, as shares of the whole, and points to a
	/// few descriptions, one of which has the name of a sound written in it.
	/// </summary>
	static List<Cue> Cues( RageResource r, uint clip, float length )
	{
		var result = new List<Cue>();
		var tags = r.U32( clip + 0x1C, "clip tags" );
		if ( tags == 0 ) return result;
		foreach ( var tag in r.Array32( tags + 8, "clip tags" ) )
		{
			if ( tag == 0 ) continue;
			var at = r.F32( tag + 8, "clip tag" );
			var what = r.U32( tag + 0x1C, "clip tag" );
			if ( what == 0 || !(at >= 0 && at <= 1) ) continue;
			foreach ( var described in r.Array32( what + 4, "clip tag" ) )
				if ( described != 0 && r.String( described + 0x24 ) is { Length: > 2 } name && name.All( x => char.IsAsciiLetterOrDigit( x ) || x == '_' ) )
					result.Add( new Cue( at * length, RageHash.Of( name ), name, 0 ) );
		}
		result.Sort( ( a, b ) => a.Time.CompareTo( b.Time ) );
		return result;
	}

	/// <summary>
	/// How far off the ground it was made, in inches. Some of RDR1's were, by a couple of metres either way, and that isn't
	/// meant to show. A crouch or a step up is less.
	/// </summary>
	public float Above( RageAxes axes ) => Loose ? RageAxes.InchesPerMetre : above ??= axes.Position( Position( TrackId.MoverPosition, 0, 0 ) ?? default ).Z is var height && MathF.Abs( height ) > 40 ? height : 0;
	float? above;

	/// <summary>
	/// Which way whoever is in it faces as it begins, in degrees. In RDR1 that's only where they happened to be looking. In
	/// GTA IV it's part of how they stand, so there it's nothing.
	/// </summary>
	public float Facing( RageAxes axes )
	{
		if ( facing is { } known ) return known;
		var q = axes == RageAxes.ZUp && !Loose ? RQuat.Identity : axes.Rotation( Rotation( TrackId.MoverRotation, 0, 0 ) ?? RQuat.Identity );
		facing = known = MathF.Atan2( 2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.Y * q.Y + q.Z * q.Z) ) * 180 / MathF.PI;
		return known;
	}
	float? facing;

	/// <summary>Notes what happens in it, in order.</summary>
	public RageClip Saying( List<Cue> cues ) { listed = cues; return this; }

	/// <summary>Everything that happens in it, in order.</summary>
	public List<Cue> Cues()
	{
		if ( listed.Count > 0 || blocks.Length == 0 ) return listed;
		var result = new List<Cue>();
		if ( !Has( TrackId.Switches ) && !Has( TrackId.Sound ) ) return result;
		for ( var i = 0; i < Frames; i++ )
		{
			// The hash went through a number that can't hold all of it, so what comes back is only close
			var sound = Raw( TrackId.Sound, 0, i )?.X ?? 0;
			var flags = (int)(Raw( TrackId.Switches, 0, i )?.X ?? 0);
			if ( sound != 0 || flags != 0 ) result.Add( new Cue( i / FrameRate, sound < 0 ? (uint)(int)Math.Max( sound, int.MinValue ) : (uint)Math.Min( sound, uint.MaxValue - 256f ), null, flags ) );
		}
		return result;
	}

	/// <summary>Part of this animation as one of its own.</summary>
	public RageClip Cut( string name, uint hash, float start, float end )
	{
		var rate = FrameRate;
		var from = (int)MathF.Round( start * rate );
		return new RageClip { Name = name, Hash = hash, Looped = Looped, first = first + from, Frames = Math.Clamp( (int)MathF.Round( end * rate ) - from + 1, 1, Math.Max( 1, Frames - from ) ), Duration = end - start, framesPerBlock = framesPerBlock, blocks = blocks, others = [.. others.Select( x => x.Cut( name, hash, start, end ) )], stretches = stretches, ahead = ahead + start };
	}
	/// <summary>How many frames of its data come before it.</summary>
	int first;

	/// <summary>Drops the folder and extension. A colon stays, it separates a person from the node they hang from.</summary>
	static string CleanName( string name )
	{
		name = name[(name.LastIndexOfAny( ['/', '\\'] ) + 1)..].ToLowerInvariant();
		return name.EndsWith( ".anim" ) || name.EndsWith( ".clip" ) ? name[..^5] : name;
	}

	/// <summary>A cutscene's .wcdt is a clip dictionary. A .was wraps one.</summary>
	static uint ClipDictionary( RageResource r ) => r.Type == 31 ? r.Root : r.U32( r.Root + 20, "clip dictionary" );

	/// <summary>RDR1's maps: buckets that chain by hash collision.</summary>
	static List<(uint Hash, uint Pointer)> Map( RageResource r, uint header, string what )
	{
		var result = new List<(uint, uint)>();
		foreach ( var bucket in r.Array32( header, what ) )
		{
			var guard = 0;
			for ( var entry = bucket; entry != 0; entry = r.U32( entry + 8, what ) )
			{
				if ( ++guard > 4096 ) throw new RageFormatException( $"{what} has a cycle" );
				result.Add( (r.U32( entry, what ), r.U32( entry + 4, what )) );
			}
		}
		return result;
	}

	static List<(uint Hash, uint Pointer)> Pointers( RageResource r, RageGame game )
	{
		var pointers = new List<(uint Hash, uint Pointer)>();
		if ( game == RageGame.GtaIv )
		{
			var hashes = r.Array32( r.Root + 16, "animation names" );
			var items = r.Array32( r.Root + 24, "animations" );
			if ( hashes.Length != items.Length ) throw new RageFormatException( $"{hashes.Length} names for {items.Length} animations" );
			pointers.AddRange( hashes.Zip( items ) );
		}
		else
		{
			var clips = ClipDictionary( r );
			var animations = clips == 0 ? 0 : r.U32( clips + 12, "animation dictionary" );
			if ( animations != 0 ) pointers = Map( r, animations + 12, "animation map" );
		}
		return pointers;
	}

	static string NameOf( RageResource r, uint p, uint hash ) => r.U32( p + 28 ) is var text and not 0 && r.String( text ) is { Length: > 0 } name ? CleanName( name ) : $"0x{hash:x8}";

	static RageClip Read( RageResource r, uint p, uint hash, RageGame game )
	{
		var clip = new RageClip
		{
			Hash = hash,
			Name = NameOf( r, p, hash ),
			Looped = (r.U16( p + 4 ) & 1) != 0,
			Frames = r.U16( p + 8, "frame count" ),
			framesPerBlock = Math.Max( 1, (int)r.U16( p + 10 ) ),
			Duration = r.F32( p + 12, "duration" )
		};
		var channels = new Dictionary<uint, RageChannel>();
		var blocks = r.Array32( p + 20, "animation blocks" );
		clip.blocks = new Dictionary<(byte, ushort), RageChannel[]>[blocks.Length];
		for ( var i = 0; i < blocks.Length; i++ )
		{
			var tracks = clip.blocks[i] = new();
			if ( blocks[i] == 0 ) continue;
			foreach ( var chunk in r.Array32( blocks[i] + (game == RageGame.GtaIv ? 0u : 4u), "animation tracks" ) )
			{
				if ( chunk == 0 ) continue;
				var list = new List<RageChannel>();
				for ( uint c = 0; c < 4; c++ )
				{
					var pointer = r.U32( chunk + 4 + c * 4, "animation channel" );
					if ( pointer == 0 ) continue;
					if ( !channels.TryGetValue( pointer, out var channel ) ) channels[pointer] = channel = RageChannel.Read( r, pointer );
					list.Add( channel );
				}
				tracks.TryAdd( (r.U8( chunk ), r.U16( chunk + 2 )), [.. list] );
			}
		}
		return clip;
	}

	RVec4? Raw( byte track, ushort bone, int frame )
	{
		if ( blocks.Length == 0 ) return null;
		frame += first;
		var block = Math.Min( frame / framesPerBlock, blocks.Length - 1 );
		if ( !blocks[block].TryGetValue( (track, bone), out var channels ) )
		{
			return null;
		}
		Span<float> v = stackalloc float[8];
		v.Clear();
		var at = 0;
		foreach ( var channel in channels )
		{
			if ( at >= 4 ) break;
			channel.Evaluate( frame - block * framesPerBlock, v[at..] );
			at += channel.Components;
		}
		return new RVec4( v[0], v[1], v[2], v[3] );
	}

	(int A, int B, float T) Frame( float time )
	{
		var last = Math.Max( 0, Frames - 1 );
		var f = Math.Clamp( time * FrameRate, 0, last );
		var a = (int)f;
		return (a, Math.Min( a + 1, last ), f - a);
	}

	/// <summary>Another animation that has some of the bones instead of this one, and how many times it plays meanwhile.</summary>
	(RageClip Clip, HashSet<ushort> Bones, int Times)? over;

	/// <summary>
	/// The same with some bones doing something else, as when somebody walks with a rifle in their hands: GTA V only has the
	/// arms for that, and puts them on however they walk.
	/// </summary>
	public RageClip With( RageClip clip, HashSet<ushort> bones )
	{
		if ( clip is not { Duration: > 0 } ) return this;
		var made = Named( Name, Hash, 0, Duration );
		(made.Aliases, made.listed) = (Aliases, listed);
		made.over = (clip, bones, Math.Max( 1, (int)MathF.Round( Duration / clip.Duration ) ));
		return made;
	}

	/// <summary>Which of the animations at once has something in it, and what time that is there.</summary>
	RageClip Holder( byte track, ushort bone, ref float time )
	{
		if ( over is { } own && track <= TrackId.BoneRotation && own.Bones.Contains( bone ) && own.Clip.Has( track, bone ) )
		{
			if ( Duration > 0 ) time = Math.Clamp( time / Duration, 0, 1 ) * own.Times % 1.0001f * own.Clip.Duration;
			return own.Clip;
		}
		if ( stretches.Length > 0 )
		{
			time += ahead;
			var now = stretches[0];
			foreach ( var stretch in stretches ) if ( stretch.Start <= time + 0.0005f && stretch.Clip is not null ) now = stretch;
			if ( now.Clip is not { } clip ) return this;
			time = now.Length > 0 ? Math.Clamp( (time - now.Start) / now.Length, 0, 1 ) * clip.Duration : 0;
			return clip;
		}
		if ( others.Length == 0 || blocks.Length > 0 && blocks[0].ContainsKey( (track, bone) ) ) return this;
		foreach ( var other in others )
		{
			if ( !other.Has( track, bone ) ) continue;
			if ( Duration > 0 ) time *= other.Duration / Duration;
			return other;
		}
		return this;
	}

	public RVec3? Position( byte track, ushort bone, float time )
	{
		if ( Holder( track, bone, ref time ) is var holder && holder != this ) return holder.Position( track, bone, time );
		var (a, b, t) = Frame( time );
		if ( Raw( track, bone, a )?.Xyz is not { } from ) return null;
		return Raw( track, bone, b )?.Xyz is { } to ? from + (to - from) * t : from;
	}

	public RQuat? Rotation( byte track, ushort bone, float time )
	{
		if ( Holder( track, bone, ref time ) is var holder && holder != this ) return holder.Rotation( track, bone, time );
		var (a, b, t) = Frame( time );
		if ( Raw( track, bone, a ) is not { } from ) return null;
		var first = new RQuat( from.X, from.Y, from.Z, from.W ).Normalized();
		return Raw( track, bone, b ) is { } to ? RQuat.Blend( first, new RQuat( to.X, to.Y, to.Z, to.W ).Normalized(), t ) : first;
	}

	public RVec3? PositionAtFrame( byte track, ushort bone, int frame ) => stretches.Length > 0 ? Position( track, bone, frame / FrameRate ) : Raw( track, bone, frame )?.Xyz;
	public RQuat? RotationAtFrame( byte track, ushort bone, int frame ) => stretches.Length > 0 ? Rotation( track, bone, frame / FrameRate ) : Raw( track, bone, frame ) is { } q ? new RQuat( q.X, q.Y, q.Z, q.W ).Normalized() : null;

	/// <summary>A single number, not blended, since these can be switches.</summary>
	public float? Value( byte track, ushort bone, float time )
	{
		var holder = Holder( track, bone, ref time );
		return holder.Raw( track, bone, holder.Frame( time ).A )?.X;
	}
}
