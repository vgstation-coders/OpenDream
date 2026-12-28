using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;

namespace OpenDreamShared.Rendering;

/// <summary>
/// Marks an entity that a player is attached to in place of their client.eye, because another player already is on that.
/// It's always inside of the client.eye, at the same position.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DreamSharedEyeComponent : Component;
