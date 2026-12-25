using System.Diagnostics.CodeAnalysis;
using OpenDreamClient.Resources;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using OpenDreamShared.Resources;
using Robust.Client.Graphics;
using Robust.Shared.Timing;
using System.Linq;
using OpenDreamClient.Interface;
using OpenDreamClient.Rendering.View3D;

namespace OpenDreamClient.Rendering;

internal sealed class DreamIcon(RenderTargetPool renderTargetPool, IDreamInterfaceManager interfaceManager, IGameTiming gameTiming, IClyde clyde, ClientAppearanceSystem appearanceSystem) : IDisposable {
    /// <summary>What the space around an icon with animated filters is a multiple of, in pixels</summary>
    private const int AnimatedMarginStep = 32;

    public delegate void SizeChangedEventHandler();

    public List<DreamIcon> Overlays { get; } = new();
    public List<DreamIcon> Underlays { get; } = new();
    public event SizeChangedEventHandler? SizeChanged;
    public event Action? OpacityChanged;

    public DMIResource? DMI {
        get => _dmi;
        private set {
            _dmi?.OnUpdateCallbacks.Remove(DirtyTexture);
            _dmi = value;
            CheckSizeChange();
        }
    }

    private DMIResource? _dmi;

    [ViewVariables]
    public ImmutableAppearance? Appearance {
        get => GetAnimatedAppearance();
        private set {
            if (_appearance?.Equals(value) is true)
                return;

            var opacityChanged = (_appearance?.Opacity ?? false) != (value?.Opacity ?? false);
            _lastAppearanceChange = gameTiming.CurTime;
            _appearance = value;
            _animatedAppearance = null;
            UpdateIcon();
            if (opacityChanged)
                OpacityChanged?.Invoke();
        }
    }

    private ImmutableAppearance? _appearance;

    /// <summary><see cref="_appearance"/> with what's playing on it, as of <see cref="_animatedFrame"/></summary>
    private ImmutableAppearance? _animatedAppearance;
    private uint _animatedFrame;
    private AppearanceAnimations? _animations;
    private readonly Queue<LoadingAnimateCall> _loadingAnimations = new();
    private AtomDirection _direction;
    private string? _iconState;

    public AtomDirection Direction => _direction;
    public string? IconState => _iconState;

    /// <summary>The dir animate() shows this with, if that's another one than it has</summary>
    public AtomDirection? AnimatedDirection => (_animations != null && Appearance?.Direction != _appearance?.Direction)
        ? Appearance?.Direction
        : null;

    /// <summary>Whether an animate() call is still playing</summary>
    public bool IsAnimated => _loadingAnimations.Count > 0 || GetAnimatedAppearance() != _appearance;

    // The 3D view turns sprites to face its camera (View3DSprite.Heading): what the cached texture was drawn as,
    // and the last junction icon state worked out for a turn
    private AtomDirection _drawnDirection;
    private string? _drawnIconState;
    private ColorMatrix _drawnColorMatrix; // Also has the color of what this is on, which can change without this
    private DMIResource? _turnDMI;
    private string? _turnFromState, _turnToState;
    private int _turnHeading;

    // TODO: We could cache these per-appearance instead of per-atom
    public IRenderTexture? CachedTexture {
        get;
        private set {
            if (field != null)
                renderTargetPool.ReturnAtEndOfFrame(field); // Something else may have been drawn with it this frame
            field = value;
        }
    }

    /// <summary>What <see cref="CachedTexture"/> is made of</summary>
    private TextureLayers? _cachedLayers;

    public Vector2 TextureRenderOffset = Vector2.Zero;
    public Texture? LastRenderedTexture;

    /// <summary>
    /// <see cref="LastRenderedTexture"/> has to be drawn with <see cref="DreamViewOverlay.RenderedToScreenInstance"/>
    /// </summary>
    public bool LastTextureIsRendered;

    private int _animationFrame;
    private TimeSpan _lastAppearanceChange = gameTiming.CurTime;
    private Box2? _cachedAABB;
    private bool _textureDirty = true;
    private bool _animationComplete;
    private bool _disposed;

