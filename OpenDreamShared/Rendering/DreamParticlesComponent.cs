using System;
using System.Numerics;
using OpenDreamShared.Dream;
using Robust.Shared.Analyzers;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;
using Robust.Shared.ViewVariables;

namespace OpenDreamShared.Rendering;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class DreamParticlesComponent : Component {
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField] public ParticleData Data;

    /// <summary>
    /// The vars of a /particles. All of its times are in ticks of 0.1 seconds, whatever world.tick_lag is, and its distances in pixels.
    /// </summary>
    [Serializable, NetSerializable]
    public sealed class ParticleData {
        [ViewVariables(VVAccess.ReadWrite)] public int Width;
        [ViewVariables(VVAccess.ReadWrite)] public int Height;
        [ViewVariables(VVAccess.ReadWrite)] public int Count;
        [ViewVariables(VVAccess.ReadWrite)] public float Spawning;
        [ViewVariables(VVAccess.ReadWrite)] public Vector3 Bound1 = new(-1000);
        [ViewVariables(VVAccess.ReadWrite)] public Vector3 Bound2 = new(1000);
        [ViewVariables(VVAccess.ReadWrite)] public Vector3 Gravity;
        [ViewVariables(VVAccess.ReadWrite)] public Matrix3x2 Transform = Matrix3x2.Identity;

        /// <summary>The colors that a number for a color stands for, from the lowest position up, or empty for black to white</summary>
        [ViewVariables(VVAccess.ReadWrite)] public ParticleGradientColor[] Gradient = [];

        /// <summary>Whether the gradient starts again past its last color</summary>
        [ViewVariables(VVAccess.ReadWrite)] public bool GradientLoops;

        /// <summary>What a particle can look like. If empty, they're dots of a single pixel.</summary>
        [ViewVariables(VVAccess.ReadWrite)] public ParticleIcon[] Icons = [];

        // What each particle picks once, as it spawns
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorNum? Lifespan; // Null if they stay
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorNum? FadeIn;
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorNum? FadeOut;
        [ViewVariables(VVAccess.ReadWrite)] public GeneratorColor? Color; // Null if it's not set, or a number
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorNum? ColorNumber; // Where in the gradient it is
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorNum? ColorChange; // Added to that number each tick
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorVector? SpawnPosition;
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorVector? SpawnVelocity; // Each tick
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorVector? Friction; // The part of its speed it loses each tick
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorVector? Scale;
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorVector? Growth; // Added to the scale each tick
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorNum? Rotation; // Clockwise, in degrees
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorNum? Spin; // Added to the rotation each tick

        /// <summary>Added to a particle's acceleration all the time, so picked over and over</summary>
        [ViewVariables(VVAccess.ReadWrite)] public IGeneratorVector? Drift;
    }

    /// <param name="Icon">The resource ID of the icon</param>
    /// <param name="IconState">The state of that icon</param>
    /// <param name="Weight">How often it's picked, compared to the others</param>
    [Serializable, NetSerializable]
    public record struct ParticleIcon(int Icon, string IconState, float Weight);

    [Serializable, NetSerializable]
    public record struct ParticleGradientColor(float Position, Color Color);
}
