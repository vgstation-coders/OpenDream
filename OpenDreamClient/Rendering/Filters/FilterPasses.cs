using System.Linq;
using OpenDreamClient.Resources;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;

namespace OpenDreamClient.Rendering.Filters;

/// <summary>
/// What a filter, or some that are drawn at once, is drawn with: one or more shaders in turn. Each is given what the one before
/// it made.
/// </summary>
public sealed class FilterPasses : IDisposable {
    /// <summary>In turn. None if the filter changes nothing.</summary>
    public readonly List<Pass> Passes = new();

    /// <summary>
    /// The picture this makes can change while the filter doesn't: it uses a render_source, or its icon hasn't loaded yet
    /// </summary>
    public bool CanChange => Passes.Count > 0 && (!string.IsNullOrEmpty(_renderSource) || _isIconLoading);

    private readonly DreamFilter _filter;
    private readonly FilterGroup _group;
    private readonly IPrototypeManager _prototypeManager;
    private readonly string? _renderSource;
    private readonly int _iconId;

    private DMIResource? _icon;
    private bool _isIconLoading;
    private Vector2i _iconSize;
    private int _reach; // How far around a pixel its shaders look for what to draw there
    private Vector2i _swing; // How far a wave or ripple can move a pixel

    public FilterPasses(FilterGroup group, IPrototypeManager prototypeManager) {
        _group = group;
        _filter = group.First;
        _prototypeManager = prototypeManager;
        (_renderSource, _iconId) = _filter switch {
            DreamFilterAlpha alpha => (alpha.RenderSource, alpha.Icon),
            DreamFilterDisplace displace => (displace.RenderSource, displace.Icon),
            DreamFilterLayer layer => (layer.RenderSource, layer.Icon),
            _ => (null, 0)
        };

        AddPasses();
    }

    public void Dispose() {
        foreach (var pass in Passes)
            pass.Shader.Dispose();
    }

    /// <summary>
    /// Finds the icon or render_source the filter uses. For every time it's drawn, as another render target can have the
    /// render_source each frame.
    /// </summary>
    public void UpdateIcon(IDreamResourceManager resourceManager, Dictionary<string, IRenderTexture> renderSourceLookup) {
        if (_renderSource == null || Passes.Count == 0)
            return;

        var shader = Passes[0].Shader;
        if (_renderSource != string.Empty && renderSourceLookup.TryGetValue(_renderSource, out var renderSource)) {
            _iconSize = renderSource.Size;
            shader.SetParameter("icon", renderSource.Texture);
            shader.SetParameter("iconRegion", new Vector4(0, 0, _iconSize.X, _iconSize.Y));
            shader.SetParameter("iconIsRendered", true);
            return;
        }

        if (_iconId != 0 && _icon == null && !_isIconLoading) {
            _isIconLoading = true;
            resourceManager.LoadResourceAsync<DMIResource>(_iconId, icon => {
                _icon = icon;
                _isIconLoading = false;
            });
        }

        shader.SetParameter("iconIsRendered", false);
        if (_icon?.GetState(null)?.GetFrames(AtomDirection.South) is { Length: > 0 } frames) { // As in BYOND, it stays on the first
            var region = frames[0].SubRegion;
            var height = frames[0].SourceTexture.Height;

            _iconSize = _icon.IconSize;
            shader.SetParameter("icon", frames[0].SourceTexture);
            shader.SetParameter("iconRegion", new Vector4(region.Left, height - region.Bottom, region.Right, height - region.Top));
        } else {
            _iconSize = Vector2i.Zero;
            shader.SetParameter("icon", Texture.Transparent);
            shader.SetParameter("iconRegion", Vector4.Zero);
        }
    }

