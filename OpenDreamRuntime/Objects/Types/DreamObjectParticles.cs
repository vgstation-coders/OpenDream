using System.Linq;
using OpenDreamRuntime.Procs.Native;
using OpenDreamRuntime.Replays;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;

namespace OpenDreamRuntime.Objects.Types;

public sealed class DreamObjectParticles : DreamObject {
    private DreamParticlesComponent.ParticleData _particlesData;
    private List<(int Id, float Weight)> _icons = new();
    private List<(string State, float Weight)> _iconStates = new();
    private Dictionary<DreamObjectMovable, DreamParticlesComponent> _owners;

    public DreamObjectParticles(DreamObjectDefinition objectDefinition) : base(objectDefinition) {
        _owners = [];
        _particlesData = new();

        //populate component with settings from type
        foreach (KeyValuePair<string,DreamValue> kv in ObjectDefinition.Variables) {
            if (kv.Key is not ("parent_type" or "type" or "vars"))
                SetVar(kv.Key, kv.Value);
        }
    }

    protected override void HandleDeletion() {
        foreach(var owner in new List<DreamObjectMovable>(_owners.Keys)) {
            if(owner.Particles != this)
                // This should never happen, but leaving things in an invalid state would be even worse
                RemoveOwner(owner);
            else
                owner.Particles = null; // calls RemoveOwner
        }

        _icons = null!;
        _iconStates = null!;
        _particlesData = null!;
        _owners = null!;

        base.HandleDeletion();
    }

    public void AddOwner(DreamObjectMovable movable) {
        if(Deleting || Deleted)
            throw new InvalidOperationException($"{movable} tried to add new owner to deleted particles");
        if(movable.Deleting || movable.Deleted)
            throw new InvalidOperationException($"deleted movable tried to own particles {this}");
        if(_owners.ContainsKey(movable))
            throw new ArgumentException($"{movable} tried to own {this} while already owning");

        DreamParticlesComponent component = new() { Data = _particlesData };
        EntityManager.AddComponent(movable.Entity, component);
        _owners.Add(movable, component);
        AddIconsToReplay();
    }

    public void RemoveOwner(DreamObjectMovable movable) {
        if(!_owners.TryGetValue(movable, out var component)) {
            throw new ArgumentException($"{movable} tried to remove {this} but doesn't own it");
        }

        EntityManager.RemoveComponent(movable.Entity, component);
        component.Data = null!;
        _owners.Remove(movable);
    }

    private void MarkDirty() {
        foreach(var (movable, component) in _owners) {
            EntityManager.Dirty(movable.Entity, component);
        }
    }

    /// <summary>
    /// Reads a number or generator
    /// </summary>
    /// <returns>Null if it's neither, such as null</returns>
    private static IGeneratorNum? ReadNumber(DreamValue value) {
        if (value.TryGetValueAsDreamObject<DreamObjectGenerator>(out var generator))
            return generator.RequireType<IGeneratorNum>();

        return value.TryGetValueAsFloat(out var number) ? new GeneratorNum(number) : null;
    }

    /// <summary>
    /// Reads a list or vector, a number that's used for every direction, or a generator
    /// </summary>
    /// <returns>Null if it's none of those, such as null</returns>
    private static IGeneratorVector? ReadVector(DreamValue value) {
        if (value.TryGetValueAsDreamObject<DreamObjectGenerator>(out var generator))
            return generator.RequireType<IGeneratorVector>();

        return ReadConstantVector(value) is { } vector ? new GeneratorVector3(vector) : null;
    }

