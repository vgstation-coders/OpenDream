using System;
using System.Numerics;
using Robust.Shared.Analyzers;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;
using Robust.Shared.ViewVariables;

namespace OpenDreamShared.Rendering;

/// <summary>
/// The lights shining from a movable, or from the turf this entity stands in for, which clients draw themselves
/// (opendream.lights). Set by DM code with opendream_light().
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DreamLightsComponent : Component {
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField] public DreamLight[] Lights = [];
}

/// <param name="Range">How far the light reaches, in tiles</param>
/// <param name="Color">The light's color times its power, as DM colors are: not linear, with 1 for white at full brightness</param>
/// <param name="Offset">Where the light is from the middle of the tile of what it shines from, in tiles</param>
[Serializable, NetSerializable]
public readonly record struct DreamLight(float Range, Vector3 Color, Vector2 Offset);