    /// <summary>
    /// Sets what depends on where it's drawn. For every time it's drawn, as sprites with the same filters share this.
    /// </summary>
    /// <param name="space">How much room there is for the picture before it, see <see cref="GetSpace"/></param>
    /// <param name="iconSize">The size of the icon that has the filter</param>
    public void Prepare(Box2i space, Vector2i iconSize) {
        if (Passes.Count == 0)
            return;

        var shader = Passes[0].Shader;
        var iconMiddle = (Vector2)iconSize / 2;

        switch (_filter) {
            case DreamFilterLayer layer: {
                var transform = layer.Transform * Matrix3x2.CreateTranslation(GetLayerOffset(layer, iconSize));
                if (!Matrix3x2.Invert(transform, out var inverse))
                    inverse = new Matrix3x2(0, 0, 0, 0, float.MaxValue, float.MaxValue); // Too thin to see

                shader.SetParameter("inverseRows", new Vector4(inverse.M11, inverse.M21, inverse.M12, inverse.M22));
                shader.SetParameter("inverseOffset", inverse.Translation);
                break;
            }
            case DreamFilterWave or DreamFilterRipple:
                shader.SetParameter("space", new Vector4(space.Left - iconMiddle.X, space.Bottom - iconMiddle.Y, space.Right - iconMiddle.X, space.Top - iconMiddle.Y));
                if (_filter is DreamFilterWave)
                    shader.SetParameter("gradients", GetWaveGradients(space));
                break;
        }
    }

    /// <summary>
    /// How much room there is for the picture after this filter. As in BYOND, a filter only makes it bigger if it needs that,
    /// and the next one can't draw outside of it.
    /// </summary>
    /// <param name="space">How much there was before it, in pixels from the bottom left of the icon</param>
    /// <param name="iconSize">The size of the icon that has the filter</param>
    public Box2i GetSpace(Box2i space, Vector2i iconSize) {
        switch (_filter) {
            case DreamFilterAlpha alpha when (alpha.Flags & MaskSwap) != 0:
                return space.Union(Box2i.FromDimensions((iconSize - _iconSize) / 2, _iconSize));
            case DreamFilterBlur or DreamFilterOutline { Size: >= 0 }:
                return space.Enlarged(_reach);
            case DreamFilterDropShadow { Size: >= 0 } shadow:
                return space.Union(Move(space, new Vector2(shadow.X, shadow.Y))).Enlarged(_reach);
            case DreamFilterLayer { BlendMode: (float)BlendMode.Multiply or (float)BlendMode.InsertOverlay }: // Only shows on the picture
                return space;
            case DreamFilterLayer layer when _iconSize != Vector2i.Zero:
                return space.Union(GetLayerBox(layer, iconSize));
            case DreamFilterWave wave when !FilterGroup.IsBounded(wave.Flags):
            case DreamFilterRipple ripple when !FilterGroup.IsBounded(ripple.Flags):
                return Enlarge(space, _swing);
            default:
                return space;
        }
    }

    /// <summary>
    /// Where there can be something to see after this filter
    /// </summary>
    /// <param name="filled">Where there can be before it</param>
    /// <param name="space">How much room there was before it, see <see cref="GetSpace"/></param>
    /// <param name="iconSize">The size of the icon that has the filter</param>
    public Box2i GetFilled(Box2i filled, Box2i space, Vector2i iconSize) {
        var spaceAfter = GetSpace(space, iconSize);

        switch (_filter) {
            case DreamFilterAlpha alpha when (alpha.Flags & (MaskInverse | MaskSwap)) == 0:
                return filled.Intersect(Move(GetIconBox(iconSize), new Vector2(alpha.X, alpha.Y)));
            case DreamFilterAlpha alpha when (alpha.Flags & MaskSwap) != 0:
            case DreamFilterColor color when !color.Color.KeepsVisibility():
                return spaceAfter;
            case DreamFilterDisplace displace:
                return filled.Enlarged((int)MathF.Ceiling(MathF.Abs(displace.Size))).Intersect(space);
            case DreamFilterBloom:
                return filled.Enlarged(_reach).Intersect(space);
            case DreamFilterWave or DreamFilterRipple:
                return Enlarge(filled, _swing).Intersect(spaceAfter);
            default:
                return GetSpace(filled, iconSize).Intersect(spaceAfter);
        }
    }

