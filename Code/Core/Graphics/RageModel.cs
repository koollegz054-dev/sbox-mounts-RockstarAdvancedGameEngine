using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Graphics;

/// <summary>Which game something is from. The first two share most of their formats, and the third has its own.</summary>
internal enum RageGame { GtaIv, Rdr1, GtaV, Rdr2 }

internal sealed class RageBone
{
	public string Name;
	/// <summary>The id animations address this bone by.</summary>
	public ushort Id;
	public int Parent = -1;
	public RVec3 Position;
	public RQuat Rotation = RQuat.Identity;
}

internal sealed class RageSkeleton
{
	public RageBone[] Bones = [];

	/// <summary>
	/// The same without the first bone being somewhere else. GTA IV's guns were modelled side by side in one big room, and
	/// each still says where in it that was.
	/// </summary>
	public RageSkeleton AtOrigin() => Bones.Length == 0 ? this : new() { Bones = [new() { Name = Bones[0].Name, Id = Bones[0].Id, Rotation = Bones[0].Rotation }, .. Bones.Skip( 1 )] };

	/// <summary>
	/// The same bones with those that hold something first, and what they hang from. A model only has room for the numbers
	/// of 256, and GTA V's leads have a hundred more than that.
	/// </summary>
	/// <param name="holds">Whether something's on a bone, by its id.</param>
	public RageSkeleton WornFirst( Func<ushort, bool> holds )
	{
		var worn = new bool[Bones.Length];
		for ( var i = Bones.Length - 1; i >= 0; i-- )
		{
			worn[i] |= holds( Bones[i].Id );
			if ( worn[i] && Bones[i].Parent >= 0 ) worn[Bones[i].Parent] = true;
		}
		var order = Enumerable.Range( 0, Bones.Length ).OrderBy( i => worn[i] ? 0 : 1 ).ThenBy( i => i ).ToArray();
		var place = new int[order.Length];
		for ( var i = 0; i < order.Length; i++ ) place[order[i]] = i;
		return new() { Bones = [.. order.Select( i => Bones[i] ).Select( x => new RageBone { Name = x.Name, Id = x.Id, Parent = x.Parent < 0 ? -1 : place[x.Parent], Position = x.Position, Rotation = x.Rotation } )] };
	}

	/// <summary>Model-space bind transform of every bone. Parents always come first.</summary>
	public (RVec3 Position, RQuat Rotation)[] BindPose()
	{
		var pose = new (RVec3 Position, RQuat Rotation)[Bones.Length];
		for ( var i = 0; i < Bones.Length; i++ )
		{
			var bone = Bones[i];
			if ( bone.Parent < 0 ) { pose[i] = (bone.Position, bone.Rotation); continue; }
			var parent = pose[bone.Parent];
			pose[i] = (parent.Position + parent.Rotation.Rotate( bone.Position ), (parent.Rotation * bone.Rotation).Normalized());
		}
		return pose;
	}

	/// <summary>
	/// GTA IV's helper bones that hold part of a sleeve. They hang from the bone above the one they go with, and the game
	/// moves them itself unless an animation does, which only the players' have. So this says which bone each goes with, and how
	/// much of its roll it takes. In the players' animations the lower ones turn exactly as the forearm does. Most others' in the
	/// episodes have something left over for them that points anywhere, and would take half an arm off its elbow.
	/// </summary>
	static readonly (string Name, string With, float Roll)[] Helpers =
	[
		("Char_L_ForeTwist", "Char_L_Forearm", 1), ("Char_R_ForeTwist", "Char_R_Forearm", 1),
		// Between the shoulder, which doesn't roll, and the elbow, which does
		("L_ArmRoll", "Char_L_UpperArm", 0.5f), ("R_ArmRoll", "Char_R_UpperArm", 0.5f)
	];

	/// <summary>For each bone, the one it goes with and how much of its roll it takes. Minus one for most.</summary>
	public (int With, float Roll)[] Followers => followers ??= [.. Bones.Select( bone =>
	{
		var helper = Array.Find( Helpers, x => x.Name.Equals( bone.Name, StringComparison.OrdinalIgnoreCase ) );
		var with = helper.Name is null ? -1 : IndexOfName( helper.With );
		// They start in the same place, so the turn can be carried over as it is
		return with >= 0 && Bones[with].Parent == bone.Parent ? (with, helper.Roll) : (-1, 0f);
	} )];
	(int, float)[] followers;

