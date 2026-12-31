namespace RageMounts.Mounting;

// Why these are here is in Gameplay/Rungs.cs.

/// <summary>What loads something is in the fourth round.</summary>
internal abstract class LoaderRung1 : ResourceLoader<RageGameMount>;
/// <summary>Or in the fifth.</summary>
internal abstract class LoaderRung2 : LoaderRung1;
/// <summary>Or in the sixth.</summary>
internal abstract class LoaderRung3 : LoaderRung2;
/// <summary>Half of the games are in the round after the others.</summary>
public abstract class MountRung : RageGameMount;