    public DreamIcon(RenderTargetPool renderTargetPool, IDreamInterfaceManager interfaceManager, IGameTiming gameTiming, IClyde clyde, ClientAppearanceSystem appearanceSystem, uint appearanceId,
        AtomDirection? parentDir = null, string? parentIconState = null) : this(renderTargetPool, interfaceManager, gameTiming, clyde, appearanceSystem) {
        SetAppearance(appearanceId, parentDir, parentIconState);
    }

    public void Dispose() {
        _disposed = true;
        _appearance = null; // An icon file that's still loading is of no use any more
        EndAnimations();
        LastRenderedTexture = null;
        DisposeParts(Overlays);
        DisposeParts(Underlays);
        DMI = null; //triggers the removal of the onUpdateCallback
    }

    /// <summary>
    /// Lets go of overlays or underlays. Their icon files know them, so just forgetting them would keep them and their
    /// render targets around for good.
    /// </summary>
    private void DisposeParts(List<DreamIcon> parts) {
        foreach (var part in parts) {
            part.SizeChanged -= CheckSizeChange;
            part.Dispose();
        }

        parts.Clear();
    }

    public Texture? GetTexture(DreamViewOverlay viewOverlay, DrawingHandleWorld handle, RendererMetaData iconMetaData, Texture? textureOverride, ClientAppearanceSystem.Flick? flick) {
        Texture? frame;

        iconMetaData.DrawnLayers = null;
        iconMetaData.DrawnIsRendered = textureOverride != null && iconMetaData.OverrideIsRendered;
        if (textureOverride == null) {
            if (Appearance == null || DMI == null)
                return null;

            // Once it's over, it's only forgotten on the next tick
            var flickFrame = flick?.GetAnimationFrame(gameTiming) ?? -1;
            if (flickFrame == -1)
                flick = null;

            var dmi = flick?.Icon ?? DMI;
            var iconState = flick?.IconState ?? _iconState;
            if (flick == null && Appearance.IconState != _appearance?.IconState) // Animated
                iconState = Appearance.IconState;

            var direction = iconMetaData.InheritedDir ?? _direction;
            var heading = iconMetaData.View3D.Heading;
            if (heading != 0) {
                // Seen from another side in the 3D view: show the dir and smoothing junction that side would show
                direction = View3DTurn.TurnDirection(direction, -heading);
                iconState = TurnJunction(dmi, iconState, heading);
            }

            if (direction != _drawnDirection || iconState != _drawnIconState || !_drawnColorMatrix.Equals(iconMetaData.ColorMatrixToApply)) {
                _drawnDirection = direction;
                _drawnIconState = iconState;
                _drawnColorMatrix = iconMetaData.ColorMatrixToApply;
                _textureDirty = true;
            }

            var animationFrame = flick != null ? flickFrame : GetAnimationFrame(iconState, direction);
            if (!iconMetaData.WithoutFilters) { // The cached texture has them
                if (CachedTexture != null && !_textureDirty && flick == null && NeedsFullRender(iconMetaData)) {
                    iconMetaData.DrawnLayers = _cachedLayers;
                    iconMetaData.DrawnIsRendered = true;
                    return CachedTexture.Texture;
                }

                _textureDirty = flick != null; // Its own icon may have a state of the same name
            }

            frame = dmi.GetState(iconState)?.GetFrames(direction).ElementAtOrDefault(animationFrame);
        } else {
            frame = textureOverride;
        }

        if (frame == null) {
            CachedTexture = null;
        } else if (!NeedsFullRender(iconMetaData)) {
            // It had filters or a color matrix before, such as those of an animate() that ended, or no client.color
            CachedTexture = null;
            TextureRenderOffset = Vector2.Zero;
            if (textureOverride != null)
                iconMetaData.DrawnLayers = iconMetaData.OverrideLayers;
            return frame;
        } else {
            if (textureOverride is not null) { //no caching in the presence of overrides
                var texture = FullRenderTexture(viewOverlay, handle, iconMetaData, frame, out iconMetaData.DrawnLayers);

                renderTargetPool.ReturnAtEndOfFrame(texture);
                iconMetaData.DrawnIsRendered = true;
                return texture.Texture;
            }

            CachedTexture = FullRenderTexture(viewOverlay, handle, iconMetaData, frame, out _cachedLayers);
            iconMetaData.DrawnLayers = _cachedLayers;
            iconMetaData.DrawnIsRendered = true;
        }

        return CachedTexture?.Texture;
    }

