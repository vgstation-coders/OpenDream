using OpenDreamShared.Rendering;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// How the 3D view (opendream.view3d) draws a sprite
/// </summary>
internal enum View3DKind : byte {
    /// <summary>Drawn on the screen as in 2D: screen objects, or anything while the 3D view is off</summary>
    None,

    /// <summary>Lies on the ground: turfs, pipes, wires, blood, lying mobs, and lighting away from boxes</summary>
    Flat,

    /// <summary>Lies on the ground but stands out of it, see <see cref="SpriteRelief"/>: exposed pipes and cables</summary>
    Relief,

    /// <summary>Stands as a card facing the camera: objects and mobs</summary>
    Upright,

    /// <summary>Lies flat on top of a bed or table: whoever's lying down there</summary>
    Lying,

    /// <summary>Hangs flat against the side of a box: things mounted on walls, such as APCs and signs</summary>
    Mounted,

    /// <summary>A box filling its tile, with its sprite on the top and on the sides: walls, doors, windows, girders</summary>
    Block,

    /// <summary>
    /// A box as thin as the strip its sprite fills along one edge of its tile: side windows, closed border firelocks
    /// </summary>
    Panel,

    /// <summary>A see-through sprite standing up across the middle of its tile, towards what's beside it: grilles</summary>
    Grating,

    /// <summary>
    /// A thin sheet along the edge of its tile that its dir is towards: a fence, a railing (<see cref="View3DRules.Fences"/>)
    /// </summary>
    Fence,

    /// <summary>
    /// Boxes made from its icon's 3D textures (a ".3d.dmi" file beside its ".dmi"), turned to face its dir: machines.
    /// Its overlays go on the boxes' fronts, or on their sides too if they have 3D textures of their own.
    /// </summary>
    Model,

    /// <summary>
    /// Text too wide for its atom's tile, which floats over the atom: what it says. It's as big and as sharp as in 2D,
    /// however far away the atom is.
    /// </summary>
    Text,

    /// <summary>The surface of all the water in view, which <see cref="WaterDrawer"/> draws</summary>
    Water,

    /// <summary>Lighting, until it's known whether there's a box on its tile (see <see cref="SpritePlacer"/>)</summary>
    Light,

    /// <summary>Lighting on a box's tile, spread over the faces of the box</summary>
    BlockLight
}

/// <summary>
/// What a box (<see cref="View3DKind.Block"/>) is like in the 3D view
/// </summary>
internal enum View3DBox : byte {
    /// <summary>
    /// Its whole sprite on the top and on each side: walls, windows, girders. A side only joins up with what's beside it,
    /// whatever the sprite joins up with from above.
    /// </summary>
    Wall,

    /// <summary>
    /// Its whole sprite on the two sides people go through, and the edges of its sprite carried across the top and the
    /// other two sides, which would look like more doors otherwise (<see cref="View3DRules.Doors"/>). Or a closed door made
    /// from 3D textures (<see cref="View3DKind.Model"/>), which fills its tile as well.
    /// </summary>
    Door,

    /// <summary>
    /// What an open door made from 3D textures leaves around the way through (<see cref="View3DKind.Model"/>): its frame
    /// </summary>
    Doorway,

    /// <summary>
    /// A low box, with the top of its sprite on top and the sprite's front edge on its sides. Things stand on it
    /// (<see cref="View3DRules.Tables"/>).
    /// </summary>
    Table,

    /// <summary>
    /// A flap in a counter, picked with the tables but with "door" in its icon state: a board as high as the counter, or
    /// standing on its side if it's open
    /// </summary>
    Flap,

    /// <summary>A wall cut in half along a diagonal, whose sprite fills only that half: corner walls</summary>
    Half,

    /// <summary>The lighting of a tile with a closed curtain across it: on the ground and on the curtain</summary>
    Curtain
}

/// <summary>
/// What the player sees a map atom through in the 3D view, with SEE_MOBS and the like
/// </summary>
internal enum View3DSeen : byte {
    Normally,

    /// <summary>Lies flat where some of the ground is out of sight and covered. It's drawn on top of that.</summary>
    Shade,

    /// <summary>On a tile that's out of sight. It's drawn on top of everything, as nothing hides it in 2D.</summary>
    Walls
}