	/// <summary>Turns a helper bone as the one it goes with has turned.</summary>
	/// <param name="own">How it's turned to begin with, and <paramref name="from"/> and <paramref name="to"/> are the other's turns before and now.</param>
	/// <param name="roll">How much of the roll about the arm to take. It points where the other points either way.</param>
	public static RQuat Follow( RQuat own, RQuat from, RQuat to, float roll )
	{
		var turn = (from.Inverse() * to).Normalized();
		if ( roll < 1 ) turn = (turn * RQuat.Blend( RQuat.Identity, turn.RollAboutX().Inverse(), 1 - roll )).Normalized();
		return (own * turn).Normalized();
	}

	/// <summary>Whether a helper bone still lies along the arm it's in. A bone's length is along its X axis.</summary>
	public static bool PointsAlike( RQuat a, RQuat b )
	{
		// The cosine of ten degrees
		const float nearly = 0.985f;
		RVec3 x = a.Rotate( new( 1, 0, 0 ) ), y = b.Rotate( new( 1, 0, 0 ) );
		return x.X * y.X + x.Y * y.Y + x.Z * y.Z > nearly;
	}

	public int IndexOfId( ushort id ) => Array.FindIndex( Bones, x => x.Id == id );
	public int IndexOfName( string name ) => Array.FindIndex( Bones, x => string.Equals( x.Name, name, StringComparison.OrdinalIgnoreCase ) );
}

internal struct RageVertex
{
	public RVec3 Position, Normal;
	public RVec4 Tangent;
	public float U, V;
	/// <summary>Where cliffs and roads take their texture from on RDR1's ground, and how much of it shows over the ground.</summary>
	public float U2, V2;
	/// <summary>For GTA V, how much light from all around gets to it instead.</summary>
	public byte Over;
	public byte R, G, B, A;
	/// <summary>Two parts of the second colour GTA V's ground and leaves have: which of its textures the ground has here, and which colour leaves are.</summary>
	public byte Green2, Blue2;
	/// <summary>And a third, for Red Dead Redemption 2's ground: how much there is of its second texture. The other two are for its third and fourth.</summary>
	public byte Red2;
	public byte Bone0, Bone1, Bone2, Bone3;
	public byte Weight0, Weight1, Weight2, Weight3;
}

/// <summary>A corner of some cloth, between three points of its net.</summary>
internal readonly record struct NetCorner( int Corner, byte First, byte Second, byte Third, byte ByFirst, byte BySecond, byte ByThird );

internal sealed class RageMesh
{
	public Io.Run<RageVertex> Vertices = Io.Run<RageVertex>.Empty;
	public Io.Run<int> Indices = Io.Run<int>.Empty;
	public int Material;
	/// <summary>True when vertices carry weights. Otherwise the whole mesh follows <see cref="Bone"/>.</summary>
	public bool Skinned;
	public int Bone;
	/// <summary>For GTA V's clothes, the corners that hang on a net and not on bones. See <see cref="Cloth7"/>.</summary>
	public List<NetCorner> Loose = [];
	/// <summary>Which of its level of detail's models this came from. <see cref="RageModel.Wardrobe"/> refers to them.</summary>
	public int Part;
}

/// <summary>
/// What a texture about how something shines means: only how much, or as Red Dead Redemption 2 has it, how rough it is, how
/// much light from all around gets there, and whether it's a metal.
/// </summary>
internal enum RageSurface : byte { Shine, Rough, Metal }

/// <summary>The upper of the two layers Red Dead Redemption 2's guns are painted with, and the picture of where it is.</summary>
internal sealed class RageOver { public string Colour, Bump, Surface, Mix; }

