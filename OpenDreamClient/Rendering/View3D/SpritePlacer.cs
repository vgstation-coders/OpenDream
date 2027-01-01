namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Finishes what <see cref="AtomClassifier"/> started, once every atom in view is known and before the sprites are sorted:
/// lighting goes onto the boxes on its tile, cards that meet a box hang on it, what's on a table is lifted onto it, and
/// everything gets its distance from the camera
/// </summary>
internal sealed class SpritePlacer(IView3DOverlay overlay, View3DCamera camera, ClientView3DRulesManager rules, View3DTiles tiles,
    UnderFloor underFloor, WaterDrawer water) {
    /// <summary>
    /// Further than anything in view is from anything else, see <see cref="View3DSeen"/>
    /// </summary>
    public const float SeenDepth = 1000;

    private readonly WallMounting _walls = new(camera, tiles);
    private readonly Furniture _furniture = new(overlay, camera, rules, tiles);
    private readonly FloatingTexts _texts = new(overlay, camera, rules);

    /// <summary>
    /// Forgets the last frame's sprites
    /// </summary>
    public void Clear() {
        _furniture.Clear();
        _texts.Clear();
    }

    /// <summary>
    /// Puts every sprite in its place
    /// </summary>
    public void Place() {
        Clear();
        underFloor.FindHoles();

        foreach (var sprite in overlay.Sprites) {
            switch (sprite.View3D.Kind) {
                case View3DKind.None:
                    LightPlayer(sprite);
                    continue;
                case View3DKind.Text:
                    sprite.View3D.Depth = camera.DepthOf(sprite.View3D.Ground);
                    _texts.Add(sprite);
                    continue;
                case View3DKind.Light:
                    PlaceLight(sprite);
                    break;
                case View3DKind.Upright:
                    PlaceCard(sprite);
                    water.Sink(sprite);
                    break;
                case View3DKind.Model when sprite.View3D.Box is View3DBox.Door or View3DBox.Doorway:
                    PlaceDoor(sprite);
                    break;
            }

            FindDepth(sprite);
            underFloor.Lower(sprite);
            if (sprite.View3D.Heading != 0 && sprite.KeepTogetherGroup != null) {
                foreach (var member in sprite.KeepTogetherGroup)
                    member.View3D.Heading = sprite.View3D.Heading;
            }
        }

        _furniture.AddRails();
        _texts.Place();
    }

    /// <summary>
    /// Puts lighting on the box on its tile, or on the ground if there's none
    /// </summary>
    private void PlaceLight(RendererMetaData sprite) {
        var light = sprite.View3D;

        light.Kind = tiles.Boxes.Contains(light.AtomTile) ? View3DKind.BlockLight : View3DKind.Flat;
        if (tiles.HalfWalls.TryGetValue(light.AtomTile, out var half)) {
            light.Box = View3DBox.Half;
            light.HalfCorner = half;
        } else if (light.Kind == View3DKind.Flat && tiles.IsOpaque(light.AtomTile) && tiles.Curtains.Contains(light.AtomTile)) {
            // What's behind a closed one isn't seen, so there's no lighting there for it to show
            light.Kind = View3DKind.BlockLight;
            light.Box = View3DBox.Curtain;
        }
    }

    /// <summary>
    /// A card shows the side of it the camera sees; hung on a wall, the side that faces out of the wall
    /// </summary>
    private void PlaceCard(RendererMetaData sprite) {
        _walls.Mount(sprite);
        if (sprite.View3D.Kind == View3DKind.Mounted) {
            sprite.View3D.Heading = View3DTurn.HeadingOf(-sprite.View3D.MountNormal);
        } else {
            sprite.View3D.Heading = camera.Quarter;
            CenterCard(sprite);
        }
    }

    /// <summary>
    /// Stands a door made from 3D textures across the way people go through it
    /// </summary>
    private void PlaceDoor(RendererMetaData sprite) {
        var door = sprite.View3D;

        door.ModelFacing = tiles.PassesNorthSouth(door.AtomTile) ? 0 : 1;
        door.Heading = door.ModelFacing;
        door.Ground = door.AtomBase + new Vector2(0.5f);
    }

    /// <summary>
    /// Works out how far away a sprite is, which is what puts those that stand up in order
    /// </summary>
    private void FindDepth(RendererMetaData sprite) {
        var placed = sprite.View3D;

        placed.Depth = camera.DepthOf(placed.Ground);
        placed.Lateral = camera.LateralOf(placed.Ground);
        if (placed.Atom is { } atom && rules.Current.Curtains.Match(atom))
            placed.Depth -= 0.001f; // In front of someone right on its middle, as in 2D
        else if (placed is { Kind: View3DKind.Block, Box: View3DBox.Door })
            placed.Depth -= 0.05f; // In front of what's in it: a counter with a shutter, and what's on that
        else if (placed is { Kind: View3DKind.Model, Box: View3DBox.Door })
            placed.Depth -= 0.45f; // The same, even at the front of its tile: in 2D it covers all of it
        else if (placed is { Kind: View3DKind.Model, Box: View3DBox.Doorway } && tiles.Tables.ContainsKey(placed.AtomTile))
            placed.Depth -= 0.0005f; // Between the counter under an open shutter and what's on that
        else if (placed.Kind == View3DKind.Model)
            placed.Depth += 0.001f; // Behind someone right on its middle: in a chair, seen from the side

        if (placed is { Kind: View3DKind.Upright } or { Kind: View3DKind.Model, Box: View3DBox.Wall })
            _furniture.StandOnTable(sprite);
        else if (placed.Kind == View3DKind.Flat)
            _furniture.LieOnBed(sprite);

        // Before or after everything that's seen normally, but still far to near
        if (placed.Seen == View3DSeen.Shade)
            placed.Depth += SeenDepth;
        else if (placed.Seen == View3DSeen.Walls)
            placed.Depth -= SeenDepth;
    }

    /// <summary>
    /// Stands a screen object up where the player does, if it lights them in the dark: it's on the lighting plane, over the
    /// middle of the view, and doesn't cover all of it. The player isn't drawn in the middle of the view in 3D.
    /// </summary>
    private void LightPlayer(RendererMetaData sprite) {
        if (!sprite.IsScreen || sprite.IsPlaneMaster || sprite.Plane != tiles.LightingPlane ||
            sprite.MainIcon?.DMI is not { } dmi || AtomShapes.CoversView(sprite, overlay.View, camera.IconSize))
            return;

        var player = camera.View.Center;
        var offset = sprite.Position + dmi.IconSize / (2f * camera.IconSize) - player;
        if (MathF.Abs(offset.X) > 0.5f || MathF.Abs(offset.Y) > 0.5f)
            return;

        sprite.View3D.Kind = View3DKind.Upright;
        sprite.View3D.Anchor2D = player - new Vector2(0, 0.5f);
        sprite.View3D.Ground = player;
    }

    /// <summary>
    /// Turns a card about the middle of what's drawn on it, rather than the middle of its icon, so something drawn to one
    /// side (a candle at the end of a table) stays in place as the camera turns. Mobs are drawn in the middle, whatever
    /// they hold.
    /// </summary>
    private void CenterCard(RendererMetaData sprite) {
        if (sprite.View3D.Atom is not { MainIcon: { DMI: { } dmi } icon } atom || atom.Plane != rules.Current.UprightPlane ||
            !atom.TransformToApply.IsIdentity)
            return;

        var frame = new UIBox2i(Vector2i.Zero, dmi.IconSize);
        if (dmi.GetFilledPixels(icon.IconState, icon.Direction, frame) is not { } drawn ||
            dmi.GetFilledPixels(icon.IconState, View3DTurn.TurnDirection(icon.Direction, -camera.Quarter), frame) is not { } shown)
            return;

        var shownOffset = (shown.Left + shown.Right - dmi.IconSize.X) / (2f * camera.IconSize);

        sprite.View3D.Ground.X += (drawn.Left + drawn.Right - dmi.IconSize.X) / (2f * camera.IconSize);
        sprite.View3D.Anchor2D.X += shownOffset;
        if (sprite == atom)
            sprite.View3D.ShadowFoot.X -= shownOffset;
    }
}
