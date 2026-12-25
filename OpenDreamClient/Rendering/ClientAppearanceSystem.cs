using System.Diagnostics.CodeAnalysis;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Html;
using OpenDreamShared.Dream;
using SharedAppearanceSystem = OpenDreamShared.Rendering.SharedAppearanceSystem;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;
using OpenDreamClient.Resources;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Network.Messages;
using OpenDreamShared.Resources;
using Robust.Client.Player;
using Robust.Shared.Map;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace OpenDreamClient.Rendering;

internal sealed partial class ClientAppearanceSystem : SharedAppearanceSystem {
    public sealed class Flick {
        public readonly DMIResource Icon;
        public readonly string? IconState;
        public readonly TimeSpan StartTime;

        private int _animationFrame;
        private long _nextFrame;

        private DMIParser.ParsedDMIFrame[] Frames => Icon.Description.GetStateOrDefault(IconState)?.GetFrames(AtomDirection.South) ?? [];

        public Flick(DMIResource icon, string? iconState, long startTick) {
            Icon = icon;
            IconState = iconState;
            StartTime = new TimeSpan(startTick);

            var frames = Frames;
            if (frames.Length > 0)
                _nextFrame = startTick + Frames[0].Delay.Ticks;
        }

        public int GetAnimationFrame(IGameTiming gameTiming) {
            var frames = Frames;
            if (_animationFrame >= frames.Length)
                return -1;
            if (gameTiming.CurTime.Ticks >= _nextFrame) {
                _animationFrame++;
                if (_animationFrame >= frames.Length)
                    return -1;

                _nextFrame += frames[_animationFrame].Delay.Ticks;
            }

            return _animationFrame;
        }
    }

    private Dictionary<uint, ImmutableAppearance> _appearances = new();
    private readonly Dictionary<uint, List<Action<ImmutableAppearance>>> _appearanceLoadCallbacks = new();
    private readonly Dictionary<uint, DreamIcon> _turfIcons = new();
    private readonly Dictionary<DreamFilter, ShaderInstance> _filterShaders = new();
    private readonly HashSet<DreamFilter> _usedFilters = new();
    private readonly Dictionary<(int X, int Y, int Z), DreamIcon> _animatedTurfIcons = new();
    private readonly Dictionary<(int X, int Y, int Z), Flick> _turfFlicks = new();
    private readonly Dictionary<EntityUid, Flick> _movableFlicks = new();
    private bool _receivedAllAppearancesMsg;
    private float _refreshVerbRemainingTime = 0.5f;
    private readonly float _refreshVerbPeriod = 0.5f;

    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IDreamResourceManager _dreamResourceManager = default!;
    [Dependency] private IDreamInterfaceManager _interfaceManager = default!;
    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private DMISpriteSystem _spriteSystem = default!;
    [Dependency] private ClientImagesSystem _imagesSystem = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private SharedMapSystem _mapManager = default!;
    [Dependency] private MapSystem _mapSystem = default!;
    [Dependency] private IPrototypeManager _protoManager = default!;
    [Dependency] private IRobustSerializer _serializer = default!;
    [Dependency] private ClientVerbSystem _verbSystem = default!;

    public override void Initialize() {
        UpdatesOutsidePrediction = true;

        SubscribeNetworkEvent<NewAppearancesEvent>(OnNewAppearances);
        SubscribeNetworkEvent<RemoveAppearancesEvent>(OnRemoveAppearances);
        SubscribeNetworkEvent<TurfAnimationEvent>(OnTurfAnimation);
        SubscribeNetworkEvent<FlickEvent>(OnFlick);
        SubscribeLocalEvent<DMISpriteComponent, WorldAABBEvent>(OnWorldAABB);
    }

