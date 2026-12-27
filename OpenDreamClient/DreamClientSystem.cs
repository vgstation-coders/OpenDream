using OpenDreamClient.Interface;
using Robust.Client.GameObjects;
using Robust.Client.Placement;
using Robust.Client.Player;
using Robust.Shared.Player;

namespace OpenDreamClient;

internal sealed partial class DreamClientSystem : EntitySystem {
    [Dependency] private IDreamInterfaceManager _interfaceManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;

    public override void Initialize() {
        // These systems activate the attached entity's input context, PlacementSystem as soon as the last one detaches
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(OnPlayerDetached, before: [typeof(PlacementSystem)]);
        SubscribeLocalEvent<LocalPlayerAttachedEvent>(OnPlayerAttached, before: [typeof(InputSystem)]);
    }

    private void OnPlayerDetached(LocalPlayerDetachedEvent e) {
        // It's the next entity by now
        if (_playerManager.LocalEntity is { } entity && Exists(entity))
            SetInputContext(entity);
    }

    private void OnPlayerAttached(LocalPlayerAttachedEvent e) {
        SetInputContext(e.Entity);
    }

    /// <summary>
    /// Have the macro set's input context active while the player is attached to this entity, rather than "common".
    /// It can't be set afterwards: "common" releases the macros of the keys being held, which stopped a player on every
    /// change of client.eye, such as at each pipe they crawled through.
    /// </summary>
    private void SetInputContext(EntityUid entity) {
        EnsureComp<InputComponent>(entity).ContextName = InterfaceMacroSet.GetContextName(_interfaceManager.DefaultWindow?.Macro);
    }
}
