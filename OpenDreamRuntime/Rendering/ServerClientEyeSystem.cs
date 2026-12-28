using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Rendering;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace OpenDreamRuntime.Rendering;

/// <summary>
/// Puts players' views on their client.eye, which any number of them can share. RobustToolbox attaches only one player to
/// an entity, so the others are attached to an entity of their own inside of it. So is everyone whose client.eye is a turf,
/// as turfs aren't entities. See <see cref="DreamEyeComponent"/>.
/// </summary>
public sealed partial class ServerClientEyeSystem : EntitySystem {
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private TransformSystem _transform = default!;
    [Dependency] private IDreamMapManager _dreamMapManager = default!;

    private readonly Dictionary<ICommonSession, EntityUid> _ownEyes = new();

    public override void Initialize() {
        _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown() {
        _playerManager.PlayerStatusChanged -= OnPlayerStatusChanged;
    }

    public void SetEye(ICommonSession session, DreamObjectAtom? eye) {
        if (eye is DreamObjectTurf turf)
            AttachToOwnEye(session, new EntityCoordinates(_dreamMapManager.GetZLevelEntity(turf.Z), new Vector2(turf.X, turf.Y)));
        else
            SetEye(session, (eye as DreamObjectMovable)?.Entity);
    }

    private void SetEye(ICommonSession session, EntityUid? eye) {
        if (eye is { } target && TryComp<ActorComponent>(target, out var actor) && actor.PlayerSession != session) {
            if (TerminatingOrDeleted(target))
                return;

            AttachToOwnEye(session, new EntityCoordinates(target, Vector2.Zero));
            return;
        }

        _playerManager.SetAttachedEntity(session, eye);

        // Kept for the next time. A client told that it's deleted would detach from it before attaching to the new eye, and
        // let go of the keys being held.
        if (_ownEyes.TryGetValue(session, out var unusedEye) && !TerminatingOrDeleted(unusedEye))
            _transform.DetachEntity(unusedEye, Transform(unusedEye));
    }

    private void AttachToOwnEye(ICommonSession session, EntityCoordinates coordinates) {
        if (!_ownEyes.TryGetValue(session, out var ownEye) || TerminatingOrDeleted(ownEye)) {
            ownEye = Spawn();
            AddComp<DreamEyeComponent>(ownEye);
            _ownEyes[session] = ownEye;
        }

        _transform.SetCoordinates(ownEye, coordinates);
        _playerManager.SetAttachedEntity(session, ownEye);
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs e) {
        if (e.NewStatus == SessionStatus.Disconnected && _ownEyes.Remove(e.Session, out var ownEye))
            Del(ownEye);
    }
}
