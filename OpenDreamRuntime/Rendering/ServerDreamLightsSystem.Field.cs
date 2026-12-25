using System.Linq;
using OpenDreamRuntime.Resources;
using OpenDreamShared;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Shared.Configuration;
using Robust.Shared.Map.Components;
using SixLabors.ImageSharp.PixelFormats;
using Color = Robust.Shared.Maths.Color;
using Image = SixLabors.ImageSharp.Image;

namespace OpenDreamRuntime.Rendering;

// How bright tiles are from the lights made with opendream_light() and the skies made with opendream_sky(), for DM code
// (opendream_lumcount()): where each light is, what stops light, and a LightField for each z-level that works the light out
// the way clients draw it
public sealed partial class ServerDreamLightsSystem {
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private DreamResourceManager _resourceManager = default!;

    private EntityQuery<TransformComponent> _xformQuery;
    private EntityQuery<MapGridComponent> _gridQuery;
    private EntityQuery<MapComponent> _mapQuery;

    private readonly Dictionary<int, LightField> _fields = new();

    /// <summary>
    /// The z-level each light is on, and the entity at the top of what it's in, which is right on the map
    /// </summary>
    private readonly Dictionary<int, (int Z, EntityUid Root)> _placed = new();

    /// <summary>
    /// The lights in each entity that's right on the map, so moving it moves them
    /// </summary>
    private readonly Dictionary<EntityUid, List<int>> _lightsUnder = new();

    /// <summary>
    /// The color of the light each icon state's floor reflects, by icon
    /// </summary>
    private readonly Dictionary<int, Dictionary<(string? State, AtomDirection Direction), Vector3>> _floorTints = new();

    private float _bounce;

    private void InitializeField() {
        _xformQuery = GetEntityQuery<TransformComponent>();
        _gridQuery = GetEntityQuery<MapGridComponent>();
        _mapQuery = GetEntityQuery<MapComponent>();
        _transform.OnGlobalMoveEvent += OnMove;

        _cfg.OnValueChanged(OpenDreamCVars.LightBounce, value => {
            _bounce = Math.Clamp(value, 0, 1);
            foreach (var field in _fields.Values)
                field.Bounce = _bounce;
        }, true);
    }

    private void ShutdownField() {
        _transform.OnGlobalMoveEvent -= OnMove;
    }

    /// <summary>
    /// The light on a turf, see <see cref="LightField.LightAt"/>
    /// </summary>
    public Vector3 LightAt(int x, int y, int z) {
        return GetField(z)?.LightAt(new(x - 1, y - 1)) ?? Vector3.Zero;
    }

    /// <summary>
    /// Whether there's enough light on a turf to see it by, as clients work it out for the turfs they draw
    /// </summary>
    public bool IsLightOn(int x, int y, int z) {
        if (_lightsOn.Count == 0 && _skiesOn.Count == 0) // As in any game that doesn't use them
            return false;

        return GetField(z)?.IsLightOn(new(x - 1, y - 1)) ?? false;
    }

    /// <summary>
    /// A turf's appearance changed, or it's in another area now. That can change whether it stops light, the color of its
    /// floor, or whether it's outdoors.
    /// </summary>
    public void TurfChanged(int x, int y, int z, ImmutableAppearance? oldAppearance, ImmutableAppearance newAppearance) {
        if (!_fields.TryGetValue(z, out var field))
            return;

        var tintChanged = oldAppearance == null || oldAppearance.Icon != newAppearance.Icon ||
                          oldAppearance.IconState != newAppearance.IconState ||
                          oldAppearance.Direction != newAppearance.Direction;
        field.TileChanged(new(x - 1, y - 1), tintChanged);
    }

    /// <summary>
    /// Something that stops light came onto a turf or left it
    /// </summary>
    public void TurfContentsChanged(int x, int y, int z) {
        if (_fields.TryGetValue(z, out var field))
            field.TileChanged(new(x - 1, y - 1), false);
    }

    /// <summary>
    /// A turf's area went outdoors or indoors (opendream_outdoors)
    /// </summary>
    public void TurfOutdoorsChanged(int x, int y, int z) {
        TurfContentsChanged(x, y, z);
    }

