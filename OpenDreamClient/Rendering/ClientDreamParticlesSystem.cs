using JetBrains.Annotations;
using OpenDreamClient.Resources;
using OpenDreamShared.Rendering;
using OpenDreamClient.Rendering.Particles;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace OpenDreamClient.Rendering;

[UsedImplicitly]
public sealed partial class ClientDreamParticlesSystem : SharedDreamParticlesSystem {
    [Dependency] private ParticlesManager _particlesManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IDreamResourceManager _resourceManager = default!;
    [Dependency] private IRobustRandom _random = default!;

    public override void Initialize() {
        base.Initialize();
        SubscribeLocalEvent<DreamParticlesComponent, AfterAutoHandleStateEvent>(OnDreamParticlesComponentChange);
        SubscribeLocalEvent<DreamParticlesComponent, ComponentRemove>(HandleComponentRemove);
    }

    private void OnDreamParticlesComponentChange(EntityUid uid, DreamParticlesComponent component, ref AfterAutoHandleStateEvent args) {
        if (!_particlesManager.TryGetParticleSystem(uid, out var system)) {
            system = new(_resourceManager, _random, _gameTiming.RealTime);
            _particlesManager.AddParticleSystem(uid, system);
        }

        system.SetData(component.Data);
    }

    private void HandleComponentRemove(EntityUid uid, DreamParticlesComponent component, ref ComponentRemove args) {
        _particlesManager.DestroyParticleSystem(uid);
    }
}