    public override void Shutdown() {
        _receivedAllAppearancesMsg = false;
        _appearances.Clear();
        _appearanceLoadCallbacks.Clear();
        _turfIcons.Clear();
        _animatedTurfIcons.Clear();
        foreach (var instance in _filterShaders.Values)
            instance.Dispose();
        _filterShaders.Clear();
        _usedFilters.Clear();
        _turfFlicks.Clear();
        _movableFlicks.Clear();
    }

    public override void Update(float frameTime) {
        foreach (var (position, icon) in _animatedTurfIcons) {
            if (icon.IsAnimated)
                continue;

            icon.Dispose();
            _animatedTurfIcons.Remove(position);
        }

        foreach (var (flickKey, flick) in _turfFlicks) {
            if (flick.GetAnimationFrame(_gameTiming) == -1)
                _turfFlicks.Remove(flickKey);
        }

        foreach (var (flickKey, flick) in _movableFlicks) {
            if (flick.GetAnimationFrame(_gameTiming) == -1)
                _movableFlicks.Remove(flickKey);
        }

        _refreshVerbRemainingTime -= frameTime;
        if (_refreshVerbRemainingTime < 0) {
            _refreshVerbRemainingTime = _refreshVerbPeriod;
            _verbSystem.RefreshVerbs();
        }
    }

    public void SetAllAppearances(Dictionary<uint, ImmutableAppearance> appearances) {
        _appearances = appearances;
        _receivedAllAppearancesMsg = true;

        //need to do this because all overlays can't be resolved until the whole appearance table is populated
        foreach(KeyValuePair<uint, ImmutableAppearance> pair in _appearances) {
            pair.Value.ResolveOverlays(this);
        }

        // Callbacks called in another pass to ensure all appearances are initialized first
        foreach (var callbackPair in _appearanceLoadCallbacks) {
            if (!_appearances.TryGetValue(callbackPair.Key, out var appearance))
                continue;

            foreach (var callback in callbackPair.Value)
                callback(appearance);
        }
    }

    /// <summary>
    /// Starts a replay with the appearances that existed when it was recorded, like <see cref="SetAllAppearances(Dictionary{uint, ImmutableAppearance})"/>
    /// </summary>
    public void SetAllAppearances(IEnumerable<NewAppearancesEvent> events) {
        Dictionary<uint, ImmutableAppearance> appearances = new();

        foreach (var e in events) {
            var decompressed = MsgAllAppearances.DecompressAppearances(new(e.Data));
            var count = decompressed.ReadInt32();

            for (int i = 0; i < count; i++) {
                var appearance = new ImmutableAppearance(decompressed, _serializer);
                appearances[appearance.MustGetId()] = appearance;
            }
        }

        SetAllAppearances(appearances);

        // Atoms the replay started with were waiting for these. A replay never removes appearances, which is what
        // would otherwise forget the callbacks.
        foreach (var id in appearances.Keys)
            _appearanceLoadCallbacks.Remove(id);
    }

    /// <summary>
    /// Adds the appearances a replay recorded being made. Its removals are ignored, as IDs are never reused and seeking
    /// back in time may need them again.
    /// </summary>
    public void AddReplayAppearances(NewAppearancesEvent e) {
        OnNewAppearances(e);
    }

    public void LoadAppearance(uint appearanceId, Action<ImmutableAppearance> loadCallback) {
        if (_appearances.TryGetValue(appearanceId, out var appearance) && _receivedAllAppearancesMsg) {
            loadCallback(appearance);
            return;
        }

        if (!_appearanceLoadCallbacks.ContainsKey(appearanceId)) {
            _appearanceLoadCallbacks.Add(appearanceId, new());
        }

        _appearanceLoadCallbacks[appearanceId].Add(loadCallback);
    }