    /// <summary>
    /// A movable's appearance changed. That can change whether it stops light.
    /// </summary>
    public void MovableChanged(EntityUid uid, ImmutableAppearance? oldAppearance, ImmutableAppearance? newAppearance) {
        if (StopsLight(oldAppearance) == StopsLight(newAppearance) || _fields.Count == 0)
            return;

        // Only what's right on a turf stops light
        if (!_xformQuery.TryGetComponent(uid, out var xform) || !IsMap(xform.ParentUid))
            return;

        var tile = LightGrid.TileOf(_transform.GetWorldPosition(xform));
        TurfContentsChanged(tile.X, tile.Y, (int)xform.MapID);
    }

    /// <summary>
    /// Whether a movable with this appearance stops light, as clients have it
    /// </summary>
    public static bool StopsLight(ImmutableAppearance? appearance) {
        return appearance is { Opacity: true, Invisibility: <= LightGrid.SeeInvisibility };
    }

    private LightField? GetField(int z) {
        if (z < 1 || z > _mapManager.Levels)
            return null;

        if (_fields.TryGetValue(z, out var field) && field.Size == _mapManager.Size)
            return field;

        // New, or the map changed size
        var first = _fields.Count == 0;
        field = new LightField(_mapManager.Size, new MapTiles(this, z), _bounce);
        _fields[z] = field;

        if (first) {
            // Where lights are is only kept track of once DM code asks how bright somewhere is
            _placed.Clear();
            _lightsUnder.Clear();
            for (var number = 1; number <= _lights.Count; number++) {
                if (IsLight(number))
                    Place(number);
            }
        } else {
            foreach (var (number, place) in _placed.ToArray()) {
                if (place.Z == z)
                    Place(number);
            }
        }

        return field;
    }

    /// <summary>
    /// Finds where a light is, and tells the field of its z-level
    /// </summary>
    private void Place(int number) {
        var (holder, light) = _lights[number - 1];
        var found = FindPlace(holder);
        var hadPlace = _placed.TryGetValue(number, out var old);

        if (hadPlace && (found == null || found.Value.Z != old.Z) && _fields.TryGetValue(old.Z, out var oldField))
            oldField.RemoveLight(number);
        if (hadPlace && (found == null || found.Value.Root != old.Root) && _lightsUnder.TryGetValue(old.Root, out var oldUnder)) {
            oldUnder.Remove(number);
            if (oldUnder.Count == 0)
                _lightsUnder.Remove(old.Root);
        }

        if (found is not { } place) {
            _placed.Remove(number);
            return;
        }

        if (!hadPlace || place.Root != old.Root) {
            if (!_lightsUnder.TryGetValue(place.Root, out var under))
                _lightsUnder.Add(place.Root, under = new());
            under.Add(number);
        }

        _placed[number] = (place.Z, place.Root);

        // Clients draw a light at its holder's position, which is the bottom-left corner of the tile it's on. Tile (1, 1)
        // is the field's (0, 0).
        var middle = place.Position - new Vector2(0.5f);
        if (_fields.TryGetValue(place.Z, out var field))
            field.SetLight(number, middle + light.Offset, middle, light.Range, light.Color);
    }

    private void Unplace(int number) {
        if (!_placed.Remove(number, out var old))
            return;

        if (_fields.TryGetValue(old.Z, out var field))
            field.RemoveLight(number);
        if (_lightsUnder.TryGetValue(old.Root, out var under)) {
            under.Remove(number);
            if (under.Count == 0)
                _lightsUnder.Remove(old.Root);
        }
    }

    /// <summary>
    /// The z-level an entity is on, where, and the entity at the top of what it's in. Null if it isn't on the map.
    /// </summary>
    private (int Z, Vector2 Position, EntityUid Root)? FindPlace(EntityUid uid) {
        if (!_xformQuery.TryGetComponent(uid, out var xform))
            return null;

        var root = uid;
        var rootXform = xform;
        while (rootXform.ParentUid.IsValid() && !IsMap(rootXform.ParentUid)) {
            root = rootXform.ParentUid;
            if (!_xformQuery.TryGetComponent(root, out rootXform))
                return null;
        }

        var z = (int)xform.MapID;
        if (!rootXform.ParentUid.IsValid() || z < 1 || z > _mapManager.Levels)
            return null;

        return (z, _transform.GetWorldPosition(xform), root);
    }

    /// <summary>
    /// Whether an entity is a z-level, so what's in it is on the map. Movables on turfs are in the z-level's grid, unless
    /// the engine moved them off it onto the map itself, which it does when there's no grid tile under them yet.
    /// </summary>
    private bool IsMap(EntityUid uid) {
        return _gridQuery.HasComponent(uid) || _mapQuery.HasComponent(uid);
    }

