using OpenDreamShared.Rendering;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace OpenDreamRuntime.Rendering;

/// <summary>
/// Puts players' views on their client.eye, which any number of them can share. RobustToolbox attaches only one player to
/// an entity, so the others are attached to an entity of their own inside of it, see <see cref="DreamSharedEyeComponent"/>.
/// </summary>
public sealed partial class ServerClientEyeSystem : EntitySystem {
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private TransformSystem _transform = default!;

    private readonly Dictionary<ICommonSession, EntityUid> _sharedEyes = new();

    public override void Initialize() {
        _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown() {
        _playerManager.PlayerStatusChanged -= OnPlayerStatusChanged;
    }

    public void SetEye(ICommonSession session, EntityUid? eye) {
        if (eye is { } target && TryComp<ActorComponent>(target, out var actor) && actor.PlayerSession != session) {
            if (TerminatingOrDeleted(target))
                return;

            if (!_sharedEyes.TryGetValue(session, out var sharedEye) || TerminatingOrDeleted(sharedEye)) {
                sharedEye = Spawn();
                AddComp<DreamSharedEyeComponent>(sharedEye);
                _sharedEyes[session] = sharedEye;
            }

            _transform.SetCoordinates(sharedEye, new EntityCoordinates(target, Vector2.Zero));
            _playerManager.SetAttachedEntity(session, sharedEye);
            return;
        }

        _playerManager.SetAttachedEntity(session, eye);

        // Kept for the next time. A client told that it's deleted would detach from it before attaching to the new eye, and
        // let go of the keys being held.
        if (_sharedEyes.TryGetValue(session, out var unusedEye) && !TerminatingOrDeleted(unusedEye))
            _transform.DetachEntity(unusedEye, Transform(unusedEye));
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs e) {
        if (e.NewStatus == SessionStatus.Disconnected && _sharedEyes.Remove(e.Session, out var sharedEye))
            Del(sharedEye);
    }
}