    public DreamIcon GetTurfIcon(uint turfId) {
        uint appearanceId = turfId;

        if (!_turfIcons.TryGetValue(appearanceId, out var icon)) {
            icon = new DreamIcon(_spriteSystem.RenderTargetPool, _interfaceManager, _gameTiming, _clyde, this, appearanceId);
            _turfIcons.Add(appearanceId, icon);

            // The turf is on the map before its appearance got here, and the tiles were worked out without its
            // opacity and luminosity. Work them out again when it comes.
            if (icon.Appearance == null)
                LoadAppearance(appearanceId, _ => _spriteSystem.OnTurfAppearanceLoaded());
        }

        return icon;
    }

    /// <returns>The icon of the turf at a position, which is its own while it's animated</returns>
    public DreamIcon GetTurfIcon(uint turfId, int x, int y, int z) {
        if (!_animatedTurfIcons.TryGetValue((x, y, z), out var icon))
            return GetTurfIcon(turfId);

        icon.SetAppearance(turfId);
        return icon;
    }

    private void OnNewAppearances(NewAppearancesEvent e) {
        var decompressed = MsgAllAppearances.DecompressAppearances(new(e.Data));
        var count = decompressed.ReadInt32();

        for (int i = 0; i < count; i++) {
            var appearance = new ImmutableAppearance(decompressed, _serializer);
            uint appearanceId = appearance.MustGetId();
            _appearances[appearanceId] = appearance;

            // If we haven't received the MsgAllAppearances yet, leave this initialization for later
            if (_receivedAllAppearancesMsg) {
                _appearances[appearanceId].ResolveOverlays(this);

                if (_appearanceLoadCallbacks.TryGetValue(appearanceId, out var callbacks)) {
                    foreach (var callback in callbacks) callback(_appearances[appearanceId]);
                }
            }
        }
    }

    private void OnRemoveAppearances(RemoveAppearancesEvent e) {
        foreach (var appearanceId in e.Appearances) {
            _appearances.Remove(appearanceId);
            _appearanceLoadCallbacks.Remove(appearanceId);
        }
    }

    private void OnTurfAnimation(TurfAnimationEvent e) {
        var position = (e.Turf.TurfX, e.Turf.TurfY, e.Turf.TurfZ);

        // Turfs that look the same share an icon, but this one looks different for now
        if (!_animatedTurfIcons.TryGetValue(position, out var icon)) {
            icon = new DreamIcon(_spriteSystem.RenderTargetPool, _interfaceManager, _gameTiming, _clyde, this, e.Call.EndAppearanceId);
            _animatedTurfIcons.Add(position, icon);
        }

        icon.Animate(e.Call);
    }

    private void OnFlick(FlickEvent e) {
        _dreamResourceManager.LoadResourceAsync<DMIResource>(e.IconId, icon => {
            var flick = new Flick(icon, e.IconState, _gameTiming.CurTime.Ticks);

            switch (e.ClientRef.Type) {
                case ClientObjectReference.RefType.Turf:
                    _turfFlicks[(e.ClientRef.TurfX, e.ClientRef.TurfY, e.ClientRef.TurfZ)] = flick;
                    break;
                case ClientObjectReference.RefType.Entity: {
                    if (!_entityManager.TryGetEntity(e.ClientRef.Entity, out var entity))
                        return;

                    _movableFlicks[entity.Value] = flick;
                    break;
                }
            }
        });
    }

    private void OnWorldAABB(EntityUid uid, DMISpriteComponent comp, ref WorldAABBEvent e) {
        Box2? aabb = null;

        comp.Icon.GetWorldAABB(_transformSystem.GetWorldPosition(uid), ref aabb);
        if (aabb != null)
            e.AABB = aabb.Value;
    }

    public void ResetFilterUsageFlags() {
        _usedFilters.Clear();
    }

    public void CleanUpUnusedFilters() {
        foreach (var (filter, instance) in _filterShaders) {
            if (_usedFilters.Contains(filter))
                continue;

            _filterShaders.Remove(filter);
            instance.Dispose();
        }
    }