    /// <summary>
    /// Whether this has filters or a color matrix, and so is drawn onto a render target of its own first. Its color and alpha
    /// don't need that. They're applied as it's drawn, and sprites of the same icon can be drawn all at once. Nor does its
    /// color matrix with a client.color, which is applied right after it.
    /// </summary>
    public bool NeedsFullRender(RendererMetaData iconMetaData) {
        return (!iconMetaData.WithoutFilters && Appearance?.Filters.Length > 0) ||
               (iconMetaData.ClientColor == null && !iconMetaData.ColorMatrixToApply.Equals(ColorMatrix.Identity));
    }

    /// <summary>
    /// The smoothing junction icon state to show when seen from another side in the 3D view, remembering the last
    /// </summary>
    private string? TurnJunction(DMIResource dmi, string? iconState, int heading) {
        if (dmi != _turnDMI || iconState != _turnFromState || heading != _turnHeading) {
            _turnDMI = dmi;
            _turnFromState = iconState;
            _turnHeading = heading;
            _turnToState = View3DTurn.TurnJunction(dmi, iconState, -heading);
        }

        return _turnToState;
    }

    public void SetAppearance(uint? appearanceId, AtomDirection? parentDir = null, string? parentIconState = null) {
        if (appearanceId == null) {
            EndAnimations();
            Appearance = null;
            return;
        }

        appearanceSystem.LoadAppearance(appearanceId.Value, appearance => {
            if (_disposed)
                return;

            if (parentDir != null && appearance.InheritsDirection) {
                _direction = parentDir.Value;
            } else {
                _direction = appearance.Direction;
            }

            _iconState = appearance.IconState ?? parentIconState;
            Appearance = appearance;
        });
    }

    /// <summary>
    /// Plays an animate() call, once its appearances are loaded
    /// </summary>
    public void Animate(AnimateCall call) {
        // What was animated before we saw it is partway through already
        var time = gameTiming.RealTime;
        if (gameTiming.CurTime > call.Time)
            time -= gameTiming.CurTime - call.Time;

        var loading = new LoadingAnimateCall { Call = call, Time = time };
        _loadingAnimations.Enqueue(loading);

        appearanceSystem.LoadAppearance(call.StartAppearanceId, start => {
            loading.Start = start;
            StartLoadedAnimations();
        });
        appearanceSystem.LoadAppearance(call.EndAppearanceId, end => {
            loading.End = end;
            StartLoadedAnimations();
        });
    }

    public void EndAnimations() {
        _loadingAnimations.Clear();
        _animations = null;
        _animatedAppearance = null;
        DirtyTexture();
    }

    private void StartLoadedAnimations() {
        // A call depends on the ones before it, so it can't go ahead of one that's still loading
        while (_loadingAnimations.TryPeek(out var next) && next is { Start: { } start, End: { } end }) {
            _loadingAnimations.Dequeue();

            _animations ??= new();
            _animations.Start(start, end, next.Call, next.Time);
            _animatedAppearance = null;
        }
    }

    public void GetWorldAABB(Vector2 worldPos, ref Box2? aabb) {
        if (DMI != null && Appearance != null) {
            var size = DMI.IconSize / (float)interfaceManager.IconSize;
            var pixelOffset = Appearance.TotalPixelOffset / (float)interfaceManager.IconSize;

            worldPos += pixelOffset;

            var thisAABB = Box2.CenteredAround(worldPos, size);
            aabb = aabb?.Union(thisAABB) ?? thisAABB;
        }

        foreach (DreamIcon underlay in Underlays) {
            underlay.GetWorldAABB(worldPos, ref aabb);
        }

        foreach (DreamIcon overlay in Overlays) {
            overlay.GetWorldAABB(worldPos, ref aabb);
        }
    }

    public int GetAnimationFrame() => GetAnimationFrame(_iconState, _direction);