    /// <summary>
    /// Which part of the picture before this filter it needs
    /// </summary>
    /// <param name="needed">The part of the picture after it that's needed</param>
    public Box2i GetNeeded(Box2i needed) => _filter switch {
        DreamFilterAlpha alpha when (alpha.Flags & MaskSwap) != 0 => needed.Union(Move(needed, new Vector2(-alpha.X, -alpha.Y))),
        DreamFilterDisplace displace => needed.Enlarged((int)MathF.Ceiling(MathF.Abs(displace.Size)) + 1),
        DreamFilterDropShadow shadow => needed.Union(Move(needed.Enlarged(_reach), new Vector2(-shadow.X, -shadow.Y))),
        DreamFilterWave or DreamFilterRipple => Enlarge(needed, _swing + Vector2i.One),
        _ => needed.Enlarged(_reach)
    };

    /// <summary>
    /// Where its shaders have something to draw for each other
    /// </summary>
    /// <param name="filled">Where there can be something to see before it</param>
    /// <param name="needed">The part of the picture after it that's needed</param>
    public Box2i GetWorkingSpace(Box2i filled, Box2i needed) {
        if (Passes.Count < 2)
            return needed;

        var offset = (_filter is DreamFilterDropShadow shadow) ? new Vector2(shadow.X, shadow.Y) : Vector2.Zero;
        filled = filled.Enlarged(_reach);
        needed = needed.Enlarged(_reach);
        return filled.Union(Move(filled, offset)).Intersect(needed.Union(Move(needed, -offset)));
    }

    private Box2i GetIconBox(Vector2i iconSize) => Box2i.FromDimensions((iconSize - _iconSize) / 2, _iconSize).Enlarged(1);

    /// <returns>Where the layer filter's x and y put its icon, from the middle of the one that has the filter</returns>
    private Vector2 GetLayerOffset(DreamFilterLayer layer, Vector2i iconSize) {
        // It's on whole pixels, counted from the top left
        var space = iconSize - _iconSize;

        return new Vector2(
            MathF.Truncate(layer.X) - (space.X % 2 != 0 ? 0.5f : 0f),
            MathF.Truncate(layer.Y) + (space.Y % 2 != 0 ? 0.5f : 0f)
        );
    }

    private Box2i GetLayerBox(DreamFilterLayer layer, Vector2i iconSize) {
        var transform = layer.Transform;
        var middle = Vector2.Transform(GetLayerOffset(layer, iconSize), transform) + (Vector2)iconSize / 2; // As if it were moved first
        var half = (Vector2)_iconSize / 2;
        var reach = new Vector2(
            MathF.Abs(transform.M11) * half.X + MathF.Abs(transform.M21) * half.Y,
            MathF.Abs(transform.M12) * half.X + MathF.Abs(transform.M22) * half.Y
        );

        // Not quite whole pixels are due to rounding
        return Clamp(
            new Vector2(MathF.Floor(middle.X - reach.X + 0.01f), MathF.Floor(middle.Y - reach.Y + 0.01f)),
            new Vector2(MathF.Ceiling(middle.X + reach.X - 0.01f), MathF.Ceiling(middle.Y + reach.Y - 0.01f))
        );
    }

    private static Box2i Move(Box2i box, Vector2 offset) => Clamp(
        new Vector2(box.Left + MathF.Floor(offset.X), box.Bottom + MathF.Floor(offset.Y)),
        new Vector2(box.Right + MathF.Ceiling(offset.X), box.Top + MathF.Ceiling(offset.Y))
    );