    private void OnMove(ref MoveEvent ev) {
        if (_fields.Count == 0 || _lightsOn.Count == 0)
            return;

        if (_lightsUnder.TryGetValue(ev.Sender, out var under)) {
            foreach (var number in under.ToArray())
                Place(number);
        }

        // A light's holder can also move inside what it's in
        if (_lightsOn.TryGetValue(ev.Sender, out var held)) {
            foreach (var number in held.ToArray())
                Place(number);
        }
    }

    private bool IsTileOpaque(int x, int y, int z) {
        if (!_mapManager.TryGetCellAt((x, y), z, out var cell))
            return false;

        // As clients have it: an opaque turf, or something opaque right on it
        if (cell.Turf.Appearance is { Opacity: true })
            return true;

        foreach (var movable in cell.Movables) {
            if (StopsLight(movable.SpriteComponent.Appearance))
                return true;
        }

        return false;
    }

    /// <summary>
    /// The color of the light a turf's floor reflects, from its icon as clients have it
    /// </summary>
    private Vector3 FloorTintOf(int x, int y, int z) {
        if (!_mapManager.TryGetCellAt((x, y), z, out var cell) || cell.Turf.Appearance is not { Icon: { } iconId } appearance)
            return Vector3.One;

        if (!_floorTints.TryGetValue(iconId, out var tints))
            _floorTints.Add(iconId, tints = FindFloorTints(iconId));

        // A state the icon doesn't have is drawn with its default state
        if (tints.TryGetValue((appearance.IconState, appearance.Direction), out var tint) ||
            tints.TryGetValue((string.Empty, appearance.Direction), out tint))
            return tint;

        return Vector3.One;
    }

    /// <summary>
    /// The tints of every state of an icon in every direction, so the icon only has to be decoded once
    /// </summary>
    private Dictionary<(string? State, AtomDirection Direction), Vector3> FindFloorTints(int iconId) {
        var tints = new Dictionary<(string? State, AtomDirection Direction), Vector3>();
        if (!_resourceManager.TryLoadResource(iconId, out var resource) || resource is not IconResource icon ||
            icon.ClientData is not { } iconData)
            return tints;

        try {
            var dmi = icon.DMI;
            using var image = Image.Load<Rgba32>(iconData); // ClientData, so a GIF's frames are laid out as its DMI says
            var size = new Vector2i(dmi.Width, dmi.Height);

            foreach (var state in dmi.States.Values) {
                foreach (var direction in Enum.GetValues<AtomDirection>()) {
                    if (state.GetFrames(direction) is not { Length: > 0 } frames)
                        continue;

                    var frame = frames[0];
                    tints[(state.Name, direction)] = LightGrid.FloorTint(size, pixel => {
                        var point = new Vector2i(frame.X, frame.Y) + pixel;
                        if (point.X >= image.Width || point.Y >= image.Height)
                            return null;

                        var color = image[point.X, point.Y];
                        return new Color(color.R, color.G, color.B, color.A);
                    });
                }
            }

            // The default state is also used for those the icon doesn't have, and for no state
            foreach (var direction in Enum.GetValues<AtomDirection>()) {
                if (tints.TryGetValue((string.Empty, direction), out var tint))
                    tints[(null, direction)] = tint;
            }
        } catch (Exception e) {
            Log.Warning($"Couldn't read icon {iconId} for the color of its floors: {e.Message}");
        }

        return tints;
    }

    private bool IsTileOutdoors(int x, int y, int z) {
        return _mapManager.TryGetCellAt((x, y), z, out var cell) && cell.Area.Outdoors;
    }

    private sealed class MapTiles(ServerDreamLightsSystem system, int z) : ILightTiles {
        public bool IsOpaque(Vector2i tile) => system.IsTileOpaque(tile.X + 1, tile.Y + 1, z);

        public Vector3 TintOf(Vector2i tile) => system.FloorTintOf(tile.X + 1, tile.Y + 1, z);

        public bool IsOutdoors(Vector2i tile) => system.IsTileOutdoors(tile.X + 1, tile.Y + 1, z);

        public Vector3 SkyOver(Vector2i tile) => system.SkyLightOver(tile.X + 1, tile.Y + 1, z);
    }
}