internal sealed class RageMaterial
{
	public string Shader = "";
	public string Diffuse, Normal, Specular, SignTexture;
	/// <summary>
	/// For GTA V, the picture that has the colours for its texture, which is grey, or for its corners, which only say which
	/// one they have. See <see cref="Palettes7"/>.
	/// </summary>
	public string Palette, Tints;
	/// <summary>For Red Dead Redemption 2, the three rows of its <see cref="Palette"/> that its texture mixes. See <see cref="Palettes8"/>.</summary>
	public (byte First, byte Second, byte Third)? Rows;
	/// <summary>What <see cref="Specular"/> says about it.</summary>
	public RageSurface Surface;
	/// <summary>For its guns, what's over that, and where.</summary>
	public RageOver Over;
	/// <summary>Whether the corners have the colours now.</summary>
	public bool Tinted;
	public bool Transparent, AlphaTest;
	/// <summary>Lamps and screens, which are lit up whatever the room is like.</summary>
	public bool Glows;
	/// <summary>For dirt and shadow overlays: which of the texture's colour channels holds the shape. The colour then comes from the model.</summary>
	public RVec3? Mask;
	/// <summary>For GTA IV's cars, which of the car's colours this is painted with, from 1. Zero if it isn't.</summary>
	public int Paint;
	/// <summary>Leaves, grass, hair and cloth, which are seen from both sides.</summary>
	public bool TwoSided;
	/// <summary>With <see cref="AlphaTest"/>, how solid its texture has to be somewhere for it not to be a hole.</summary>
	public float CutAt = 0.5f;
	/// <summary>Whether it's hair that shouldn't shine like one smooth thing.</summary>
	public bool Hair;
	/// <summary>With <see cref="AlphaTest"/>, how many times more solid than its texture it is where it softens out past the cut. Zero if it ends there.</summary>
	public float Soft;
	/// <summary>With <see cref="Transparent"/>, whether its corners say how much of it there is too.</summary>
	public bool CornersFade = true;
	/// <summary>For hair whose texture is a piece of a bigger one, how to get to it from the coordinates of the whole: two scales, then two offsets.</summary>
	public RVec4? Crop;
	/// <summary>Not drawn at all.</summary>
	public bool Unseen;
	/// <summary>Rivers and ponds in RDR1. Their ripples aren't a texture, the game works them out as it goes.</summary>
	public bool Water;
	/// <summary>For RDR1's ground, which is painted from several textures. Null for everything else.</summary>
	public RageGround Ground;
	/// <summary>The same for GTA V's.</summary>
	public RageLayers Layers;
	/// <summary>For GTA V, whether its corners say how much light from all around gets there, and whether that's in their fourth number.</summary>
	public bool Shaded, ShadedByFourth;
	/// <summary>Glows only once it's dark.</summary>
	public bool AtNight;
	/// <summary>How much brighter than its texture it glows, as the game has it, or zero if it doesn't say.</summary>
	public float Glow;
	/// <summary>For GTA V's furthest trees, which always face whoever's looking: how wide and tall they are at most.</summary>
	public RVec3? Stands;
}

/// <summary>
/// What a piece of RDR1's ground is painted with. Two pictures say how much of each texture goes where: blue, green and
/// red of the first are for textures 1, 2 and 3, and of the second for 4, 5 and 6. Cliffs and roads only have a texture that
/// goes over it all, which is the material's own.
/// </summary>
internal sealed class RageGround
{
	public string[] Layers = new string[6];
	public string[] Masks = new string[2];
	/// <summary>How the texture coordinates turn into those of the textures and of each picture: two scales, then two offsets.</summary>
	public RVec4 Repeat = new( 1, 1, 0, 0 );
	public RVec4[] MaskPlaces = [new( 1, 1, 0, 0 ), new( 1, 1, 0, 0 )];
}

/// <summary>
/// What a piece of GTA V's ground is painted with: up to four textures, each with its own bumps. How much there is of each is
/// said by its corners, by a picture, or by both.
/// </summary>
internal sealed class RageLayers
{
	public string[] Colours = new string[4], Bumps = new string[4];
	public string Picture;
	/// <summary>Whether only the picture says.</summary>
	public bool ByPicture;
	/// <summary>
	/// Whether it's Red Dead Redemption 2's, where the corners say how much there is of all but the first. The picture is then what colour the
	/// ground is as seen from far above, for half a kilometre of it.
	/// </summary>
	public bool Red;
	/// <summary>For those, how many times each of the textures is repeated for every time the second coordinates go up by one.</summary>
	public RVec4 Repeats = new( 1, 1, 1, 1 );
}