    private static Box2i Clamp(Vector2 bottomLeft, Vector2 topRight) {
        return new((Vector2i)ClampCorner(bottomLeft), (Vector2i)ClampCorner(topRight));

        static Vector2 ClampCorner(Vector2 corner) => Vector2.Clamp(corner, new Vector2(-MaxDistance), new Vector2(MaxDistance));
    }

    private static Box2i Enlarge(Box2i box, Vector2i size) => new(box.Left - size.X, box.Bottom - size.Y, box.Right + size.X, box.Top + size.Y);

    /// <summary>
    /// How much wider BYOND's filters make a picture at a time to make it <paramref name="size"/> pixels wider on every side.
    /// Each step takes in the pixels that far away, so they grow with the picture. Big ones end in two of the same size
    /// rather than a big and a small one, except in the square outline.
    /// </summary>
    /// <param name="size">In pixels. Nothing happens if it isn't more than 0.</param>
    /// <param name="isSquare">Without rounding off the corners</param>
    public static IEnumerable<float> GetWidening(float size, bool isSquare = false) {
        var step = 1f;
        for (size = MathF.Min(size, MaxWidening); size > 0.0001f; size -= step, step *= isSquare ? 2f : 1.75f) {
            if (step >= size) {
                yield return size;
                yield break;
            }

            if (!isSquare && step > 2f && size < step * 2f) {
                yield return size / 2f;
                yield return size / 2f;
                yield break;
            }

            yield return step;
        }
    }

    private const int MaskInverse = 1, MaskSwap = 2, FilterOverlay = 1, FilterUnderlay = 2, OutlineSquare = 2, WaveSideways = 1;
    private const float MaxWidening = 100f, MaxSwing = 100f;

    /// <summary>How far from the icon a filter can draw, in pixels. No texture can be much bigger.</summary>
    private const float MaxDistance = 4096f;

    private void AddPasses() {
        switch (_filter) {
            case DreamFilterAlpha alpha: {
                var shader = Add("alpha");
                shader.SetParameter("iconOffset", new Vector2(alpha.X, alpha.Y));
                shader.SetParameter("flags", (int)alpha.Flags & 3);
                break;
            }
            case DreamFilterDisplace { Size: 0 }: // Even with FILTER_OVERLAY, which would draw the picture over itself
                break;
            case DreamFilterDisplace displace: {
                var shader = Add("displace");
                shader.SetParameter("iconOffset", new Vector2(displace.X, displace.Y));
                shader.SetParameter("size", displace.Size);
                shader.SetParameter("isOverlaid", ((int)displace.Flags & FilterOverlay) != 0);
                break;
            }
            case DreamFilterColor color: {
                //Since SWSL doesn't support 4x5 matrices, we need to get a bit silly.
                var shader = Add("color");
                shader.SetParameter("colorMatrix", color.Color.GetMatrix4());
                shader.SetParameter("offsetVector", color.Color.GetOffsetVector());
                shader.SetParameter("isRendered", true); // By DreamIcon.FullRenderTexture()
                //TODO: Support the alternative colour mappings.
                break;
            }
            case DreamFilterBlur blur:
                AddBlur(blur.Size);
                break;
            case DreamFilterOutline { Size: < 0 } outline: // On the picture's edge instead of around it
                AddShadow(Vector2.Zero, outline.Color, isInset: true);
                AddWidening(-outline.Size);
                AddShadowComposite(isInset: true);
                break;
            case DreamFilterOutline outline:
                foreach (var step in GetWidening(outline.Size, ((int)outline.Flags & OutlineSquare) != 0)) {
                    var shader = Add("outline");
                    shader.SetParameter("widening", step);
                    shader.SetParameter("color", ToVector(outline.Color));
                    shader.SetParameter("flags", (int)outline.Flags & 3);
                    _reach += (int)MathF.Ceiling(step);
                }

                break;
            case DreamFilterDropShadow shadow: {
                var isInset = shadow.Size < 0;

                AddWidening(shadow.Offset);
                AddShadow(new Vector2(shadow.X, shadow.Y), shadow.Color, isInset);
                AddBlur(shadow.Size);
                AddShadowComposite(isInset);
                break;
            }
            case DreamFilterGreyscale:
                Add("greyscale");
                break;
            case DreamFilterLayer layer: {
                var isBelow = ((int)layer.Flags & (FilterOverlay | FilterUnderlay)) == FilterUnderlay;
                var blendMode = (BlendMode)layer.BlendMode;
                if (isBelow && blendMode is BlendMode.Multiply or BlendMode.InsertOverlay) // Nothing changes in BYOND
                    break;

                var shader = Add("layer");
                shader.SetParameter("iconOffset", Vector2.Zero); // See Prepare()
                shader.SetParameter("colorMatrix", layer.Color.GetMatrix4());
                shader.SetParameter("offsetVector", layer.Color.GetOffsetVector());
                shader.SetParameter("isMatrix", !layer.Color.IsPlainColor());
                shader.SetParameter("alpha", layer.Alpha);
                shader.SetParameter("isBelow", isBelow);
                shader.SetParameter("blendMode", (int)blendMode);
                break;
            }
            case DreamFilterWave:
                AddWaves();
                break;
            case DreamFilterRipple:
                AddRipples();
                break;
            case DreamFilterBloom bloom:
                AddBloom(bloom);
                break;

            // TODO: angular_blur, motion_blur, radial_blur, rays
        }
    }

