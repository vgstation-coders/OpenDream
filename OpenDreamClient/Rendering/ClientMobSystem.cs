using OpenDreamShared.Rendering;
using Robust.Client.Player;
using Robust.Shared.Map.Components;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Knows which mob is ours, and what our client.eye is. As in BYOND we see with that mob's sight, see_invisible and
/// see_in_dark wherever client.eye is: it can be on another mob (an AI's eye), or on something without any sight of its
/// own (a pipe our mob crawls through).
/// </summary>
public sealed partial class ClientMobSystem : EntitySystem {
    [Dependency] private IPlayerManager _playerManager = default!;

    private NetEntity _mob;

    /// <summary>
    /// Our mob, or our eye if we have no mob. A replay's camera is both.
    /// </summary>
    public EntityUid? Mob => TryGetEntity(_mob, out var mob) ? mob : Eye;

    /// <summary>
    /// Our client.eye, or an entity without an icon where it is if it's a turf
    /// </summary>
    public EntityUid? Eye => GetEye(_playerManager.LocalEntity);

    /// <summary>
    /// The client.eye of a player, or an entity without an icon where it is if it's a turf
    /// </summary>
    /// <param name="attached">The entity they're attached to</param>
    public EntityUid? GetEye(EntityUid? attached) {
        if (!HasComp<DreamEyeComponent>(attached))
            return attached;

        var parent = Transform(attached.Value).ParentUid;
        return HasComp<MapGridComponent>(parent) ? attached : parent;
    }

    public override void Initialize() {
        SubscribeNetworkEvent<ClientMobEvent>(OnClientMob);
    }

    public override void Shutdown() {
        _mob = NetEntity.Invalid;
    }

    private void OnClientMob(ClientMobEvent e) {
        _mob = e.Mob;
    }
}