internal sealed class RageModel
{
	public string Name;
	public RageSkeleton Skeleton;
	/// <summary>
	/// For clothes of Red Dead Redemption 2, which only say the numbers of the bones they're on: what each that a corner has
	/// stands for. And bones they bring that nobody else has, with the number of the one those hang from.
	/// </summary>
	public ushort[] Tags;
	/// <summary>For a wearable without any usable bone tags, the bone it follows instead of the root.</summary>
	public ushort? FallbackBone;
	public List<(RageSkeleton Bones, ushort At)> Brings = [];
	public RageMaterial[] Materials = [];
	/// <summary>Meshes per level of detail, most detailed first.</summary>
	public List<List<RageMesh>> Lods = [];
	public List<float> LodDistances = [];
	public Dictionary<string, RageTexture> Textures = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>For the player of RDR1, whose model holds things he only sometimes has on. Null for everyone else.</summary>
	public RdrWardrobe Wardrobe;
	/// <summary>For RDR1's horses and mules, which of their parts are saddles, harness and the like. Null for everything else.</summary>
	public RdrTack Tack;
	/// <summary>Places on it the game has names for, in the model's own space, such as where a gun is held and where shots come out.</summary>
	public Dictionary<string, (RVec3 Position, RQuat Rotation)> Marks = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>What an RDR1 character wears that's in a file of its own, and what it is, such as "hat".</summary>
	public List<(string File, string Kind)> Extras = [];
	/// <summary>The lights that are part of it. Only GTA IV's models have any.</summary>
	public List<RageLight> Lights = [];
}

/// <summary>The last five are only in GTA V. <c>Bc4</c> and <c>Bc5</c> have one and two channels, <c>Bc7</c> is the best of them.</summary>
internal enum RageTextureFormat { Dxt1, Dxt3, Dxt5, Bgra8, L8, Rgba8, A8, Bc4, Bc5, Bc7 }

internal sealed class RageTexture
{
	public string Name;
	public int Width, Height, Mips;
	public long Area => Width > 0 && Height > 0 ? (long)Width * Height : 0;
	public RageTextureFormat Format;
	/// <summary>Null once it's on the graphics card and no longer needed here.</summary>
	public byte[] Data;
	/// <summary>How many bytes that is, as a borrowed block can be longer, and where they were in the file.</summary>
	public int Size;
	public uint Pointer;
	/// <summary>Whether <see cref="Data"/> is already in the order s&amp;box wants, and has to go back to <see cref="Io.RagePool"/>.</summary>
	public bool Borrowed;
	/// <summary>Whether <see cref="Data"/> is in the game's order, but in a block that has to go back there too.</summary>
	public bool Lent;
	/// <summary>Its pixels, without whatever else is in the block they're in.</summary>
	public ReadOnlySpan<byte> Pixels => Data is null ? default : Borrowed || Lent ? Data.AsSpan( 0, Size ) : Data;
	/// <summary>What it became on the graphics card.</summary>
	public object Uploaded;

	/// <summary>Whether much of it is clear, looking only at formats with real transparency.</summary>
	public bool MostlyClear() { lock ( this ) return (clear ??= Data is null ? null : LooksClear()) ?? false; }
	bool? clear;

	bool LooksClear() => LooksClear( Pixels );

	/// <summary>How many pixels across a texture that's read on this thread may be, or 0 for as many as it has. Bigger ones start with a smaller copy.</summary>
	[ThreadStatic] static int most;
	public static int Most => most;
	/// <summary>Has every texture that's read until this is disposed of be no bigger than it has to be.</summary>
	public readonly struct Limit : IDisposable
	{
		readonly int before;
		public Limit( int across ) { before = most; most = before > 0 && before < across ? before : across; }
		public void Dispose() => most = before;
	}

	/// <summary>Leaves out the copies that are bigger than <see cref="Most"/>. Only before its pixels are taken.</summary>
	public RageTexture Limited()
	{
		while ( most > 0 && Mips > 1 && Math.Max( Width, Height ) > most )
		{
			var size = MipBytes( Format, Width, Height );
			(Pointer, Size, Mips, Width, Height) = (Pointer + (uint)size, Size - size, Mips - 1, Math.Max( 1, Width / 2 ), Math.Max( 1, Height / 2 ));
		}
		return this;
	}

	/// <summary>The same as <see cref="Limited"/>, without changing this one.</summary>
	public RageTexture Sized() => most <= 0 || Math.Max( Width, Height ) <= most ? this
		: new RageTexture { Name = Name, Width = Width, Height = Height, Mips = Mips, Format = Format, Pointer = Pointer, Size = Size }.Limited();

