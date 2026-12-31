namespace RageMounts.Gameplay;

// s&box takes in a mount's types in rounds, by how many classes each of them comes from. A round with eight or more waits for
// other threads, and in versions from before 17 December 2026 another mount can start in the middle of that. Then this one is
// thrown out until the next start, with "Couldn't add the types of mount assembly package.local.rage". So no round may have more
// than seven. These have nothing in them, and only spread the components, systems, mounts and loaders over more rounds.

/// <summary>Its own components are in the third round.</summary>
public abstract class Rung1 : Component;
/// <summary>Only leads to the next one.</summary>
public abstract class Rung2 : Rung1;
/// <summary>Only leads to the next one.</summary>
public abstract class Rung3 : Rung2;
/// <summary>Its own components are in the sixth round.</summary>
public abstract class Rung4 : Rung3;
/// <summary>Its own components are in the seventh round.</summary>
public abstract class Rung5 : Rung4;
/// <summary>Its own components are in the eighth round.</summary>
public abstract class Rung6 : Rung5;
/// <summary>Its own components are in the ninth round.</summary>
public abstract class Rung7 : Rung6;
