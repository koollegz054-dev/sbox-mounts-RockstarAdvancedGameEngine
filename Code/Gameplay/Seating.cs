using RageMounts.Core.Animation;

namespace RageMounts.Gameplay;

/// <summary>How somebody sits in or on something.</summary>
/// <param name="Place">What the animation is in relation to, in the world.</param>
/// <param name="Hips">Where their hips go in that, or null if the animation puts them there itself.</param>
internal readonly record struct Sitting( Transform Place, Vector3? Hips, IReadOnlyList<Layer> Layers );

/// <summary>One step of getting in or out of something.</summary>
/// <param name="Hips">Where the seat is on it, or null if the animation is made to go with it as it is, as on a horse.</param>
/// <param name="Before">For what's done outside, the animation of getting in or out that it goes before or after.</param>
/// <param name="During">Called with how far along it is, from 0 to 1, to open doors and the like.</param>
internal sealed record Act( RageClip Clip, Vector3? Hips, RageClip Before, Action<float> During )
{
	/// <summary>They're in their seat already.</summary>
	public bool Seated { get; init; }
	/// <summary>They start in the seat rather than ending in it.</summary>
	public bool Leaving { get; init; }
	/// <summary>It comes after <see cref="Before"/>, not before it.</summary>
	public bool After { get; init; }
}

/// <summary>Something with seats, that knows how its game's people sit in them.</summary>
internal interface ISeating
{
	/// <summary>How whoever is in a seat looks right now, or null if there's no telling.</summary>
	Sitting? Look( BaseChair chair );
	/// <summary>How they get in or out, one after the other. Nothing if they're just there.</summary>
	IReadOnlyList<Act> GetIn( BaseChair chair );
	IReadOnlyList<Act> GetOut( BaseChair chair );
	/// <summary>What the seat goes along with.</summary>
	GameObject Carrier { get; }
	/// <summary>The view from it, for whoever can use a weapon there. Null if that isn't possible, as in a car with its windows shut.</summary>
	ChaseCamera Open { get; }
	/// <summary>Whether someone is still getting in, so it shouldn't set off.</summary>
	bool Waiting { get; set; }
	/// <summary>Lets go of whoever is in a seat because they've died, if there's nothing around it to hold them in.</summary>
	bool Drop( BaseChair chair );
}
