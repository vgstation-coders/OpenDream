using System.Diagnostics.CodeAnalysis;
using JetBrains.Annotations;

namespace OpenDreamClient.Rendering.Particles;

/// <summary>
///     System for creating and managing particle effects.
/// </summary>
[PublicAPI]
public sealed class ParticlesManager {
    private readonly Dictionary<EntityUid, ParticleSystem> _particleSystems = new();

    public void AddParticleSystem(EntityUid entity, ParticleSystem system) {
        _particleSystems.Add(entity, system);
    }

    public void DestroyParticleSystem(EntityUid entity) {
        _particleSystems.Remove(entity);
    }

    public bool TryGetParticleSystem(EntityUid entity, [NotNullWhen(true)] out ParticleSystem? system) {
        return _particleSystems.TryGetValue(entity, out system);
    }
}
