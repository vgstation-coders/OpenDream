using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Map.Components;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// What the 3D view needs from the overlay that draws the map (<see cref="DreamViewOverlay"/>). What the overlay needs from
/// the 3D view is <see cref="DreamView3D"/>.
/// </summary>
internal interface IView3DOverlay {
    /// <summary>Pixels per tile</summary>
    int IconSize { get; }

    /// <summary>The tiles the 2D view shows</summary>
    ViewRange View { get; }

    /// <summary>
    /// The sprites collected this frame. While an atom is classified, its own are the last of them.
    /// </summary>
    List<RendererMetaData> Sprites { get; }

    /// <summary>The planes sprites are drawn onto, by their number</summary>
    Dictionary<int, DreamPlane> Planes { get; }

    /// <summary>
    /// Blank metadata for a sprite of this frame. It isn't in <see cref="Sprites"/> yet.
    /// </summary>
    RendererMetaData RentRendererMetaData();

    /// <summary>The icon of a movable or screen object</summary>
    DreamIcon? FindIcon(EntityUid uid);

    /// <summary>The appearance ID of the turf on a tile</summary>
    int FindTurfId(Entity<MapGridComponent> map, Vector2i tile);

    /// <summary>The appearance of turfs with an ID, or null until it's loaded</summary>
    ImmutableAppearance? FindTurfAppearance(int id);

    /// <summary>The box a maptext is laid out in, in pixels, and the size of its lines</summary>
    (Vector2i Box, Vector2i Lines) MeasureMaptext(RendererMetaData maptext);

    /// <summary>Whether a tile's turf and contents are drawn</summary>
    bool IsTileDrawn(ViewAlgorithm.Tile tile);

    /// <summary>Whether a tile is light enough for the player to see</summary>
    bool IsTileLit(ViewAlgorithm.Tile tile);

    /// <summary>About what light the lightmap has on a point of the ground, as it'd show</summary>
    Color LightmapAt(Vector2 position);

    /// <summary>
    /// What's being drawn is scaled up this much, onto a render target with more pixels than the view
    /// </summary>
    int DrawScale { get; }

    /// <summary>
    /// What's being drawn onto a plane is how much it covers, instead of its colors
    /// </summary>
    bool IsDrawingCoverage { get; }

    /// <summary>
    /// What can be clicked is being listed, so quads go to <see cref="AddClickable"/> and nothing is to be drawn
    /// </summary>
    bool IsFillingClickMap { get; }

    /// <summary>Draws the mouse map, where nothing behind a black pixel can be clicked</summary>
    ShaderInstance BlockColorInstance { get; }

    /// <summary>Draws a texture like an icon</summary>
    ShaderInstance IconInstance { get; }

    /// <summary>Whether a shader draws the mouse map, so colors say what was clicked</summary>
    bool IsMouseMapShader(ShaderInstance? shader);

    /// <param name="source">The quad's texture, see <see cref="SourceTexture"/></param>
    /// <param name="corners">Its corners, in the render target's pixels</param>
    /// <param name="uvs">Their texture coordinates</param>
    /// <param name="color">Stands for the sprite, or black for nothing</param>
    /// <param name="shader">What it'd be drawn onto the mouse map with</param>
    void AddClickable(Texture source, Vector2[] corners, Vector2[] uvs, Color color, ShaderInstance? shader);

    /// <inheritdoc cref="DreamViewOverlay.DrawSpriteQuad"/>
    void DrawSpriteQuad(DrawingHandleWorld handle, Texture texture, Vector2 size, Matrix3x2 drawMatrix, Color color,
        RendererMetaData sprite, Vector2i renderTargetSize, ShaderInstance? shader, bool project3D);
}
