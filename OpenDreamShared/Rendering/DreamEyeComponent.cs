using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;

namespace OpenDreamShared.Rendering;

/// <summary>
/// Marks an entity that a player is attached to in place of their client.eye, because another player already is on that or
/// because it's a turf, which has no entity. It's inside of the client.eye, or where the turf is.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DreamEyeComponent : Component;
