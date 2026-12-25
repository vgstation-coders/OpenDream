using System;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace OpenDreamShared.Rendering;

/// <summary>
/// Tells a client its client.color, with all of what animate() is still doing to it
/// </summary>
/// <param name="appearance">The ID of an appearance that has the color and its alpha</param>
/// <param name="animations">The animate() calls of the color, oldest first. Ones that were sent before are the same as then.</param>
[Serializable, NetSerializable]
public sealed class ClientColorEvent(uint appearance, AnimateCall[] animations) : EntityEventArgs {
    public readonly uint Appearance = appearance;
    public readonly AnimateCall[] Animations = animations;
}