    private void AddWidening(float size) {
        foreach (var step in GetWidening(size)) {
            Add("widen").SetParameter("widening", step);
            _reach += (int)MathF.Ceiling(step);
        }
    }

    /// <summary>
    /// Makes the shadow of a picture, or with <paramref name="isInset"/>, of everything around it
    /// </summary>
    private void AddShadow(Vector2 offset, Color color, bool isInset) {
        var shader = Add("drop_shadow");

        shader.SetParameter("shadowOffset", offset);
        shader.SetParameter("color", ToVector(color));
        shader.SetParameter("isInset", isInset);
    }

    /// <summary>
    /// Puts the shadow below the picture, or with <paramref name="isInset"/>, on it
    /// </summary>
    private void AddShadowComposite(bool isInset) {
        Add("drop_shadow_composite", needsPicture: true).SetParameter("isInset", isInset);
    }

    private void AddWaves() {
        var directions = new Vector2[FilterGroup.MaxCount];
        var offsets = new float[FilterGroup.MaxCount];
        var swing = Vector2.Zero;
        var count = 0;

        foreach (var (wave, period) in GetWaves()) {
            var direction = period / period.Length() * wave.Size;
            if (((int)wave.Flags & WaveSideways) != 0)
                direction = new Vector2(direction.Y, -direction.X);

            directions[count] = direction;
            offsets[count] = wave.Offset;
            swing += Vector2.Abs(direction);
            count++;
        }

        if (count == 0)
            return;

        var shader = Add("wave");
        shader.SetParameter("directions", directions);
        shader.SetParameter("offsets", offsets);
        shader.SetParameter("count", count);
        shader.SetParameter("isBounded", FilterGroup.IsBounded(((DreamFilterWave)_filter).Flags));
        SetSwing(swing);
    }

    /// <summary>
    /// How much of a wave's period there is to a pixel. BYOND stretches the waves by as much as they make the picture bigger.
    /// </summary>
    private Vector2[] GetWaveGradients(Box2i space) {
        var gradients = new Vector2[FilterGroup.MaxCount];
        var size = Vector2.Max(space.Size, Vector2.One);
        var stretch = FilterGroup.IsBounded(((DreamFilterWave)_filter).Flags) ? Vector2.One : (size + (Vector2)_swing * 2) / size;
        var count = 0;

        foreach (var (_, period) in GetWaves())
            gradients[count++] = period / period.LengthSquared() * stretch;

        return gradients;
    }

