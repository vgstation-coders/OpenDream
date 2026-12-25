using System.Linq;
using OpenDreamClient.Resources;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;

namespace OpenDreamClient.Rendering.Filters;

/// <summary>
/// What a filter is drawn with: one or more shaders in turn. Each is given what the one before it made.
/// </summary>
public sealed class FilterPasses : IDisposable {
    /// <summary>In turn. None if the filter changes nothing.</summary>
    public readonly List<Pass> Passes = new();

    /// <summary>
    /// The picture this makes can change while the filter doesn't: it uses a render_source, or its icon hasn't loaded yet
    /// </summary>
    public bool CanChange => Passes.Count > 0 && (!string.IsNullOrEmpty(_renderSource) || _isIconLoading);

    private readonly DreamFilter _filter;
    private readonly IPrototypeManager _prototypeManager;
    private readonly string? _renderSource;
    private readonly int _iconId;

    private DMIResource? _icon;
    private bool _isIconLoading;
    private Vector2i _iconSize;
    private int _reach; // How far around a pixel its shaders look for what to draw there

    public FilterPasses(DreamFilter filter, IPrototypeManager prototypeManager) {
        _filter = filter;
        _prototypeManager = prototypeManager;
        (_renderSource, _iconId) = filter switch {
            DreamFilterAlpha alpha => (alpha.RenderSource, alpha.Icon),
            DreamFilterDisplace displace => (displace.RenderSource, displace.Icon),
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
                var cast = space.Enlarged(_reach);

                return space.Union(new Box2i(
                    cast.Left + (int)MathF.Floor(shadow.X), cast.Bottom + (int)MathF.Floor(shadow.Y),
                    cast.Right + (int)MathF.Ceiling(shadow.X), cast.Top + (int)MathF.Ceiling(shadow.Y)
                ));
            default:
                return space;
        }
    }

    /// <summary>
    /// How big the render targets for this filter have to be, with the icon in their middle
    /// </summary>
    /// <param name="space">How much room there was before it, see <see cref="GetSpace"/></param>
    /// <param name="iconSize">The size of the icon that has the filter</param>
    public Vector2i GetRenderSpace(Box2i space, Vector2i iconSize) {
        var needed = GetSpace(space, iconSize).Union(space.Enlarged(_reach));

        return iconSize + new Vector2i(
            Math.Max(-needed.Left, needed.Right - iconSize.X),
            Math.Max(-needed.Bottom, needed.Top - iconSize.Y)
        ) * 2;
    }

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

    private const int MaskSwap = 2, FilterOverlay = 1, OutlineSquare = 2;
    private const float MaxWidening = 100f;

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

            // TODO: angular_blur, bloom, layer, motion_blur, radial_blur, rays, ripple, wave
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
