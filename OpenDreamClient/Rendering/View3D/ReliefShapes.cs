using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using SixLabors.ImageSharp.PixelFormats;
using Color = Robust.Shared.Maths.Color;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// The shapes that <see cref="SpriteRelief"/> gives the 2D sprites of pipes, cables, valves and pumps, as textures of each of
/// their layers from the ground up. <see cref="ReliefDrawer"/> draws them.
/// </summary>
internal sealed class ReliefShapes(IView3DOverlay overlay, ClientView3DRulesManager rules, View3DTiles tiles, TextureMasks textureMasks,
    IClyde clyde) {
    /// <summary>
    /// How wide and high the textures the shapes' layers are kept in are
    /// </summary>
    private const int PageSize = 1024;

    /// <summary>
    /// How many of those textures there can be. After that they're thrown away, and made again as they're needed.
    /// </summary>
    private const int MaxPages = 16;

    /// <summary>
    /// What's on a tile, up to and including one sprite. Each is made once, however many tiles look the same.
    /// </summary>
    public sealed class Shape(byte[] under, byte[] tops) {
        /// <summary>How high the tile is under the atom its last sprite belongs to, in pixels</summary>
        public readonly byte[] Under = under;

        /// <summary>How high the tile is with it</summary>
        public readonly byte[] Tops = tops;

        /// <summary>Its last sprite's layers, from the ground up. The first is the shade on the ground.</summary>
        public (Texture Page, Box2 UV)[] Layers = Array.Empty<(Texture, Box2)>();

        /// <summary>How many pixels above the ground the lowest layer starts</summary>
        public int Bottom;

        public readonly Dictionary<Key, Shape> Next = new();
    }

    /// <summary>
    /// A sprite put on a tile
    /// </summary>
    /// <param name="Icon">Its icon's texture, which is another one once the icon is reloaded</param>
    /// <param name="Frame">Its frame's top-left pixel in the icon's image</param>
    /// <param name="Offset">How far it is from its place on the tile, in pixels right and down</param>
    /// <param name="Dives">The edges of the tile where it goes under a floor</param>
    /// <param name="Boxy">It's a valve or pump, rather than a pipe</param>
    /// <param name="NewAtom">It belongs to another atom than the sprite before it</param>
    public readonly record struct Key(Texture Icon, Vector2i Frame, Vector2i Offset, AtomDirection Dives, bool Boxy,
        bool NewAtom);

    /// <summary>
    /// What's on each tile so far this frame, and the atom the last of it belongs to
    /// </summary>
    private readonly Dictionary<Vector2i, (Shape Shape, RendererMetaData? Atom)> _shapes = new();

    /// <summary>
    /// Each frame's pixels and how thick they are, by its icon's texture and its top-left pixel
    /// </summary>
    private readonly Dictionary<(Texture Icon, Vector2i Frame, bool Boxy), (Rgba32[] Pixels, byte[] Thickness)> _frames = new();

    private readonly List<OwnedTexture> _pages = new();
    private int _pageLayers; // On the last page
    private PixelMask? _pageMask; // The last page's
    private Shape? _bareTile;

    /// <summary>
    /// Forgets what's on each tile, for another frame, and throws away the textures once there are too many
    /// </summary>
    public void Clear() {
        _shapes.Clear();
        if (_pages.Count <= MaxPages)
            return;

        foreach (var page in _pages) {
            textureMasks.Remove(page);
            page.Dispose();
        }

        _pages.Clear();
        _frames.Clear();
        _bareTile = null;
    }

    /// <summary>
    /// The shape of a sprite, on top of what's drawn below it on its tile
    /// </summary>
    /// <returns>
    /// Null if it can't have one: it's see-through, light, turned, or isn't straight out of an icon the size of a tile
    /// </returns>
    public Shape? Find(Texture texture, Vector2 size, Color color, RendererMetaData sprite) {
        if (color.A < 0.99f || sprite.BlendMode is not (BlendMode.Default or BlendMode.Overlay) || !sprite.TransformToApply.IsIdentity)
            return null;
        if (texture is not AtlasTexture frame || sprite.MainIcon?.DMI is not { } dmi || frame.SourceTexture != dmi.Texture ||
            dmi.IconSize != new Vector2i(overlay.IconSize, overlay.IconSize) || size != dmi.IconSize)
            return null;

        var dives = AtomDirection.None;
        if (DivesTo(0, 1))
            dives |= AtomDirection.North;
        if (DivesTo(0, -1))
            dives |= AtomDirection.South;
        if (DivesTo(1, 0))
            dives |= AtomDirection.East;
        if (DivesTo(-1, 0))
            dives |= AtomDirection.West;

        _bareTile ??= new Shape(new byte[overlay.IconSize * overlay.IconSize], new byte[overlay.IconSize * overlay.IconSize]);
        var (below, atom) = _shapes.TryGetValue(sprite.View3D.AtomTile, out var found) ? found : (_bareTile, null);
        var topLeft = new Vector2i((int)frame.SubRegion.Left, (int)frame.SubRegion.Top);
        var moved = (sprite.Position - sprite.View3D.AtomBase) * overlay.IconSize;
        var offset = new Vector2i((int)MathF.Round(moved.X), -(int)MathF.Round(moved.Y));
        var key = new Key(dmi.Texture, topLeft, offset, dives, sprite.View3D.IsBoxyRelief, atom != sprite.View3D.Atom);
        if (!below.Next.TryGetValue(key, out var shape))
            below.Next.Add(key, shape = MakeShape(dmi, key, below));

        _shapes[sprite.View3D.AtomTile] = (shape, sprite.View3D.Atom);
        return shape;

        // Into a wall it goes straight on, and so it does under a floor if it's down there already
        bool DivesTo(int x, int y) {
            if (sprite.View3D.Lift < 0)
                return false;

            var pipe = sprite.View3D.Atom!;
            var next = sprite.View3D.AtomTile + new Vector2i(x, y);
            return (tiles.IsCovered(pipe, next) && !tiles.IsWall(next)) ||
                   (tiles.Holes.ContainsKey(next) && pipe.Plane < rules.Current.FloorPlane);
        }
    }

    /// <summary>
    /// Makes the shape of a sprite on a tile, and puts its layers on a page
    /// </summary>
    private Shape MakeShape(DMIResource dmi, Key key, Shape below) {
        if (!_frames.TryGetValue((key.Icon, key.Frame, key.Boxy), out var frame)) {
            frame.Pixels = dmi.GetPixels(key.Frame);
            frame.Thickness = SpriteRelief.FindThickness(frame.Pixels, overlay.IconSize, key.Boxy);
            _frames.Add((key.Icon, key.Frame, key.Boxy), frame);
        }

        var under = key.NewAtom ? below.Tops : below.Under;
        var stack = SpriteRelief.Build(frame.Pixels, frame.Thickness, overlay.IconSize, key.Offset, under, below.Tops, key.Dives);
        var shape = new Shape(under, stack.Tops) {
            Bottom = stack.Bottom,
            Layers = new (Texture, Box2)[stack.Layers.Length + 1]
        };

        shape.Layers[0] = AddLayer(stack.Shade);
        for (var i = 0; i < stack.Layers.Length; i++)
            shape.Layers[i + 1] = AddLayer(stack.Layers[i]);

        return shape;
    }

    private (Texture Page, Box2 UV) AddLayer(Rgba32[] pixels) {
        var size = overlay.IconSize;

        // Its outermost pixels go on for one more, or rounding would let the layer next to it in at its edges
        var padded = size + 2;
        var paddedPixels = new Rgba32[padded * padded];
        for (var y = 0; y < padded; y++) {
            for (var x = 0; x < padded; x++)
                paddedPixels[y * padded + x] = pixels[Math.Clamp(y - 1, 0, size - 1) * size + Math.Clamp(x - 1, 0, size - 1)];
        }

        var across = PageSize / padded;
        if (_pages.Count == 0 || _pageLayers == across * across) {
            _pages.Add(clyde.CreateBlankTexture<Rgba32>(new Vector2i(PageSize, PageSize), "3D View Pipes"));
            _pageMask = new PixelMask(_pages[^1].Size);
            textureMasks.Set(_pages[^1], _pageMask);
            _pageLayers = 0;
        }

        var page = _pages[^1];
        var corner = new Vector2i(_pageLayers % across, _pageLayers / across) * padded;

        _pageLayers++;
        page.SetSubImage(corner, new Vector2i(padded, padded), paddedPixels);
        _pageMask!.SetVisible(corner, new Vector2i(padded, padded), paddedPixels);

        var region = new UIBox2(corner.X + 1, corner.Y + 1, corner.X + 1 + size, corner.Y + 1 + size);
        return (SourceTexture.Find(new AtlasTexture(page, region), out var uv), uv);
    }
}