    public int GetAnimationFrame(string? iconState, AtomDirection dir) {
        if(DMI == null || Appearance == null || _animationComplete)
            return _animationFrame;

        DMIParser.ParsedDMIState? dmiState = DMI.Description.GetStateOrDefault(iconState);
        if(dmiState == null)
            return _animationFrame;
        DMIParser.ParsedDMIFrame[] frames = dmiState.GetFrames(dir);

        if (frames.Length <= 1)
            return 0;

        var noLoop = !dmiState.Loop;
        var oldFrame = _animationFrame;
        var animationTick = gameTiming.CurTime.Ticks - (noLoop ? _lastAppearanceChange.Ticks : 0);
        var sequenceDuration = frames.Aggregate(TimeSpan.Zero, (duration, frame) => duration + frame.Delay);
        var durationDiff = new TimeSpan(animationTick % sequenceDuration.Ticks);

        _animationFrame = 0;
        while (durationDiff >= frames[_animationFrame].Delay) {
            durationDiff -= frames[_animationFrame].Delay;

            _animationFrame++;

            if (noLoop && _animationFrame == frames.Length - 1) {
                _animationComplete = true;
                break;
            }

            if (_animationFrame == frames.Length)
                _animationFrame = 0;
        }

        if (oldFrame != _animationFrame)
            DirtyTexture();

        return _animationFrame;
    }

    /// <summary>
    /// Finds what this looks like with its animations, once for each frame
    /// </summary>
    private ImmutableAppearance? GetAnimatedAppearance() {
        if (_animations == null || _appearance == null)
            return _appearance;
        if (_animatedAppearance != null && _animatedFrame == gameTiming.CurFrame)
            return _animatedAppearance;

        _textureDirty = true; // It may have another icon state or color now
        _animatedFrame = gameTiming.CurFrame;
        _animatedAppearance = _animations.Apply(_appearance, gameTiming.RealTime);

        if (_animations.IsEmpty) {
            _animations = null;
            _animatedAppearance = null;
            return _appearance;
        }

        return _animatedAppearance;
    }

    private void UpdateIcon() {
        DirtyTexture();

        if (_appearance == null) {
            DMI = null;
            return;
        }

        if (_appearance.Icon == null) {
            DMI = null;
        } else {
            IoCManager.Resolve<IDreamResourceManager>().LoadResourceAsync<DMIResource>(_appearance.Icon.Value, dmi => {
                if (dmi.Id != _appearance?.Icon) return; //Icon changed while resource was loading
                dmi.OnUpdateCallbacks.Add(DirtyTexture);
                DMI = dmi;
                _animationFrame = 0;
                _animationComplete = false;
            });
        }

        DisposeParts(Overlays);
        foreach (var overlayAppearance in _appearance.Overlays) {
            DreamIcon overlay = new DreamIcon(renderTargetPool, interfaceManager, gameTiming, clyde, appearanceSystem, overlayAppearance.MustGetId(), _direction, _iconState);
            overlay.SizeChanged += CheckSizeChange;

            Overlays.Add(overlay);
        }

        DisposeParts(Underlays);
        foreach (var underlayAppearance in _appearance.Underlays) {
            DreamIcon underlay = new DreamIcon(renderTargetPool, interfaceManager, gameTiming, clyde, appearanceSystem, underlayAppearance.MustGetId(), _direction, _iconState);
            underlay.SizeChanged += CheckSizeChange;

            Underlays.Add(underlay);
        }
    }

