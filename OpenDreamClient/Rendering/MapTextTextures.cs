using Robust.Client.Graphics;
using Robust.Shared.Prototypes;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Maptext drawn into textures, kept while the maptext stays on screen so it's only drawn again when it changes.
/// Also keeps the layouts of maptext that's drawn at the resolution of the screen instead.
/// </summary>
/// <remarks>
/// Each texture takes three passes, on the GPU: the text into one render target, its outlined glyphs (in their outline colors) into another,
/// then the maptext shader puts the two together. Every pixel within the outline's width of a pixel the outlined text covers at least
/// <see cref="OutlineThreshold"/> becomes fully opaque outline, like BYOND's crisp outlines, and the text is drawn over it.
/// </remarks>
/// <param name="glyphShader">Draws glyphs onto a render target, as it does icons</param>
public sealed class MapTextTextures(MapTextRenderer renderer, RenderTargetPool renderTargetPool, IPrototypeManager prototypeManager,
    ShaderInstance glyphShader) {
    /// <summary>The widest outline drawn. The shader has room for the pixels within 3px.</summary>
    public const int MaxOutlineWidth = 3;

    /// <summary>The coverage that makes a pixel part of the text an outline goes around</summary>
    public const float OutlineThreshold = 0.3f;

    /// <summary>
    /// The text's coverage is raised to this power, which makes thin anti-aliased strokes more solid: a stroke half covering
    /// a pixel draws it 66% opaque. BYOND's small fonts aren't anti-aliased, so their 1px strokes are fully opaque. With this
    /// power, text in the sizes games use comes out about as bold as in BYOND 516.
    /// </summary>
    public const float CoverageExponent = 0.6f;

    /// <summary>Maptext that hasn't been drawn for this many frames has its texture freed</summary>
    private const int UnusedFramesKept = 30;

    private const int MaxOutlineOffsets = 48; // The length of the shader's outlineOffsets array

    private static readonly Vector2[][] OutlineOffsetsByWidth = new Vector2[MaxOutlineWidth + 1][];

    private readonly record struct Key(string Maptext, Vector2i Size, MapTextDefaults Defaults);

    private sealed class Entry(IRenderTexture texture) {
        public readonly IRenderTexture Texture = texture;
        public readonly TextureLayers Layers = TextureLayers.Unknown();
        public int LastUsedFrame;
    }

    private readonly ShaderInstance _shader = prototypeManager.Index<ShaderPrototype>("maptext").InstanceUnique();
    private readonly Dictionary<Key, Entry> _textures = new();
    private readonly Dictionary<Key, (Vector2i Size, int LastUsedFrame)> _lineSizes = new();
    private readonly Dictionary<(Key Key, float Scale), (MapTextScreenLayout? Layout, int LastUsedFrame)> _screenLayouts = new();
    private readonly List<Key> _expired = new();
    private readonly List<(Key, float)> _expiredLayouts = new();
    private int _frame;

    static MapTextTextures() {
        for (var width = 0; width <= MaxOutlineWidth; width++)
            OutlineOffsetsByWidth[width] = OutlineOffsets(width);
    }

    /// <summary>The maptext drawn in a box of the given size, drawing it if it wasn't already</summary>
    /// <param name="layers">Remembers which of the texture's pixels show</param>
    public Texture GetTexture(DrawingHandleWorld handle, string maptext, Vector2i size, MapTextDefaults defaults, out TextureLayers layers) {
        var key = new Key(maptext, size, defaults);
        if (!_textures.TryGetValue(key, out var entry)) {
            entry = new Entry(Draw(handle, maptext, size, defaults));
            _textures.Add(key, entry);
        }

        entry.LastUsedFrame = _frame;
        layers = entry.Layers;
        return entry.Texture.Texture;
    }

    /// <summary>The size of the lines of text the maptext makes in a box of the given size</summary>
    public Vector2i GetLineSize(string maptext, Vector2i size, MapTextDefaults defaults) {
        var key = new Key(maptext, size, defaults);
        var lines = _lineSizes.TryGetValue(key, out var known) ? known.Size : renderer.MeasureLines(maptext, size.X, defaults);

        _lineSizes[key] = (lines, _frame);
        return lines;
    }

    /// <inheritdoc cref="MapTextRenderer.LayOutForScreen"/>
    public MapTextScreenLayout? GetScreenLayout(string maptext, Vector2i boxSize, MapTextDefaults defaults, float scale) {
        var key = (new Key(maptext, boxSize, defaults), scale);
        var layout = _screenLayouts.TryGetValue(key, out var known) ? known.Layout : renderer.LayOutForScreen(maptext, boxSize, defaults, scale);

        _screenLayouts[key] = (layout, _frame);
        return layout;
    }

    /// <summary>Frees the textures of maptext that has been off the screen for a while</summary>
    public void EndFrame() {
        foreach (var (key, layout) in _screenLayouts) {
            if (_frame - layout.LastUsedFrame > UnusedFramesKept)
                _expiredLayouts.Add(key);
        }

        foreach (var key in _expiredLayouts)
            _screenLayouts.Remove(key);

        _expiredLayouts.Clear();
        foreach (var (key, lines) in _lineSizes) {
            if (_frame - lines.LastUsedFrame > UnusedFramesKept)
                _expired.Add(key);
        }

        foreach (var key in _expired)
            _lineSizes.Remove(key);

        _expired.Clear();
        foreach (var (key, entry) in _textures) {
            if (_frame - entry.LastUsedFrame > UnusedFramesKept)
                _expired.Add(key);
        }

        foreach (var key in _expired) {
            renderTargetPool.Return(_textures[key].Texture);
            _textures.Remove(key);
        }

        _expired.Clear();
        _frame++;
    }

    private IRenderTexture Draw(DrawingHandleWorld handle, string maptext, Vector2i size, MapTextDefaults defaults) {
        var outlineWidth = Math.Min(renderer.Prepare(maptext, size, defaults), MaxOutlineWidth);

        var text = renderTargetPool.Rent(size);
        renderer.DrawGlyphs(handle, text, glyphShader, outlineMask: false);

        IRenderTexture? outlineMask = null;
        if (outlineWidth > 0) {
            outlineMask = renderTargetPool.Rent(size);
            renderer.DrawGlyphs(handle, outlineMask, glyphShader, outlineMask: true);
        }

        // The parameters are read when the batch is drawn, so every texture gets its own copy
        var shader = _shader.Duplicate();
        var offsets = OutlineOffsetsByWidth[outlineWidth];
        var offsetsParameter = new Vector2[MaxOutlineOffsets];
        offsets.CopyTo(offsetsParameter, 0);
        shader.SetParameter("outlineMask", outlineMask?.Texture ?? Texture.Transparent);
        shader.SetParameter("outlineOffsets", offsetsParameter);
        shader.SetParameter("outlineOffsetCount", offsets.Length);
        shader.SetParameter("outlineThreshold", OutlineThreshold);
        shader.SetParameter("coverageExponent", CoverageExponent);

        var result = renderTargetPool.Rent(size);
        handle.RenderInRenderTarget(result, () => {
            handle.UseShader(shader);
            handle.SetTransform(DreamViewOverlay.CreateRenderTargetFlipMatrix(size, Vector2.Zero));
            handle.DrawTextureRect(text.Texture, new Box2(Vector2.Zero, size));
            handle.UseShader(null);
        }, Color.Transparent);

        renderTargetPool.ReturnAtEndOfFrame(text);
        if (outlineMask != null)
            renderTargetPool.ReturnAtEndOfFrame(outlineMask);

        return result;
    }

    /// <summary>
    /// The offsets of the pixels within an outline's width of a pixel, itself first. A 1px outline takes in the 8 pixels around;
    /// wider ones are rounded, taking the pixels within width + 0.5 pixels.
    /// </summary>
    public static Vector2[] OutlineOffsets(int width) {
        width = Math.Clamp(width, 0, MaxOutlineWidth);

        var offsets = new List<Vector2> { Vector2.Zero };
        if (width == 0)
            return offsets.ToArray();

        var reach = (width + 0.5f) * (width + 0.5f);
        for (var y = -width; y <= width; y++) {
            for (var x = -width; x <= width; x++) {
                if ((x != 0 || y != 0) && x * x + y * y <= reach)
                    offsets.Add(new Vector2(x, y));
            }
        }

        return offsets.ToArray();
    }
}