    /// <summary>
    /// Reads a list, vector or number for something that can't be a generator, as it's for all of the particles
    /// </summary>
    private static Vector3? ReadConstantVector(DreamValue value) {
        if (value.TryGetValueAsFloat(out var number))
            return new(number);
        if (value.TryGetValueAsDreamObject<DreamObjectVector>(out var vector))
            return vector.AsVector3;
        if (!value.TryGetValueAsDreamList(out var list) || list.GetLength() < 2)
            return null;

        using var x = list.GetElement(new(1));
        using var y = list.GetElement(new(2));
        using var z = list.GetLength() >= 3 ? list.GetElement(new(3)) : DreamValue.Null;
        return new(x.UnsafeGetValueAsFloat(), y.UnsafeGetValueAsFloat(), z.UnsafeGetValueAsFloat());
    }

    private void SetColor(DreamValue value) {
        _particlesData.Color = null;
        _particlesData.ColorNumber = null;

        if (value.TryGetValueAsString(out var text)) {
            if (ColorHelpers.TryParseColor(text, out var color))
                _particlesData.Color = new(color);
        } else if (value.TryGetValueAsDreamObject<DreamObjectGenerator>(out var generator)) {
            if (generator.Generator is GeneratorColor colorGenerator)
                _particlesData.Color = colorGenerator;
            else
                _particlesData.ColorNumber = generator.RequireType<IGeneratorNum>();
        } else if (value.TryGetValueAsFloat(out var number)) {
            _particlesData.ColorNumber = new GeneratorNum(number);
        } else if (value.TryGetValueAsDreamList(out var list) && DreamProcNativeHelpers.TryParseColorMatrix(list, out var matrix)) {
            // BYOND only takes the alpha from a color matrix
            _particlesData.Color = new(Color.White.WithAlpha(matrix.c44));
        }
    }

    private void SetGradient(DreamValue value) {
        _particlesData.Gradient = [];
        _particlesData.GradientLoops = false;
        if (!value.TryGetValueAsDreamList(out var list))
            return;

        var colors = new List<(float? Position, Color Color)>();
        float? position = null;
        foreach (var item in list.Enumerate()) {
            if (item.TryGetValueAsFloat(out var number)) {
                position = number;
            } else if (item.TryGetValueAsString(out var text)) {
                if (text == "loop") {
                    _particlesData.GradientLoops = true;
                } else if (text != "space" && ColorHelpers.TryParseColor(text, out var color)) { // TODO: Color spaces other than RGB
                    colors.Add((position, color));
                    position = null;
                }
            }
        }

        // Without positions, they're spread evenly from 0 to 1
        var gradient = new DreamParticlesComponent.ParticleGradientColor[colors.Count];
        for (var i = 0; i < colors.Count; i++)
            gradient[i] = new(colors[i].Position ?? (colors.Count > 1 ? i / (colors.Count - 1f) : 0f), colors[i].Color);
        _particlesData.Gradient = gradient;
    }

    /// <summary>
    /// Reads a value, or a list of values that can have weights
    /// </summary>
    private static IEnumerable<(DreamValue Value, float Weight)> ReadWeighted(DreamValue value) {
        if (!value.TryGetValueAsDreamList(out var list)) {
            yield return (value, 1f);
            yield break;
        }

        foreach (var (item, weight) in list.EnumerateLoosePairs())
            yield return (item, weight.TryGetValueAsFloat(out var number) ? number : 1f);
    }

    private void UpdateIcons() {
        if (_iconStates.Count == 0) { // The icon's default state
            _particlesData.Icons = _icons.Select(icon => new DreamParticlesComponent.ParticleIcon(icon.Id, string.Empty, icon.Weight)).ToArray();
            return;
        }

        var icons = new List<DreamParticlesComponent.ParticleIcon>(_icons.Count * _iconStates.Count);
        foreach (var (icon, iconWeight) in _icons) {
            foreach (var (iconState, stateWeight) in _iconStates)
                icons.Add(new(icon, iconState, iconWeight * stateWeight));
        }

        _particlesData.Icons = icons.ToArray();
    }

    /// <summary>
    /// Particles have no appearances, which is how a replay gets the icons of other things
    /// </summary>
    private void AddIconsToReplay() {
        if (_owners.Count > 0)
            IoCManager.Resolve<DreamReplayRecorder>().AddParticleResources(_particlesData);
    }