    /// <summary>
    /// Perform a full (slower) render of this icon's texture, including filters and color
    /// </summary>
    /// <remarks>In a separate method to avoid closure allocations when not executed</remarks>
    /// <param name="layers">What the final texture is made of</param>
    /// <returns>The final texture</returns>
    [SuppressMessage("ReSharper", "AccessToModifiedClosure")] // RenderInRenderTarget executes immediately, shouldn't be an issue
    private IRenderTexture FullRenderTexture(DreamViewOverlay viewOverlay, DrawingHandleWorld handle, RendererMetaData iconMetaData, Texture frame, out TextureLayers layers) {
        var filters = iconMetaData.MainIcon!.Appearance!.Filters;
        var spaces = new Box2i[filters.Length]; // What each filter can draw on, from the bottom left of the frame
        var space = new Box2i(Vector2i.Zero, frame.Size);
        Vector2 requiredRenderSpace = frame.Size;
        for (var i = 0; i < filters.Length; i++) {
            var passes = appearanceSystem.GetFilterPasses(filters[i], viewOverlay.RenderSourceLookup);
            var requiredSpace = passes.GetRenderSpace(space, frame.Size);

            spaces[i] = space = passes.GetSpace(space, frame.Size);
            requiredRenderSpace = Vector2.Max(requiredRenderSpace, requiredSpace);
        }

        // An animated filter may need another size each frame, and the pool keeps a render target of every size it was asked for
        if (_animations is { AnimatesFilters: true }) {
            var margin = (requiredRenderSpace - frame.Size) / 2 / AnimatedMarginStep;
            requiredRenderSpace = frame.Size + new Vector2(MathF.Ceiling(margin.X), MathF.Ceiling(margin.Y)) * AnimatedMarginStep * 2;
        }

        var ping = renderTargetPool.Rent((Vector2i)requiredRenderSpace);
        var pong = renderTargetPool.Rent(ping.Size);

        handle.RenderInRenderTarget(pong, () => {
            //we can use the color matrix shader here, since we don't need to blend
            //also because blend mode is none, we don't need to clear
            var colorMatrix = iconMetaData.ColorMatrixToApply;

            ShaderInstance colorShader = iconMetaData.PlaneCoverage != null
                ? viewOverlay.GetPlaneColorShader(iconMetaData)
                : DreamViewOverlay.ColorInstance.Duplicate();
            colorShader.SetParameter("colorMatrix", colorMatrix.GetMatrix4());
            colorShader.SetParameter("offsetVector", colorMatrix.GetOffsetVector());
            colorShader.SetParameter("isRendered", iconMetaData.TextureOverride != null && iconMetaData.OverrideIsRendered);
            handle.UseShader(colorShader);

            handle.SetTransform(DreamViewOverlay.CreateRenderTargetFlipMatrix(pong.Size, (pong.Size/2 - frame.Size/2)));
            handle.DrawTextureRect(frame, new Box2(Vector2.Zero, frame.Size));
        }, Color.Black.WithAlpha(0));

        for (var i = 0; i < filters.Length; i++) {
            var passes = appearanceSystem.GetFilterPasses(filters[i], viewOverlay.RenderSourceLookup);
            var drawn = spaces[i].Translated(pong.Size / 2 - frame.Size / 2);
            var picture = pong; // As it is before this filter

            for (var j = 0; j < passes.Passes.Count; j++) {
                var (shader, needsPicture) = passes.Passes[j];
                var isLast = j == passes.Passes.Count - 1;
                if (needsPicture)
                    shader.SetParameter("picture", picture.Texture);

                handle.RenderInRenderTarget(ping, () => {
                    // What the last one needs may take more room than what it makes
                    var box = isLast ? drawn : new Box2i(Vector2i.Zero, pong.Size);

                    handle.UseShader(shader);

                    // Technically this should be ping.Size, but they are the same size so avoid the extra closure alloc
                    handle.SetTransform(DreamViewOverlay.CreateRenderTargetFlipMatrix(pong.Size, Vector2.Zero));
                    handle.DrawTextureRectRegion(pong.Texture, box, subRegion: new UIBox2(box.Left, pong.Size.Y - box.Top, box.Right, pong.Size.Y - box.Bottom));
                }, Color.Black.WithAlpha(0));

                (ping, pong) = (pong, ping);
                if (ping == picture && !isLast)
                    ping = renderTargetPool.Rent(pong.Size); // A later one may need the picture
            }

            if (picture != ping && picture != pong)
                renderTargetPool.Return(picture);
            if (passes.CanChange)
                _textureDirty = true;
        }

        layers = new TextureLayers();
        if (iconMetaData.MainIcon!.Appearance!.Filters.Length == 0 && iconMetaData.ColorMatrixToApply.KeepsVisibility()) {
            layers.Add(frame, iconMetaData.TextureOverride != null ? iconMetaData.OverrideLayers : null,
                DreamViewOverlay.CreateRenderTargetFlipMatrix(pong.Size, pong.Size / 2 - frame.Size / 2));
        } else {
            layers.SetUnknown();
        }

        renderTargetPool.Return(ping);
        TextureRenderOffset = -(pong.Texture.Size / 2 - frame.Size / 2);
        return pong;
    }

    private void CheckSizeChange() {
        Box2? aabb = null;
        GetWorldAABB(Vector2.Zero, ref aabb);

        if (aabb != _cachedAABB) {
            _cachedAABB = aabb;
            SizeChanged?.Invoke();
        }
    }

    private void DirtyTexture() {
        _textureDirty = true;
        CachedTexture = null;
    }

    private sealed class LoadingAnimateCall {
        public AnimateCall Call;
        public TimeSpan Time;
        public ImmutableAppearance? Start, End;
    }
}
