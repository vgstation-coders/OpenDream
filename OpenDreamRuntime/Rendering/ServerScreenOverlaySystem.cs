using OpenDreamRuntime.Objects.Types;
using OpenDreamRuntime.Replays;
using OpenDreamShared.Rendering;
using Robust.Server.GameStates;

namespace OpenDreamRuntime.Rendering;

public sealed partial class ServerScreenOverlaySystem : SharedScreenOverlaySystem {
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private PvsOverrideSystem _pvsOverride = default!;
    [Dependency] private ServerAppearanceSystem _appearanceSystem = default!;
    [Dependency] private DreamReplayRecorder _replayRecorder = default!;

    public void AddScreenObject(DreamConnection connection, DreamObjectMovable screenObject) {
        if (connection.Session is null)
            return;

        _pvsOverride.AddForceSend(screenObject.Entity, connection.Session);
        _appearanceSystem.AddOverrideViewer(screenObject.Entity, connection.Session);

        NetEntity ent = _entityManager.GetNetEntity(screenObject.Entity);
        var ev = new AddScreenObjectEvent(ent);
        _replayRecorder.RecordClientEvent(connection.Session, ev);
        RaiseNetworkEvent(ev, connection.Session.Channel);
    }

    public void RemoveScreenObject(DreamConnection connection, DreamObjectMovable screenObject) {
        if (connection.Session is null)
            return;

        _pvsOverride.RemoveForceSend(screenObject.Entity, connection.Session);
        _appearanceSystem.RemoveOverrideViewer(screenObject.Entity, connection.Session);

        NetEntity ent = _entityManager.GetNetEntity(screenObject.Entity);
        var ev = new RemoveScreenObjectEvent(ent);
        _replayRecorder.RecordClientEvent(connection.Session, ev);
        RaiseNetworkEvent(ev, connection.Session.Channel);
    }

    /// <summary>
    /// The event that adds something in client.screen, for a replay recording that starts after it was added
    /// </summary>
    public AddScreenObjectEvent? MakeAddEvent(DreamValue screenValue) {
        if (!screenValue.TryGetValueAsDreamObject<DreamObjectMovable>(out var screenObject))
            return null;

        return new AddScreenObjectEvent(_entityManager.GetNetEntity(screenObject.Entity));
    }
}