    protected override void SetVar(string varName, DreamValue value) {
        //good news, these only update on assignment, so we don't need to track the generator, list, or matrix objects
        switch (varName) {
            case "width": //num
                _particlesData.Width = (int)value.UnsafeGetValueAsFloat();
                break;
            case "height": //num
                _particlesData.Height = (int)value.UnsafeGetValueAsFloat();
                break;
            case "count": //num
                if (!value.TryGetValueAsInteger(out var count))
                    break;

                _particlesData.Count = count;
                break;
            case "spawning": //num
                _particlesData.Spawning = value.UnsafeGetValueAsFloat();
                break;
            case "bound1": //num, list or vector
                _particlesData.Bound1 = ReadConstantVector(value) ?? new(-1000);
                break;
            case "bound2": //num, list or vector
                _particlesData.Bound2 = ReadConstantVector(value) ?? new(1000);
                break;
            case "gravity": //num, list or vector
                _particlesData.Gravity = ReadConstantVector(value) ?? Vector3.Zero;
                break;
            case "gradient": //color gradient list
                SetGradient(value);
                break;
            case "transform": //matrix
                // TODO: Lists, which can be 3D
                if (value.TryGetValueAsDreamObject<DreamObjectMatrix>(out var matrix)) {
                    float[] m = DreamObjectMatrix.MatrixToTransformFloatArray(matrix);
                    _particlesData.Transform = new(m[0], m[1], m[2], m[3], m[4], m[5]);
                } else {
                    _particlesData.Transform = Matrix3x2.Identity;
                }

                break;
            case "icon": //list or icon
                _icons.Clear();
                foreach (var (iconValue, weight) in ReadWeighted(value)) {
                    if (DreamResourceManager.TryLoadIcon(iconValue, out var icon))
                        _icons.Add((icon.Id, weight));
                }

                UpdateIcons();
                AddIconsToReplay();
                break;
            case "icon_state": //list or string
                _iconStates.Clear();
                foreach (var (stateValue, weight) in ReadWeighted(value)) {
                    if (stateValue.TryGetValueAsString(out var iconState))
                        _iconStates.Add((iconState, weight));
                }

                UpdateIcons();
                break;
            case "color": //color, num, or generator
                SetColor(value);
                break;
            case "color_change": //num or generator
                _particlesData.ColorChange = ReadNumber(value);
                break;
            case "lifespan": //num or generator
                _particlesData.Lifespan = ReadNumber(value);
                break;
            case "fadein": //num or generator
                _particlesData.FadeIn = ReadNumber(value);
                break;
            case "fade": //num or generator
                _particlesData.FadeOut = ReadNumber(value);
                break;
            case "position": //num, list, vector, or generator
                _particlesData.SpawnPosition = ReadVector(value);
                break;
            case "velocity": //num, list, vector, or generator
                _particlesData.SpawnVelocity = ReadVector(value);
                break;
            case "scale": //num, list, vector, or generator
                _particlesData.Scale = ReadVector(value);
                break;
            case "grow": //num, list, vector, or generator
                _particlesData.Growth = ReadVector(value);
                break;
            case "rotation": //num or generator
                _particlesData.Rotation = ReadNumber(value);
                break;
            case "spin": //num or generator
                _particlesData.Spin = ReadNumber(value);
                break;
            case "friction": //num, vector, or generator
                // One number for every direction. The client uses a vector's length, which would make a number larger.
                _particlesData.Friction = value.TryGetValueAsFloat(out var friction)
                    ? new GeneratorNum(friction)
                    : ReadVector(value);
                break;
            case "drift": //num, vector, or generator
                _particlesData.Drift = ReadVector(value);
                break;
        }

        //doing this here is fine 99% of the time since we're usually going to be changing particle vars
        MarkDirty(); //but this is a potentially redundant call
        base.SetVar(varName, value); //all calls should set the internal vars, so GetVar() can just be default also
    }
}
