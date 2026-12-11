using OpenDreamRuntime.Map;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Rendering;
using Robust.Server.GameObjects;

namespace OpenDreamRuntime.Rendering;

/// <summary>
/// Keeps the lights DM code makes with opendream_light() on the entities they shine from, and works out how bright they make
/// each tile for DM code (opendream_lumcount())
/// </summary>
public sealed partial class ServerDreamLightsSystem : EntitySystem {
    [Dependency] private IDreamMapManager _mapManager = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private TransformSystem _transform = default!;

    /// <summary>
    /// The entity each light is on and what it looks like. A light's number is its index plus one.
    /// </summary>
    private readonly List<(EntityUid Holder, DreamLight Light)> _lights = new();

    private readonly Stack<int> _freeNumbers = new();
    private readonly Dictionary<EntityUid, List<int>> _lightsOn = new();

    /// <summary>
    /// Turfs aren't entities, so those with lights on them get one
    /// </summary>
    private readonly Dictionary<DreamObjectTurf, EntityUid> _turfEntities = new();

    private readonly Dictionary<EntityUid, DreamObjectTurf> _entityTurfs = new();

    public override void Initialize() {
        SubscribeLocalEvent<DreamLightsComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<DreamLightsComponent, MetaFlagRemoveAttemptEvent>(OnFlagRemoveAttempt);
        InitializeField();
    }

    public override void Shutdown() {
        base.Shutdown();
        ShutdownField();
    }

    /// <summary>
    /// Makes a light, or changes or moves one
    /// </summary>
    /// <param name="number">The light to change, or 0 for a new one</param>
    /// <param name="holder">What the light shines from</param>
    /// <param name="light">What the light looks like</param>
    /// <returns>The light's number, or 0 if it can't shine from there</returns>
    public int SetLight(int number, DreamObjectAtom holder, DreamLight light) {
        if (GetEntity(holder) is not { } entity) {
            RemoveLight(number);
            return 0;
        }

        if (!IsLight(number)) {
            if (!_freeNumbers.TryPop(out number)) {
                _lights.Add(default);
                number = _lights.Count;
            }
        } else {
            var old = _lights[number - 1];
            if (old.Holder == entity && old.Light == light)
                return number;

            if (old.Holder != entity)
                TakeOff(number, old.Holder);
        }

        _lights[number - 1] = (entity, light);
        if (!_lightsOn.TryGetValue(entity, out var numbers))
            _lightsOn.Add(entity, numbers = new());
        if (!numbers.Contains(number))
            numbers.Add(number);

        UpdateComponent(entity, numbers);
        if (_fields.Count > 0)
            Place(number);

        return number;
    }

    public void RemoveLight(int number) {
        if (!IsLight(number))
            return;

        Unplace(number);
        TakeOff(number, _lights[number - 1].Holder);
        _lights[number - 1] = default;
        _freeNumbers.Push(number);
    }

    private bool IsLight(int number) {
        return number > 0 && number <= _lights.Count && _lights[number - 1].Holder.IsValid();
    }

    private EntityUid? GetEntity(DreamObjectAtom holder) {
        switch (holder) {
            case DreamObjectMovable movable:
                return movable.Entity;
            case DreamObjectTurf turf:
                if (_turfEntities.TryGetValue(turf, out var entity))
                    return entity;

                entity = Spawn();
                _transform.SetParent(entity, _mapManager.GetZLevelEntity(turf.Z));
                _transform.SetWorldPosition(entity, new Vector2(turf.X, turf.Y)); // Where a movable on the turf is
                _turfEntities.Add(turf, entity);
                _entityTurfs.Add(entity, turf);
                return entity;
            default: // An area
                return null;
        }
    }

    private void TakeOff(int number, EntityUid holder) {
        if (!_lightsOn.TryGetValue(holder, out var numbers)) // What it was on has been deleted
            return;

        numbers.Remove(number);
        if (numbers.Count > 0)
            UpdateComponent(holder, numbers);
        else if (_entityTurfs.ContainsKey(holder))
            Del(holder);
        else
            RemComp<DreamLightsComponent>(holder);
    }

    private void UpdateComponent(EntityUid uid, List<int> numbers) {
        var lights = new DreamLight[numbers.Count];
        for (var i = 0; i < lights.Length; i++)
            lights[i] = _lights[numbers[i] - 1].Light;

        var component = EnsureComp<DreamLightsComponent>(uid);
        component.Lights = lights;
        Dirty(uid, component);

        // Sent to clients from further away than other things are, as a light shines into view from outside it
        _metaData.AddFlag(uid, MetaDataFlags.PvsPriority);
    }

    private void OnShutdown(Entity<DreamLightsComponent> ent, ref ComponentShutdown args) {
        if (_lightsOn.Remove(ent, out var numbers)) {
            foreach (var number in numbers)
                Unplace(number);
        }

        if (_entityTurfs.Remove(ent, out var turf))
            _turfEntities.Remove(turf);

        _metaData.RemoveFlag(ent, MetaDataFlags.PvsPriority);
    }

    private void OnFlagRemoveAttempt(Entity<DreamLightsComponent> ent, ref MetaFlagRemoveAttemptEvent args) {
        if (ent.Comp.LifeStage <= ComponentLifeStage.Running)
            args.ToRemove &= ~MetaDataFlags.PvsPriority;
    }
}