	/// <summary>Takes a copy of its pixels, in a borrowed block that whoever is done with it gives back with <see cref="Drop"/>.</summary>
	public RageTexture Lend( ReadOnlySpan<byte> pixels )
	{
		(Data, Size, Lent) = (Io.RagePool.Rent( pixels.Length ), pixels.Length, true);
		pixels.CopyTo( Data );
		return this;
	}

	/// <summary>Lets go of its pixels. Nothing may be looking at them any more.</summary>
	public void Drop()
	{
		if ( Borrowed || Lent ) Io.RagePool.Return( Data );
		(Data, Lent) = (null, false);
	}

	/// <summary>A copy of this that's ready for the graphics card, in a borrowed block.</summary>
	/// <param name="pixels">Its pixels as the game keeps them.</param>
	public RageTexture Borrow( ReadOnlySpan<byte> pixels )
	{
		var result = new RageTexture { Name = Name, Width = Width, Height = Height, Mips = Mips, Format = Format, Size = pixels.Length, Data = Io.RagePool.Rent( pixels.Length ), Borrowed = true };
		// Has to be asked while they're still in the usual order
		result.clear = LooksClear( pixels );
		SmallestFirst( pixels, result.Data );
		return result;
	}

	bool LooksClear( ReadOnlySpan<byte> data )
	{
		if ( Format is not (RageTextureFormat.Dxt3 or RageTextureFormat.Dxt5) ) return false;
		int clear = 0, blocks = Math.Min( data.Length, MipBytes( Format, Width, Height ) ) / 16;
		// DXT5 blocks start with their two extremes, DXT3's with the pixels
		for ( var i = 0; i < blocks; i++ ) if ( data[i * 16] < 16 && data[i * 16 + 1] < 16 ) clear++;
		return clear > blocks / 4;
	}

	/// <summary>The smaller copies it comes with, without the big ones, for something that's only ever seen small.</summary>
	/// <param name="most">Pixels across at most.</param>
	public RageTexture Shrunk( int most )
	{
		int skip = 0, from = 0;
		if ( Data is not null && !Borrowed )
			while ( skip < Mips - 1 && Math.Max( Width, Height ) >> skip > most ) { from += MipBytes( Format, Math.Max( 1, Width >> skip ), Math.Max( 1, Height >> skip ) ); skip++; }
		return skip == 0 ? this : new RageTexture { Name = Name, Width = Math.Max( 1, Width >> skip ), Height = Math.Max( 1, Height >> skip ), Mips = Mips - skip, Format = Format, Data = Pixels[from..].ToArray(), clear = MostlyClear() };
	}

	/// <summary>
	/// The pixels with the smallest copy first, which is how s&amp;box wants them. The games keep the full size one first, and
	/// passed on like that everything is drawn from the wrong part of its texture.
	/// </summary>
	/// <param name="extra">A block to give back once they're no longer needed, or null.</param>
	public byte[] SmallestFirst( out byte[] extra )
	{
		extra = null;
		if ( Mips <= 1 || Data is null || Borrowed ) return Data;
		extra = Io.RagePool.Rent( Pixels.Length );
		SmallestFirst( Pixels, extra );
		return extra;
	}

	void SmallestFirst( ReadOnlySpan<byte> data, Span<byte> result )
	{
		int from = 0, to = data.Length;
		for ( var mip = 0; mip < Mips; mip++ )
		{
			var size = MipBytes( Format, Math.Max( 1, Width >> mip ), Math.Max( 1, Height >> mip ) );
			to -= size;
			data.Slice( from, size ).CopyTo( result[to..] );
			from += size;
		}
	}

	public static int MipBytes( RageTextureFormat format, int width, int height ) => format switch
	{
		RageTextureFormat.Dxt1 or RageTextureFormat.Bc4 => Math.Max( 1, (width + 3) / 4 ) * Math.Max( 1, (height + 3) / 4 ) * 8,
		RageTextureFormat.Dxt3 or RageTextureFormat.Dxt5 or RageTextureFormat.Bc5 or RageTextureFormat.Bc7 => Math.Max( 1, (width + 3) / 4 ) * Math.Max( 1, (height + 3) / 4 ) * 16,
		RageTextureFormat.Bgra8 or RageTextureFormat.Rgba8 => width * height * 4,
		_ => width * height
	};
}
