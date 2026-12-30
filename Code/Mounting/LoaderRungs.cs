namespace RageMounts.Mounting;

// Why these are here is in Gameplay/Rungs.cs.

/// <summary>What loads something is in the fourth round.</summary>
internal abstract class LoaderRung1 : ResourceLoader<RageGameMount>;
/// <summary>Or in the fifth.</summary>
internal abstract class LoaderRung2 : LoaderRung1;