    public ShaderInstance GetFilterShader(DreamFilter filter, Dictionary<string, IRenderTexture> renderSourceLookup) {
        if (!_filterShaders.TryGetValue(filter, out var instance)) {
            instance = _protoManager.Index<ShaderPrototype>(filter.FilterType).InstanceUnique();
            _filterShaders.Add(filter, instance);

            switch (filter) {
                case DreamFilterAlpha alpha:
                    instance.SetParameter("x",alpha.X);
                    instance.SetParameter("y",alpha.Y);
                    instance.SetParameter("flags",alpha.Flags);
                    break;
                case DreamFilterAngularBlur angularBlur:
                    break;
                case DreamFilterBloom bloom:
                    break;
                case DreamFilterBlur blur:
                    instance.SetParameter("size", blur.Size);
                    break;
                case DreamFilterColor color: {
                    //Since SWSL doesn't support 4x5 matrices, we need to get a bit silly.
                    instance.SetParameter("colorMatrix", color.Color.GetMatrix4());
                    instance.SetParameter("offsetVector", color.Color.GetOffsetVector());
                    instance.SetParameter("isRendered", true); // By DreamIcon.FullRenderTexture()
                    //TODO: Support the alternative colour mappings.
                    break;
                }
                case DreamFilterDisplace displace:
                    instance.SetParameter("size", displace.Size);
                    instance.SetParameter("x", displace.X);
                    instance.SetParameter("y", displace.Y);
                    break;
                case DreamFilterDropShadow dropShadow:
                    instance.SetParameter("size", dropShadow.Size);
                    instance.SetParameter("x", dropShadow.X);
                    instance.SetParameter("y", dropShadow.Y);
                    instance.SetParameter("shadow_color", dropShadow.Color);
                    // TODO: offset
                    break;
                case DreamFilterLayer layer:
                    break;
                case DreamFilterMotionBlur motionBlur:
                    break;
                case DreamFilterOutline outline:
                    instance.SetParameter("size", outline.Size);
                    instance.SetParameter("color", outline.Color);
                    instance.SetParameter("flags", outline.Flags);
                    break;
                case DreamFilterRadialBlur radialBlur:
                    break;
                case DreamFilterRays rays:
                    break;
                case DreamFilterRipple ripple:
                    break;
                case DreamFilterWave wave:
                    break;
                case DreamFilterGreyscale greyscale:
                    break;
            }
        }

        // Texture parameters need reset because different render targets can be used each frame
        switch (filter) {
            case DreamFilterAlpha alpha:
                var maskIsRendered = false;
                if (!string.IsNullOrEmpty(alpha.RenderSource) && renderSourceLookup.TryGetValue(alpha.RenderSource, out var renderSourceTexture)) {
                    instance.SetParameter("mask_texture", renderSourceTexture.Texture);
                    maskIsRendered = true;
                } else if (alpha.Icon != 0) {
                    SetFilterIcon(filter, instance, "mask_texture", alpha.Icon);
                } else {
                    instance.SetParameter("mask_texture", Texture.Transparent);
                }

                instance.SetParameter("maskIsRendered", maskIsRendered);
                break;
            case DreamFilterDisplace displace:
                var mapIsRendered = false;
                if (!string.IsNullOrEmpty(displace.RenderSource) && renderSourceLookup.TryGetValue(displace.RenderSource, out renderSourceTexture)) {
                    instance.SetParameter("displacement_map", renderSourceTexture.Texture);
                    mapIsRendered = true;
                } else if (displace.Icon != 0) {
                    SetFilterIcon(filter, instance, "displacement_map", displace.Icon);
                } else {
                    instance.SetParameter("displacement_map", Texture.Transparent);
                }

                instance.SetParameter("mapIsRendered", mapIsRendered);
                break;
        }

        _usedFilters.Add(filter);
        return instance;
    }