    /// <summary>
    /// The waves that do something, with how far and in which direction it is from one crest to the next
    /// </summary>
    private IEnumerable<(DreamFilterWave Wave, Vector2 Period)> GetWaves() {
        foreach (var filter in _group.Filters) {
            var wave = (DreamFilterWave)filter;
            var period = new Vector2(wave.X, wave.Y);

            if (wave.Size != 0 && period != Vector2.Zero)
                yield return (wave, period);
        }
    }

    private void AddRipples() {
        var middles = new Vector2[FilterGroup.MaxCount];
        var rings = new Vector2[FilterGroup.MaxCount];
        var strengths = new Vector2[FilterGroup.MaxCount];
        var swing = 0f;
        var count = 0;

        foreach (var filter in _group.Filters) {
            var ripple = (DreamFilterRipple)filter;
            if (ripple.Size == 0 || ripple.Repeat <= 0 || ripple.Falloff < 0)
                continue;

            middles[count] = new Vector2(ripple.X, ripple.Y);
            rings[count] = new Vector2(ripple.Radius, ripple.Repeat);
            strengths[count] = new Vector2(ripple.Size, ripple.Falloff);
            swing += MathF.Abs(ripple.Size);
            count++;
        }

        if (count == 0)
            return;

        var shader = Add("ripple");
        shader.SetParameter("middles", middles);
        shader.SetParameter("rings", rings);
        shader.SetParameter("strengths", strengths);
        shader.SetParameter("count", count);
        shader.SetParameter("isBounded", FilterGroup.IsBounded(((DreamFilterRipple)_filter).Flags));
        SetSwing(new Vector2(swing));
    }

    private void SetSwing(Vector2 swing) {
        swing = Vector2.Min(swing, new Vector2(MaxSwing));
        _swing = new Vector2i((int)MathF.Ceiling(swing.X - 0.0001f), (int)MathF.Ceiling(swing.Y - 0.0001f));
    }

    private void AddBloom(DreamFilterBloom bloom) {
        var alpha = bloom.Threshold.A;
        if (alpha == 0 || (bloom.Size <= 0 && bloom.Offset <= 0))
            return;

        Add("bloom").SetParameter("threshold", ToVector(bloom.Threshold));
        AddWidening(bloom.Offset);
        AddBlur(MathF.Max(bloom.Size, 0));

        var composite = Add("bloom_composite", needsPicture: true);
        composite.SetParameter("threshold", ToVector(bloom.Threshold));
        composite.SetParameter("alpha", alpha);
    }

    private void AddBlur(float size) {
        foreach (var kernel in BlurKernel.Split(size)) {
            AddBlurPass(kernel, Vector2.UnitX);
            AddBlurPass(kernel, Vector2.UnitY);

            _reach += kernel.Reach;
        }
    }

    private void AddBlurPass(BlurKernel kernel, Vector2 direction) {
        var shader = Add("blur");

        // A shader's array is set as a whole
        var weights = new float[BlurKernel.MaxWeights];
        kernel.Weights.CopyTo(weights, 0);

        shader.SetParameter("weights", weights);
        shader.SetParameter("taps", kernel.Weights.Length);
        shader.SetParameter("spread", direction * kernel.Spread);
    }

    private ShaderInstance Add(string shaderId, bool needsPicture = false) {
        var shader = _prototypeManager.Index<ShaderPrototype>(shaderId).InstanceUnique();

        Passes.Add(new(shader, needsPicture));
        return shader;
    }

    /// <summary>
    /// The shaders get colors as they are. The engine would make a <see cref="Color"/> linear.
    /// </summary>
    private static Vector4 ToVector(Color color) => new(color.R, color.G, color.B, color.A);

    /// <param name="Shader">What to draw it with</param>
    /// <param name="NeedsPicture">Its "picture" is what there was before this filter</param>
    public readonly record struct Pass(ShaderInstance Shader, bool NeedsPicture);
}
