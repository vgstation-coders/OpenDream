using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Rendering;

// The pipes, cables, valves and pumps of the 3D view (opendream.view3d_pipes and view3d_fittings), which stand out of the
// ground with the shape SpriteRelief gives their 2D sprites
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// How wide and high the textures the shapes' layers are kept in are
    /// </summary>
    private const int ReliefPageSize = 1024;

    /// <summary>
    /// How many of those textures there can be. After that they're thrown away, and made again as they're needed.
    /// </summary>
    private const int ReliefMaxPages = 16;

    /// <summary>
    /// What's on a tile, up to and including one sprite. Each is made once, however many tiles look the same.
    /// </summary>
    internal sealed class ReliefTile(byte[] under, byte[] tops) {
        /// <summary>How high the tile is under the atom its last sprite belongs to, in pixels</summary>
        public readonly byte[] Under = under;

        /// <summary>How high the tile is with it</summary>
        public readonly byte[] Tops = tops;

        /// <summary>Its last sprite's layers, from the ground up. The first is the shade on the ground.</summary>
        public (Texture Page, Box2 UV)[] Layers = Array.Empty<(Texture, Box2)>();

        /// <summary>How many pixels above the ground the lowest layer starts</summary>
        public int Bottom;

        public readonly Dictionary<ReliefKey, ReliefTile> Next = new();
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
    internal readonly record struct ReliefKey(Texture Icon, Vector2i Frame, Vector2i Offset, AtomDirection Dives, bool Boxy,
        bool NewAtom);

    /// <summary>
    /// A sprite waiting to be drawn with the others around it, and where its corners are on the map
    /// </summary>
    private readonly record struct ReliefDraw(ReliefTile Relief, Vector2 Corner0, Vector2 Corner1, Vector2 Corner2,
        Vector2 Corner3, Color Color, ShaderInstance? Shader);

    private readonly View3DAtomRules _view3DPipes = new(), _view3DFittings = new();

    /// <summary>
    /// The plane of each turf drawn this frame. One above a pipe's covers the pipe.
    /// </summary>
    private readonly Dictionary<Vector2i, int> _view3DTurfPlanes = new();

    /// <summary>
    /// What's on each tile so far this frame, and the atom the last of it belongs to
    /// </summary>
    private readonly Dictionary<Vector2i, (ReliefTile Relief, RendererMetaData? Atom)> _reliefTiles = new();

    /// <summary>
    /// Each frame's pixels and how thick they are, by its icon's texture and its top-left pixel
    /// </summary>
    private readonly Dictionary<(Texture Icon, Vector2i Frame, bool Boxy), (Rgba32[] Pixels, byte[] Thickness)> _reliefFrames = new();

    private readonly List<OwnedTexture> _reliefPages = new();
    private int _reliefPageLayers; // On the last page
    private ReliefTile? _bareTile;

    private List<ReliefDraw> _reliefQueue = new(), _reliefDrawing = new();
    private Vector2i _reliefTargetSize;

    /// <summary>
    /// The mouse map is being drawn, instead of what's shown
    /// </summary>
    private bool _drawingMouseMap3D;

    private void InitRelief3D() {
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DPipes, _view3DPipes.Parse, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DFittings, _view3DFittings.Parse, true);
    }

    /// <summary>
    /// Readies the pipes for a new frame
    /// </summary>
    private void BeginRelief3D() {
        _view3DTurfPlanes.Clear();
        _reliefTiles.Clear();
        if (_reliefPages.Count <= ReliefMaxPages)
            return;

        foreach (var page in _reliefPages)
            page.Dispose();

        _reliefPages.Clear();
        _reliefFrames.Clear();
        _bareTile = null;
    }

    /// <summary>
    /// Whether an atom lying flat is a pipe or the like that stands out of the ground, with no floor over it
    /// </summary>
    /// <param name="atom">The atom's own sprite</param>
    /// <param name="tile">The atom's grid tile</param>
    /// <param name="boxy">It's a valve or pump, rather than a pipe</param>
    private bool HasRelief3D(RendererMetaData atom, Vector2i tile, out bool boxy) {
        boxy = _view3DFittings.Matches(atom);

        return (boxy || _view3DPipes.Matches(atom)) && !IsCovered3D(atom, tile);
    }

    /// <summary>
    /// Whether a tile's floor is drawn over an atom
    /// </summary>
    private bool IsCovered3D(RendererMetaData atom, Vector2i tile) {
        return _view3DTurfPlanes.TryGetValue(tile, out var plane) && plane > atom.Plane;
    }

    /// <summary>
    /// Queues a sprite to be drawn in layers from the ground up, together with the sprites next to it
    /// </summary>
    /// <returns>False if it has to be drawn flat instead</returns>
    private bool QueueRelief3D(Texture texture, Vector2 size, Color color, RendererMetaData sprite,
        Vector2i renderTargetSize, ShaderInstance? shader) {
        // The mouse map is drawn last. What can be clicked anywhere on its icon is a white square there.
        if (_drawingMouseMap3D ? texture == Texture.White : sprite.Relief3D == null)
            sprite.Relief3D = _drawingMouseMap3D ? null : FindRelief3D(texture, size, color, sprite);
        if (sprite.Relief3D is not { } relief)
            return false;

        _reliefTargetSize = renderTargetSize;
        _reliefQueue.Add(new ReliefDraw(relief, _quadMap[0], _quadMap[1], _quadMap[2], _quadMap[3], color, shader));
        return true;
    }

    /// <summary>
    /// Draws the queued pipes, a layer at a time. A layer covers the ones below it, whichever sprite they belong to.
    /// </summary>
    private void FlushRelief3D(DrawingHandleWorld handle) {
        if (_reliefQueue.Count == 0)
            return;

        // QueueQuad3D() comes back here if it has to draw what's queued
        (_reliefQueue, _reliefDrawing) = (_reliefDrawing, _reliefQueue);

        var highest = 0;
        foreach (var draw in _reliefDrawing)
            highest = Math.Max(highest, draw.Relief.Bottom + draw.Relief.Layers.Length - 1);

        for (var height = _drawingMouseMap3D ? 1 : 0; height <= highest; height++) {
            var z = height / (float)IconSize;

            foreach (var draw in _reliefDrawing) {
                var layer = height == 0 ? 0 : height - draw.Relief.Bottom;
                if (layer >= draw.Relief.Layers.Length || (layer <= 0 && height != 0))
                    continue;

                var (page, uv) = draw.Relief.Layers[layer];

                _quadWorld[0] = new Vector3(draw.Corner0, z);
                _quadWorld[1] = new Vector3(draw.Corner1, z);
                _quadWorld[2] = new Vector3(draw.Corner2, z);
                _quadWorld[3] = new Vector3(draw.Corner3, z);
                _quadFaceUV[0] = uv.BottomLeft;
                _quadFaceUV[1] = uv.BottomRight;
                _quadFaceUV[2] = uv.TopRight;
                _quadFaceUV[3] = uv.TopLeft;
                QueueQuad3D(handle, page, draw.Shader, draw.Color, _quadWorld, _quadFaceUV, _reliefTargetSize);
            }
        }

        _reliefDrawing.Clear();
    }

    /// <summary>
    /// The shape of a sprite, on top of what's drawn below it on its tile
    /// </summary>
    /// <returns>
    /// Null if it can't have one: it's see-through, light, turned, or isn't straight out of an icon the size of a tile
    /// </returns>
    private ReliefTile? FindRelief3D(Texture texture, Vector2 size, Color color, RendererMetaData sprite) {
        if (color.A < 0.99f || sprite.BlendMode is not (BlendMode.Default or BlendMode.Overlay) || !sprite.TransformToApply.IsIdentity)
            return null;
        if (texture is not AtlasTexture frame || sprite.MainIcon?.DMI is not { } dmi || frame.SourceTexture != dmi.Texture ||
            dmi.IconSize != new Vector2i(IconSize, IconSize) || size != dmi.IconSize)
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

        _bareTile ??= new ReliefTile(new byte[IconSize * IconSize], new byte[IconSize * IconSize]);
        var (below, atom) = _reliefTiles.TryGetValue(sprite.AtomTile, out var found) ? found : (_bareTile, null);
        var topLeft = new Vector2i((int)frame.SubRegion.Left, (int)frame.SubRegion.Top);
        var moved = (sprite.Position - sprite.AtomBase) * IconSize;
        var offset = new Vector2i((int)MathF.Round(moved.X), -(int)MathF.Round(moved.Y));
        var key = new ReliefKey(dmi.Texture, topLeft, offset, dives, sprite.ReliefBoxy3D, atom != sprite.Atom3D);
        if (!below.Next.TryGetValue(key, out var relief))
            below.Next.Add(key, relief = MakeRelief3D(dmi, key, below));

        _reliefTiles[sprite.AtomTile] = (relief, sprite.Atom3D);
        return relief;

        // Into a wall it goes straight on
        bool DivesTo(int x, int y) {
            var next = sprite.AtomTile + new Vector2i(x, y);

            return IsCovered3D(sprite.Atom3D!, next) && !IsWall3D(next);
        }
    }

    /// <summary>
    /// Makes the shape of a sprite on a tile, and puts its layers on a page
    /// </summary>
    private ReliefTile MakeRelief3D(DMIResource dmi, ReliefKey key, ReliefTile below) {
        if (!_reliefFrames.TryGetValue((key.Icon, key.Frame, key.Boxy), out var frame)) {
            frame.Pixels = dmi.GetPixels(key.Frame);
            frame.Thickness = SpriteRelief.FindThickness(frame.Pixels, IconSize, key.Boxy);
            _reliefFrames.Add((key.Icon, key.Frame, key.Boxy), frame);
        }

        var under = key.NewAtom ? below.Tops : below.Under;
        var stack = SpriteRelief.Build(frame.Pixels, frame.Thickness, IconSize, key.Offset, under, below.Tops, key.Dives);
        var relief = new ReliefTile(under, stack.Tops) {
            Bottom = stack.Bottom,
            Layers = new (Texture, Box2)[stack.Layers.Length + 1]
        };

        relief.Layers[0] = AddReliefLayer(stack.Shade);
        for (var i = 0; i < stack.Layers.Length; i++)
            relief.Layers[i + 1] = AddReliefLayer(stack.Layers[i]);

        return relief;
    }

    private (Texture Page, Box2 UV) AddReliefLayer(Rgba32[] pixels) {
        // Its outermost pixels go on for one more, or rounding would let the layer next to it in at its edges
        var padded = IconSize + 2;
        var paddedPixels = new Rgba32[padded * padded];
        for (var y = 0; y < padded; y++) {
            for (var x = 0; x < padded; x++)
                paddedPixels[y * padded + x] = pixels[Math.Clamp(y - 1, 0, IconSize - 1) * IconSize + Math.Clamp(x - 1, 0, IconSize - 1)];
        }

        var across = ReliefPageSize / padded;
        if (_reliefPages.Count == 0 || _reliefPageLayers == across * across) {
            _reliefPages.Add(_clyde.CreateBlankTexture<Rgba32>(new Vector2i(ReliefPageSize, ReliefPageSize), "3D View Pipes"));
            _reliefPageLayers = 0;
        }

        var page = _reliefPages[^1];
        var corner = new Vector2i(_reliefPageLayers % across, _reliefPageLayers / across) * padded;

        _reliefPageLayers++;
        page.SetSubImage<Rgba32>(corner, new Vector2i(padded, padded), paddedPixels);

        var region = new UIBox2(corner.X + 1, corner.Y + 1, corner.X + 1 + IconSize, corner.Y + 1 + IconSize);
        return (GetSourceTexture(new AtlasTexture(page, region), out var uv), uv);
    }
}