    /// <summary>
    /// Gives a filter's shader its icon, once that's loaded. While the filter is animated, every frame has another shader, and
    /// those of the frames before are gone by then.
    /// </summary>
    private void SetFilterIcon(DreamFilter filter, ShaderInstance shader, string parameter, int iconId) {
        _dreamResourceManager.LoadResourceAsync<DMIResource>(iconId, icon => {
            if (_filterShaders.GetValueOrDefault(filter) == shader)
                shader.SetParameter(parameter, icon.Texture);
        });
    }

    public override ImmutableAppearance MustGetAppearanceById(uint appearanceId) {
        return _appearances[appearanceId];
    }

    public override void RemoveAppearance(ImmutableAppearance appearance) {
        throw new NotImplementedException();
    }

    public bool TryGetAppearance(ClientObjectReference reference, [NotNullWhen(true)] out ImmutableAppearance? appearance) {
        switch (reference.Type) {
            case ClientObjectReference.RefType.Entity:
                var entity = _entityManager.GetEntity(reference.Entity);
                if (!_entityManager.TryGetComponent(entity, out DMISpriteComponent? sprite)) {
                    appearance = null;
                    return false;
                }

                appearance = sprite.Icon.Appearance;
                return appearance != null;
            case ClientObjectReference.RefType.Turf:
                var mapCoords = new MapCoordinates(reference.TurfX, reference.TurfY, new(reference.TurfZ));
                if (!_mapManager.TryFindGridAt(mapCoords, out _, out var grid))
                    break;
                if (!_mapSystem.TryGetTile(grid, new(reference.TurfX, reference.TurfY), out var tile))
                    break;

                var icon = GetTurfIcon((uint)tile.TypeId);
                appearance = icon.Appearance;
                return appearance != null;
        }

        appearance = null;
        return false;
    }

    public string GetNameUnformatted(ClientObjectReference reference) {
        switch (reference.Type) {
            case ClientObjectReference.RefType.Client:
                return _playerManager.LocalSession?.Name ?? "<unknown>";
            case ClientObjectReference.RefType.Entity:
            case ClientObjectReference.RefType.Turf:
                if (!TryGetAppearance(reference, out var appearance))
                    break;

                return StringFormatDecoder.RemoveFormatting(appearance.Name);
        }

        return "<unknown>";
    }

    /// <summary>
    /// What a window's status bar shows when the mouse is over an atom: its name, as plain text.
    /// The name is part of the appearance, so this takes nothing from the server.
    /// </summary>
    public string GetStatusText(ClientObjectReference reference) {
        if (!TryGetAppearance(reference, out var appearance))
            return string.Empty;

        var name = GetOverridingImageName(reference) ?? appearance.Name;
        return HtmlParser.GetPlainText(StringFormatDecoder.RemoveFormatting(name));
    }

    /// <summary>
    /// The name of the image that replaces this atom's looks (image.override). As in BYOND it replaces the name too, if it has one.
    /// </summary>
    private string? GetOverridingImageName(ClientObjectReference reference) {
        var entity = reference.Type == ClientObjectReference.RefType.Entity ? _entityManager.GetEntity(reference.Entity) : EntityUid.Invalid;
        if (!_imagesSystem.TryGetClientImages(entity, new(reference.TurfX, reference.TurfY, reference.TurfZ), out var images))
            return null;

        string? name = null;
        foreach (var image in images) { // The last one is the one that's drawn
            if (_entityManager.TryGetComponent(_entityManager.GetEntity(image), out DMISpriteComponent? sprite) && sprite.Icon.Appearance is {Override: true} appearance)
                name = appearance.Name;
        }

        return string.IsNullOrEmpty(name) ? null : name;
    }

    public Flick? GetTurfFlick(int x, int y, int z) {
        return _turfFlicks.GetValueOrDefault((x, y, z));
    }

    /// <summary>
    /// The flick() that a movable or an image is playing
    /// </summary>
    public Flick? GetMovableFlick(EntityUid entity) {
        return _movableFlicks.GetValueOrDefault(entity);
    }
}
