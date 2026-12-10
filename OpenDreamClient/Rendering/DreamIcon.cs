using System.Diagnostics.CodeAnalysis;
using OpenDreamClient.Resources;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Dream;
using OpenDreamShared.Resources;
using Robust.Client.Graphics;
using Robust.Shared.Timing;
using System.Linq;
using OpenDreamClient.Interface;

namespace OpenDreamClient.Rendering;

internal sealed class DreamIcon(RenderTargetPool renderTargetPool, IDreamInterfaceManager interfaceManager, IGameTiming gameTiming, IClyde clyde, ClientAppearanceSystem appearanceSystem) : IDisposable {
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
        get => CalculateAnimatedAppearance();
        private set {
            if (_appearance?.Equals(value) is true)
                return;

            var opacityChanged = (_appearance?.Opacity ?? false) != (value?.Opacity ?? false);
            _lastAppearanceChange = gameTiming.CurTime;
            _appearance = value;
            UpdateIcon();
            if (opacityChanged)
                OpacityChanged?.Invoke();
        }
    }

    private ImmutableAppearance? _appearance;

    //acts as a cache for the mutable appearance, so we don't have to ToMutable() every frame
    private MutableAppearance? _animatedAppearance;
    private AtomDirection _direction;
    private string? _iconState;

    public AtomDirection Direction => _direction;
    public string? IconState => _iconState;

    // The 3D view turns sprites to face its camera (RendererMetaData.Heading3D): what the cached texture was drawn as,
    // and the last junction icon state worked out for a turn
    private AtomDirection _drawnDirection;
    private string? _drawnIconState;
    private DMIResource? _turnDMI;
    private string? _turnFromState, _turnToState;
    private int _turnHeading;

    // TODO: We could cache these per-appearance instead of per-atom
    public IRenderTexture? CachedTexture {
        get;
        private set {
            if (field != null)
                renderTargetPool.Return(field);
            field = value;
        }
    }

    public Vector2 TextureRenderOffset = Vector2.Zero;
    public Texture? LastRenderedTexture;

    private int _animationFrame;
    private TimeSpan _lastAppearanceChange = gameTiming.CurTime;
    private List<AppearanceAnimation>? _appearanceAnimations;
    private int _appearanceAnimationsLoops;
    private Box2? _cachedAABB;
    private bool _textureDirty = true;
    private bool _animationComplete;

    public DreamIcon(RenderTargetPool renderTargetPool, IDreamInterfaceManager interfaceManager, IGameTiming gameTiming, IClyde clyde, ClientAppearanceSystem appearanceSystem, uint appearanceId,
        AtomDirection? parentDir = null, string? parentIconState = null) : this(renderTargetPool, interfaceManager, gameTiming, clyde, appearanceSystem) {
        SetAppearance(appearanceId, parentDir, parentIconState);
    }

    public void Dispose() {
        CachedTexture = null;
        LastRenderedTexture = null;
        DMI = null; //triggers the removal of the onUpdateCallback
    }

    public Texture? GetTexture(DreamViewOverlay viewOverlay, DrawingHandleWorld handle, RendererMetaData iconMetaData, Texture? textureOverride, ClientAppearanceSystem.Flick? flick) {
        Texture? frame;

        if (textureOverride == null) {
            if (Appearance == null || DMI == null)
                return null;

            var dmi = flick?.Icon ?? DMI;
            var iconState = flick?.IconState ?? _iconState;
            var direction = iconMetaData.InheritedDir ?? _direction;
            var heading = iconMetaData.Heading3D;
            if (heading != 0) {
                // Seen from another side in the 3D view: show the dir and smoothing junction that side would show
                direction = View3DTurn.TurnDirection(direction, -heading);
                iconState = TurnJunction(dmi, iconState, heading);
            }

            if (direction != _drawnDirection || iconState != _drawnIconState) {
                _drawnDirection = direction;
                _drawnIconState = iconState;
                _textureDirty = true;
            }

            var animationFrame = flick?.GetAnimationFrame(gameTiming) ?? GetAnimationFrame(iconState, direction);
            if (animationFrame == -1) // A flick returns -1 for a finished animation
                animationFrame = GetAnimationFrame(iconState, direction);
            if (!iconMetaData.WithoutFilters) { // The cached texture has them
                if (CachedTexture != null && !_textureDirty && flick == null)
                    return CachedTexture.Texture;

                _textureDirty = false;
            }

            frame = dmi.GetState(iconState)?.GetFrames(direction).ElementAtOrDefault(animationFrame);
        } else {
            frame = textureOverride;
        }

        var canSkipFullRender = (iconMetaData.WithoutFilters || Appearance?.Filters.Length is 0 or null) &&
                                    iconMetaData.ColorMatrixToApply.Equals(ColorMatrix.Identity) &&
                                    iconMetaData.AlphaToApply.Equals(1.0f);

        if (frame == null) {
            CachedTexture = null;
        } else if (canSkipFullRender) {
            TextureRenderOffset = Vector2.Zero;
            return frame;
        } else {
            if (textureOverride is not null) { //no caching in the presence of overrides
                var texture = FullRenderTexture(viewOverlay, handle, iconMetaData, frame);

                renderTargetPool.ReturnAtEndOfFrame(texture);
                return texture.Texture;
            }

            CachedTexture = FullRenderTexture(viewOverlay, handle, iconMetaData, frame);
        }

        return CachedTexture?.Texture;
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
        // End any animations that are currently happening
        // Note that this isn't faithful to the original behavior
        EndAppearanceAnimation(null);

        if (appearanceId == null) {
            Appearance = null;
            return;
        }

        appearanceSystem.LoadAppearance(appearanceId.Value, appearance => {
            if (parentDir != null && appearance.InheritsDirection) {
                _direction = parentDir.Value;
            } else {
                _direction = appearance.Direction;
            }

            _iconState = appearance.IconState ?? parentIconState;
            Appearance = appearance;
        });
    }

    //three things to do here, chained animations, loops and parallel animations
    public void StartAppearanceAnimation(ImmutableAppearance endingAppearance, ImmutableAppearance? startAppearance, TimeSpan duration, AnimationEasing easing, int loops, AnimationFlags flags, int delay, bool chainAnim) {
        bool parallel = (flags & AnimationFlags.AnimationParallel) != 0;
        DateTime start = DateTime.Now;
        ImmutableAppearance? current = CalculateAnimatedAppearance(); // Also ends any animations that have finished

        _appearanceAnimations ??= new List<AppearanceAnimation>();

        // With nothing animating, the icon should look like the appearance the server animated from.
        // It can have the end appearance instead, like an image that was created and animated in the same tick.
        if (_appearanceAnimations.Count == 0 && startAppearance != null && _appearance != null) {
            _appearance = startAppearance;
            current = startAppearance;
        }

        if (!chainAnim) {
            if ((flags & AnimationFlags.AnimationEndNow) != 0) {
                EndAppearanceAnimation(null);
            } else {
                // Transition from the current state. Parallel animations are brought to their end, as BYOND does.
                _appearance = CalculateAnimatedAppearance(concludeParallel: true);
            }

            _appearanceAnimations.Clear();
            current = _appearance;
        } else if (!parallel && _appearanceAnimations.Count > 0) {
            start = _appearanceAnimations[^1].Start + _appearanceAnimations[^1].Duration; //chained
        }

        if(_appearanceAnimations.Count == 0) {//only valid on the first animation
            _appearanceAnimationsLoops = loops;
        }

        for(int i=_appearanceAnimations.Count-1; i>=0; i--) //there can be only one last-in-sequence, and it might not be the last element of the list because it could be added to mid-loop
            if(_appearanceAnimations[i].LastInSequence) {
                var lastAnim =  _appearanceAnimations[i];
                lastAnim.LastInSequence = false;
                _appearanceAnimations[i] = lastAnim;
                break;
            }

        // A parallel animation starts now from the current state, and only animates the vars its animate() call changed
        ImmutableAppearance? from = parallel ? current : null;
        ImmutableAppearance? changedFrom = parallel ? startAppearance ?? current : null;

        _appearanceAnimations.Add(new AppearanceAnimation(start, duration, endingAppearance, easing, flags, delay, true, from, changedFrom));
    }

    /// <summary>
    /// Ends the target appearance animation. If appearanceAnimation is null, ends all animations.
    /// </summary>
    /// <param name="appearanceAnimation">Animation to end</param>
    private void EndAppearanceAnimation(AppearanceAnimation? appearanceAnimation) {
        if (appearanceAnimation == null) {
            if (_appearanceAnimations?.Count > 0) {
                Appearance = _appearanceAnimations[^1].EndAppearance;
                _appearanceAnimations.Clear();
            }

            return;
        }

        if (_appearanceAnimations != null && _appearanceAnimations.Contains(appearanceAnimation.Value)) {
            var animation = appearanceAnimation.Value;

            if (animation.ChangedFrom != null && _appearance != null) {
                // A parallel animation leaves alone the vars it didn't animate
                using var ended = _appearance.ToMutable();

                CopyChangedVars(ended, animation.EndAppearance, animation.ChangedFrom);
                _appearance = new(ended, null);
            } else {
                _appearance = animation.EndAppearance;
            }

            _appearanceAnimations.Remove(animation);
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

    /// <param name="concludeParallel">Give parallel animations their end state and end them</param>
    private ImmutableAppearance? CalculateAnimatedAppearance(bool concludeParallel = false) {
        if (_appearanceAnimations == null || _appearanceAnimations.Count == 0 || _appearance == null) {
            _animatedAppearance = null; //null it if _appearanceAnimations is empty
            return _appearance;
        }

        _textureDirty = true; //if we have animations, we need to recalculate the texture
        _animatedAppearance = _appearance.ToMutable();
        List<AppearanceAnimation>? toRemove = null;
        List<AppearanceAnimation>? toReAdd = null;
        DateTime now = DateTime.Now;

        // The first non-parallel animation is the current step of the main sequence, the ones after it are chained to it.
        // Parallel animations apply on top of it.
        int mainIndex = _appearanceAnimations.FindIndex(animation => (animation.Flags & AnimationFlags.AnimationParallel) == 0);
        if (mainIndex != -1)
            ApplyAnimation(_appearanceAnimations[mainIndex], now, false, ref toRemove, ref toReAdd);

        for (int i = 0; i < _appearanceAnimations.Count; i++) {
            AppearanceAnimation animation = _appearanceAnimations[i];

            if ((animation.Flags & AnimationFlags.AnimationParallel) != 0)
                ApplyAnimation(animation, now, concludeParallel, ref toRemove, ref toReAdd);
        }

        if(toRemove != null)
            foreach (AppearanceAnimation animation in toRemove) {
                EndAppearanceAnimation(animation);
            }

        if(toReAdd != null)
            foreach (AppearanceAnimation animation in toReAdd) {
                _appearanceAnimations.Add(animation);
            }

        return new(_animatedAppearance, null); //one of the very few times it's okay to do this.
    }

    private void ApplyAnimation(AppearanceAnimation animation, DateTime now, bool conclude, ref List<AppearanceAnimation>? toRemove, ref List<AppearanceAnimation>? toReAdd) {
        if (now < animation.Start && !conclude)
            return; // Chained to an animation that hasn't finished yet

        float timeFactor = (conclude || animation.Duration <= TimeSpan.Zero)
            ? 1.0f
            : Math.Clamp((float)(now - animation.Start).Ticks / animation.Duration.Ticks, 0.0f, 1.0f);
        float factor = 0;
        if((animation.Easing & AnimationEasing.EaseIn) != 0)
            timeFactor /= 2.0f;
        if((animation.Easing & AnimationEasing.EaseOut) != 0)
            timeFactor = 0.5f+timeFactor/2.0f;

        switch (animation.Easing) {
            case AnimationEasing.Linear:
                factor = timeFactor;
                break;
            case AnimationEasing.Sine:
                factor = MathF.Sin(timeFactor * MathF.PI / 2);
                break;
            case AnimationEasing.Circular:
                factor = MathF.Sqrt(1 - MathF.Pow(1 - timeFactor, 2));
                break;
            case AnimationEasing.Cubic:
                factor = 1 - MathF.Pow(1-timeFactor, 3);
                break;
            case AnimationEasing.Bounce: //https://stackoverflow.com/questions/25249829/bouncing-ease-equation-in-c-sharp great match for byond behaviour
                float bounce = timeFactor*2.75f;
                if(bounce<1)
                    factor = MathF.Pow(bounce, 2);
                else if(bounce<2) {
                    bounce -= 1.5f;
                    factor = MathF.Pow(bounce, 2)+ 0.75f;
                } else if(bounce<2.5) {
                    bounce -= 2.25f;
                    factor = MathF.Pow(bounce, 2) + 0.9375f;
                } else {
                    bounce -= 2.625f;
                    factor = MathF.Pow(bounce, 2) + 0.984375f;
                }

                break;
            case AnimationEasing.Elastic: //http://www.java2s.com/example/csharp/system/easing-equation-function-for-an-elastic-exponentially-decaying-sine-w.html with d=1, s=pi/2, c=2, b = -1
                factor = MathF.Pow(2, -10 * timeFactor) * MathF.Sin((timeFactor - MathF.PI/2.0f) * (2.0f*MathF.PI/0.3f)) + 1.0f;
                break;
            case AnimationEasing.Back: //https://learn.microsoft.com/en-us/dotnet/api/system.windows.media.animation.backease?view=windowsdesktop-8.0
                factor = MathF.Pow(timeFactor, 3) - timeFactor * MathF.Sin(timeFactor * MathF.PI);
                break;
            case AnimationEasing.Quad:
                factor = 1 - MathF.Pow(1-timeFactor,2);
                break;
            case AnimationEasing.Jump:
                factor = (timeFactor < 1) ? 0 : 1;
                break;
        }

        // A parallel animation goes from where it started, and only animates the vars its animate() call changed.
        // The others go from the base appearance, which becomes each step's end appearance in turn.
        InterpolateAppearance(_animatedAppearance!, animation.From ?? _appearance!, animation.EndAppearance, animation.ChangedFrom ?? _appearance!, factor);

        if (timeFactor >= 1f) {
            toRemove ??= new();
            toRemove.Add(animation);
            if (_appearanceAnimationsLoops != 0) { //add it back to the list with the times updated
                if(_appearanceAnimationsLoops != -1 && animation.LastInSequence)
                    _appearanceAnimationsLoops -= 1;
                toReAdd ??= new();
                DateTime start;
                if((animation.Flags & AnimationFlags.AnimationParallel) != 0)
                    start = _appearanceAnimations![^1].Start; //either that's also a parallel, or its one that this should be parallel with
                else
                    start = _appearanceAnimations![^1].Start + _appearanceAnimations[^1].Duration; //if it's not parallel, it's chained
                AppearanceAnimation repeatAnimation = new AppearanceAnimation(start, animation.Duration, animation.EndAppearance, animation.Easing, animation.Flags, animation.Delay, animation.LastInSequence, animation.From, animation.ChangedFrom);
                toReAdd.Add(repeatAnimation);
            }
        }
    }

    /// <summary>
    /// Sets each var of <paramref name="result"/> that differs between <paramref name="changedFrom"/> and <paramref name="end"/>
    /// to <paramref name="factor"/> of the way from <paramref name="from"/> to <paramref name="end"/>
    /// </summary>
    private static void InterpolateAppearance(MutableAppearance result, ImmutableAppearance from, ImmutableAppearance end, ImmutableAppearance changedFrom, float factor) {
        //non-smooth animations
        /*
        dir
        icon
        icon_state
        invisibility
        maptext
        suffix
        */

        if (end.Direction != changedFrom.Direction)
            result.Direction = end.Direction;
        if (end.Icon != changedFrom.Icon)
            result.Icon = end.Icon;
        if (end.IconState != changedFrom.IconState)
            result.IconState = end.IconState;
        if (end.Invisibility != changedFrom.Invisibility)
            result.Invisibility = end.Invisibility;
        if (end.Maptext != changedFrom.Maptext)
            result.Maptext = end.Maptext;

        /* TODO suffix
        if (end.Suffix != changedFrom.Suffix)
            result.Suffix = end.Suffix;
        */

        //smooth animation properties
        /*
        alpha
        color
        glide_size
        infra_luminosity
        layer
        maptext_width, maptext_height, maptext_x, maptext_y
        luminosity
        pixel_x, pixel_y, pixel_w, pixel_z
        transform
        */

        if (end.Alpha != changedFrom.Alpha) {
            result.Alpha = (byte)Math.Clamp(((1-factor) * from.Alpha) + (factor * end.Alpha), 0, 255);
        }

        if (end.Color != changedFrom.Color) {
            result.Color = Color.FromSrgb(new Color(
                Math.Clamp(((1-factor) * from.Color.R) + (factor * end.Color.R), 0, 1),
                Math.Clamp(((1-factor) * from.Color.G) + (factor * end.Color.G), 0, 1),
                Math.Clamp(((1-factor) * from.Color.B) + (factor * end.Color.B), 0, 1),
                Math.Clamp(((1-factor) * from.Color.A) + (factor * end.Color.A), 0, 1)
            ));
        }

        if (!end.ColorMatrix.Equals(changedFrom.ColorMatrix)){
            ColorMatrix.Interpolate(in from.ColorMatrix, in end.ColorMatrix, factor, out result.ColorMatrix);
        }

        if (!end.GlideSize.Equals(changedFrom.GlideSize)) {
            result.GlideSize = ((1-factor) * from.GlideSize) + (factor * end.GlideSize);
        }

        /* TODO infraluminosity
        if (end.InfraLuminosity != changedFrom.InfraLuminosity) {
            result.InfraLuminosity = ((1-factor) * from.InfraLuminosity) + (factor * end.InfraLuminosity);
        }
        */

        if (!end.Layer.Equals(changedFrom.Layer)) {
            result.Layer = ((1-factor) * from.Layer) + (factor * end.Layer);
        }

        /* TODO luminosity
        if (end.Luminosity != changedFrom.Luminosity) {
            result.Luminosity = ((1-factor) * from.Luminosity) + (factor * end.Luminosity);
        }
        */

        if (end.MaptextSize != changedFrom.MaptextSize) {
            Vector2 newMaptextSize = Vector2.Lerp(from.MaptextSize, end.MaptextSize, factor);

            result.MaptextSize = (Vector2i)newMaptextSize;
        }

        if (end.MaptextOffset != changedFrom.MaptextOffset) {
            Vector2 newMaptextOffset = Vector2.Lerp(from.MaptextOffset, end.MaptextOffset, factor);

            result.MaptextOffset = (Vector2i)newMaptextOffset;
        }

        if (end.PixelOffset != changedFrom.PixelOffset) {
            Vector2 newPixelOffset = Vector2.Lerp(from.PixelOffset, end.PixelOffset, factor);

            result.PixelOffset = (Vector2i)newPixelOffset;
        }

        if (end.PixelOffset2 != changedFrom.PixelOffset2) {
            Vector2 newPixelOffset = Vector2.Lerp(from.PixelOffset2, end.PixelOffset2, factor);

            result.PixelOffset2 = (Vector2i)newPixelOffset;
        }

        if (!end.Transform.SequenceEqual(changedFrom.Transform)) {
            for (int i = 0; i < 6; i++)
                result.Transform[i] = (1.0f-factor)*from.Transform[i] + (factor * end.Transform[i]);
        }
    }

    /// <summary>
    /// Sets each var of <paramref name="result"/> that differs between <paramref name="changedFrom"/> and <paramref name="end"/> to its end value
    /// </summary>
    private static void CopyChangedVars(MutableAppearance result, ImmutableAppearance end, ImmutableAppearance changedFrom) {
        if (end.Direction != changedFrom.Direction)
            result.Direction = end.Direction;
        if (end.Icon != changedFrom.Icon)
            result.Icon = end.Icon;
        if (end.IconState != changedFrom.IconState)
            result.IconState = end.IconState;
        if (end.Invisibility != changedFrom.Invisibility)
            result.Invisibility = end.Invisibility;
        if (end.Maptext != changedFrom.Maptext)
            result.Maptext = end.Maptext;
        if (end.Alpha != changedFrom.Alpha)
            result.Alpha = end.Alpha;
        if (end.Color != changedFrom.Color)
            result.Color = end.Color;
        if (!end.ColorMatrix.Equals(changedFrom.ColorMatrix))
            result.ColorMatrix = end.ColorMatrix;
        if (!end.GlideSize.Equals(changedFrom.GlideSize))
            result.GlideSize = end.GlideSize;
        if (!end.Layer.Equals(changedFrom.Layer))
            result.Layer = end.Layer;
        if (end.MaptextSize != changedFrom.MaptextSize)
            result.MaptextSize = end.MaptextSize;
        if (end.MaptextOffset != changedFrom.MaptextOffset)
            result.MaptextOffset = end.MaptextOffset;
        if (end.PixelOffset != changedFrom.PixelOffset)
            result.PixelOffset = end.PixelOffset;
        if (end.PixelOffset2 != changedFrom.PixelOffset2)
            result.PixelOffset2 = end.PixelOffset2;
        if (!end.Transform.SequenceEqual(changedFrom.Transform)) {
            for (int i = 0; i < 6; i++)
                result.Transform[i] = end.Transform[i];
        }
    }

    private void UpdateIcon() {
        DirtyTexture();

        if (Appearance == null) {
            DMI = null;
            return;
        }

        if (Appearance.Icon == null) {
            DMI = null;
        } else {
            IoCManager.Resolve<IDreamResourceManager>().LoadResourceAsync<DMIResource>(Appearance.Icon.Value, dmi => {
                if (dmi.Id != Appearance.Icon) return; //Icon changed while resource was loading
                dmi.OnUpdateCallbacks.Add(DirtyTexture);
                DMI = dmi;
                _animationFrame = 0;
                _animationComplete = false;
            });
        }

        Overlays.Clear();
        foreach (var overlayAppearance in Appearance.Overlays) {
            DreamIcon overlay = new DreamIcon(renderTargetPool, interfaceManager, gameTiming, clyde, appearanceSystem, overlayAppearance.MustGetId(), _direction, _iconState);
            overlay.SizeChanged += CheckSizeChange;

            Overlays.Add(overlay);
        }

        Underlays.Clear();
        foreach (var underlayAppearance in Appearance.Underlays) {
            DreamIcon underlay = new DreamIcon(renderTargetPool, interfaceManager, gameTiming, clyde, appearanceSystem, underlayAppearance.MustGetId(), _direction, _iconState);
            underlay.SizeChanged += CheckSizeChange;

            Underlays.Add(underlay);
        }
    }

    /// <summary>
    /// Perform a full (slower) render of this icon's texture, including filters and color
    /// </summary>
    /// <remarks>In a separate method to avoid closure allocations when not executed</remarks>
    /// <returns>The final texture</returns>
    [SuppressMessage("ReSharper", "AccessToModifiedClosure")] // RenderInRenderTarget executes immediately, shouldn't be an issue
    private IRenderTexture FullRenderTexture(DreamViewOverlay viewOverlay, DrawingHandleWorld handle, RendererMetaData iconMetaData, Texture frame) {
        Vector2 requiredRenderSpace = frame.Size;
        foreach (var filter in iconMetaData.MainIcon!.Appearance!.Filters) {
            var requiredSpace = filter.CalculateRequiredRenderSpace(frame.Size,
                renderSource => viewOverlay.RenderSourceLookup.GetValueOrDefault(renderSource)?.Size ?? new(0, 0));

            requiredRenderSpace = Vector2.Max(requiredRenderSpace, requiredSpace);
        }

        var ping = renderTargetPool.Rent((Vector2i)requiredRenderSpace);
        var pong = renderTargetPool.Rent(ping.Size);

        handle.RenderInRenderTarget(pong, () => {
            //we can use the color matrix shader here, since we don't need to blend
            //also because blend mode is none, we don't need to clear
            var colorMatrix = iconMetaData.ColorMatrixToApply;

            ShaderInstance colorShader = DreamViewOverlay.ColorInstance.Duplicate();
            colorShader.SetParameter("colorMatrix", colorMatrix.GetMatrix4());
            colorShader.SetParameter("offsetVector", colorMatrix.GetOffsetVector());
            colorShader.SetParameter("isPlaneMaster",iconMetaData.IsPlaneMaster);
            handle.UseShader(colorShader);

            handle.SetTransform(DreamViewOverlay.CreateRenderTargetFlipMatrix(pong.Size, (pong.Size/2 - frame.Size/2)));
            handle.DrawTextureRect(frame, new Box2(Vector2.Zero, frame.Size));
        }, Color.Black.WithAlpha(0));

        foreach (DreamFilter filterId in iconMetaData.MainIcon!.Appearance!.Filters) {
            ShaderInstance s = appearanceSystem.GetFilterShader(filterId, viewOverlay.RenderSourceLookup);

            handle.RenderInRenderTarget(ping, () => {
                handle.UseShader(s);

                // Technically this should be ping.Size, but they are the same size so avoid the extra closure alloc
                handle.SetTransform(DreamViewOverlay.CreateRenderTargetFlipMatrix(pong.Size, Vector2.Zero));
                handle.DrawTextureRect(pong.Texture, new Box2(Vector2.Zero, pong.Size));
            }, Color.Black.WithAlpha(0));

            // The blur filter runs a more performant two passes
            if (filterId.FilterType == "blur") {
                s = appearanceSystem.GetFilterShader(filterId with {FilterType = "blur_vertical"}, viewOverlay.RenderSourceLookup);
                (ping, pong) = (pong, ping);

                handle.RenderInRenderTarget(ping, () => {
                    handle.UseShader(s);

                    // Technically this should be ping.Size, but they are the same size so avoid the extra closure alloc
                    handle.SetTransform(DreamViewOverlay.CreateRenderTargetFlipMatrix(pong.Size, Vector2.Zero));
                    handle.DrawTextureRect(pong.Texture, new Box2(Vector2.Zero, pong.Size));
                }, Color.Black.WithAlpha(0));
            }

            (ping, pong) = (pong, ping);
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

    private struct AppearanceAnimation(DateTime start, TimeSpan duration, ImmutableAppearance endAppearance, AnimationEasing easing, AnimationFlags flags, int delay, bool lastInSequence,
            ImmutableAppearance? from = null, ImmutableAppearance? changedFrom = null) {
        public readonly DateTime Start = start;
        public readonly TimeSpan Duration = duration;
        public readonly ImmutableAppearance EndAppearance = endAppearance;
        public readonly AnimationEasing Easing = easing;
        public readonly AnimationFlags Flags = flags;
        public readonly int Delay = delay;
        public bool LastInSequence = lastInSequence;

        /// <summary>The appearance to animate from, instead of the icon's base appearance</summary>
        public readonly ImmutableAppearance? From = from;

        /// <summary>If set, only the vars that differ between this and <see cref="EndAppearance"/> are animated</summary>
        public readonly ImmutableAppearance? ChangedFrom = changedFrom;
    }
}
