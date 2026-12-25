using OpenDreamClient.Interface;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.Timing;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Knows our client.color, and plays its animations
/// </summary>
internal sealed partial class ClientColorSystem : EntitySystem {
    [Dependency] private ClientAppearanceSystem _appearanceSystem = default!;
    [Dependency] private DMISpriteSystem _spriteSystem = default!;
    [Dependency] private IDreamInterfaceManager _interfaceManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IClyde _clyde = default!;

    private DreamIcon? _icon;
    private AnimateCall _lastAnimateCall;

    /// <summary>
    /// An appearance with the color as it is now, or null if it was never set. It's a new one while the color is animated.
    /// </summary>
    public ImmutableAppearance? Color => _icon?.Appearance;

    public override void Initialize() {
        SubscribeNetworkEvent<ClientColorEvent>(SetColor);
    }

    public override void Shutdown() {
        Reset();
    }

    public void SetColor(ClientColorEvent e) {
        _icon ??= new(_spriteSystem.RenderTargetPool, _interfaceManager, _gameTiming, _clyde, _appearanceSystem);
        _icon.SetAppearance(e.Appearance);

        foreach (var call in e.Animations) {
            if (call.Number <= _lastAnimateCall.Number)
                continue;

            _lastAnimateCall = call;
            _icon.Animate(call);
        }
    }

    public void Reset() {
        _icon?.Dispose();
        _icon = null;
        _lastAnimateCall = default;
    }
}
