using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Decides how each map atom is drawn in 3D as its sprites are collected, and notes what it found on each tile in
/// <see cref="View3DTiles"/>. Turfs come first, so movables can go by them. <see cref="SpritePlacer"/> does what needs every
/// atom to be known.
/// </summary>
internal sealed class AtomClassifier(IView3DOverlay overlay, ClientView3DRulesManager rules, View3DTiles tiles,
    View3DSight sight, ModelIcons icons, ModelLayout models, CardShadows shadows, UnderFloor underFloor, WaterTiles water) {
    /// <summary>
    /// What's known about the atom being classified
    /// </summary>
    private struct Atom {
        /// <summary>Its own sprite</summary>
        public RendererMetaData Sprite;

        /// <summary>The bottom-left corner of its tile, in map coordinates</summary>
        public Vector2 Base;

        public Vector2i Tile;

        /// <summary>It's a turf, rather than a movable</summary>
        public bool IsTurf;

        /// <summary>Its opacity is set</summary>
        public bool IsOpaque;

        /// <summary>It's a door sliding open or closed</summary>
        public bool IsMovingDoor;

        /// <summary>It's as high up as windows are, so it hangs on one it's on the tile of</summary>
        public bool IsWindowHigh;

        /// <summary>It's a wall turf, see-through or not</summary>
        public bool IsWall;

        /// <summary>It lies flat on top of a wall's sprite, such as blood</summary>
        public bool IsOnWall;

        public bool IsCurtain, IsTable;

        /// <summary>It's a door made from 3D textures</summary>
        public bool IsDoorModel;

        /// <summary>It's drawn over the tiles all around its own, such as smoke</summary>
        public bool IsCloud;

        public View3DKind Kind;
        public View3DBox Box;
        public AtomDirection HalfCorner;
        public Box2 Footprint, Panel;
        public (Vector2 Point, float Fade)? Glass;
        public List<Icon3DResource.Part>? Model;
        public bool IsBoxyRelief;

        /// <summary>The point of its 2D drawing that's at its feet, and where those are on the ground</summary>
        public Vector2 Anchor, Ground;
    }

    /// <summary>
    /// Decides how a map atom's sprites are drawn
    /// </summary>
    /// <param name="firstSprite">The atom's first sprite in the sprite list. Its sprites run to the end of the list, the
    /// last being the atom's own.</param>
    /// <param name="atomBase">The bottom-left corner of the atom's tile, in map coordinates</param>
    /// <param name="tile">The atom's grid tile</param>
    /// <param name="isTurf">The atom is a turf</param>
    /// <param name="opaque">The atom's opacity is set</param>
    /// <param name="outOfSight">The atom's tile isn't drawn, but the player's sight flags let them see the atom anyway</param>
    public void Classify(int firstSprite, Vector2 atomBase, Vector2i tile, bool isTurf, bool opaque, bool outOfSight) {
        var sprites = overlay.Sprites;
        if (firstSprite >= sprites.Count || !water.Take(firstSprite, atomBase, tile, isTurf))
            return;

        var sprite = sprites[^1];
        var atom = new Atom {
            Sprite = sprite,
            Base = atomBase,
            Tile = tile,
            IsTurf = isTurf,
            IsOpaque = opaque,
            IsMovingDoor = AtomShapes.IsMovingDoor(sprite),
            IsWindowHigh = sprite.Plane == rules.Current.UprightPlane && sprite.Layer >= rules.Current.WindowLayer,
            IsWall = isTurf && (opaque || rules.Current.ClearWalls.Match(sprite)),
            IsCurtain = !isTurf && rules.Current.Curtains.Match(sprite)
        };

        ChooseKind(ref atom);
        NoteOpacity(atom);
        atom.IsTable = atom.Kind == View3DKind.Upright && rules.Current.Tables.Match(sprite);

        if (IsOutOfSight(atom)) {
            sprites.RemoveRange(firstSprite, sprites.Count - firstSprite);
            return;
        }

        ChooseSeen(atom, outOfSight);
        if (atom.Kind == View3DKind.Flat && !isTurf && StandsOutOfGround(atom, out atom.IsBoxyRelief))
            atom.Kind = View3DKind.Relief;

        ChooseBox(ref atom);
        NoteTile(atom);
        if (!PlaceOnGround(ref atom) && !outOfSight) {
            sprites.RemoveRange(firstSprite, sprites.Count - firstSprite);
            return;
        }

        for (var i = firstSprite; i < sprites.Count; i++)
            Apply(atom, sprites[i]);

        if (atom.Model != null)
            models.SetUp(firstSprite, sprite, atom.Model);
        else if (atom is { Kind: View3DKind.Upright, IsCloud: false })
            shadows.SetUp(sprite, hasOverlays: sprites.Count - firstSprite > 1 || sprite.KeepTogetherGroup != null);
    }

    /// <summary>
    /// Decides how an atom is drawn, other than <see cref="View3DKind.Relief"/> and whether it's a table. The first that
    /// applies wins.
    /// </summary>
    private void ChooseKind(ref Atom atom) {
        var sprite = atom.Sprite;

        if (sprite.Plane == tiles.LightingPlane) {
            atom.Kind = View3DKind.Light;
        } else if ((atom.IsTurf || !tiles.WallTurfs.Contains(atom.Tile)) && icons.FindParts(sprite) is { } model) { // A wall would hide it
            atom.Kind = View3DKind.Model; // Even above the lighting (vgstation13's solar panels in the sun)
            atom.Model = model;
            atom.IsDoorModel = icons.IsDoor(sprite);
        } else if (sprite.Plane > tiles.LightingPlane) {
            atom.Kind = View3DKind.Light;
        } else if (atom.IsCurtain) {
            atom.Kind = View3DKind.Grating; // Even if it's opaque
        } else if (!atom.IsTurf && rules.Current.Fences.Match(sprite)) {
            atom.Kind = View3DKind.Fence;
        } else if (IsBox(atom)) {
            if (atom.IsTurf || !AtomShapes.FindEdgePanel(sprite, overlay.IconSize, atom.IsOpaque, out atom.Panel, out atom.Glass))
                atom.Kind = View3DKind.Block;
            else // Only an open door's track is left, which lies on the floor
                atom.Kind = AtomShapes.IsOpen(sprite) ? View3DKind.Flat : View3DKind.Panel;
        } else if (rules.Current.Gratings.Match(sprite)) {
            atom.Kind = View3DKind.Grating;
        } else if (atom.IsTurf) {
            atom.Kind = View3DKind.Flat;
        } else if (LiesFlat(sprite.Plane, sprite.Layer) || rules.Current.Flat.Match(sprite) || water.IsPlainSurface(sprite)) {
            atom.IsOnWall = IsOnWall(atom);
            atom.Kind = atom.IsOnWall ? View3DKind.Block : View3DKind.Flat;
        } else {
            atom.Kind = AtomShapes.IsOnItsSide(sprite.TransformToApply) ? View3DKind.Flat : View3DKind.Upright;
        }
    }

    /// <summary>
    /// Whether an atom fills its tile, or the strip along its edge that its sprite does
    /// </summary>
    private bool IsBox(in Atom atom) {
        var sprite = atom.Sprite;
        if (atom.IsWall)
            return true;
        if (atom is { IsTurf: false, IsOpaque: true } && IsOpaqueBox(sprite))
            return true;
        if ((!atom.IsMovingDoor && !rules.Current.Boxes.Match(sprite)) || rules.Current.Cards.Match(sprite))
            return false;

        // What's on a wall's tile, or moved off its own, hangs on the wall next to it
        return !tiles.WallTurfs.Contains(atom.Tile) && !AtomShapes.IsOffItsTile(sprite, atom.Base, overlay.IconSize);
    }

    /// <summary>
    /// Whether something opaque that isn't a turf is a box: not a mob or what's drawn with them (a mech), nor bigger than
    /// its tile both ways (smoke), nor picked by <see cref="View3DRules.Cards"/>
    /// </summary>
    private bool IsOpaqueBox(RendererMetaData atom) {
        if (rules.Current.Boxes.Match(atom) || rules.Current.Doors.Match(atom))
            return true;

        return atom.Plane <= rules.Current.UprightPlane && !AtomShapes.IsBig(atom, overlay.IconSize) && !rules.Current.Cards.Match(atom);
    }

    /// <summary>
    /// Whether a movable on this plane and layer lies on the ground, rather than standing up
    /// </summary>
    private bool LiesFlat(int plane, float layer) {
        if (plane == 0)
            return layer < 3; // Below OBJ_LAYER

        return plane < rules.Current.UprightPlane || (plane == rules.Current.UprightPlane && layer < rules.Current.UprightLayer);
    }

    /// <summary>
    /// Whether what lies flat is on top of a wall's sprite, such as blood or a painted sign, so it's on the wall's sides and
    /// top rather than on the ground in the wall
    /// </summary>
    private bool IsOnWall(in Atom atom) {
        var sprite = atom.Sprite;

        return tiles.WallTurfs.Contains(atom.Tile) && tiles.TurfPlanes.TryGetValue(atom.Tile, out var plane) && sprite.Plane >= plane &&
               sprite.MainIcon?.DMI?.IconSize == new Vector2i(overlay.IconSize, overlay.IconSize) &&
               !AtomShapes.IsOffItsTile(sprite, atom.Base, overlay.IconSize);
    }

    /// <summary>
    /// Whether an atom lying flat is a pipe or the like that stands out of the ground, with no floor over it
    /// </summary>
    /// <param name="atom">The atom</param>
    /// <param name="boxy">It's a valve or pump, rather than a pipe</param>
    private bool StandsOutOfGround(in Atom atom, out bool boxy) {
        boxy = rules.Current.Fittings.Match(atom.Sprite);

        return (boxy || rules.Current.Pipes.Match(atom.Sprite)) && !tiles.IsCovered(atom.Sprite, atom.Tile);
    }

    private void NoteOpacity(in Atom atom) {
        if (atom.IsTurf) {
            tiles.TurfPlanes[atom.Tile] = atom.Sprite.Plane;
            if (atom.IsWall)
                tiles.WallTurfs.Add(atom.Tile);
        } else if (atom.IsOpaque && atom.Kind != View3DKind.Block) {
            tiles.OpaqueCards.Add(atom.Tile);
        }
    }

    /// <summary>
    /// Whether an atom isn't drawn as there's no line of sight to it
    /// </summary>
    private bool IsOutOfSight(in Atom atom) {
        if (!sight.IsActive || atom.IsTurf || !sight.Hides(atom.Sprite, atom.Kind) || tiles.IsOpaque(atom.Tile))
            return false;

        // Any sight of its tile will do for part of a room, so that a row of windows or tables has no gaps
        return IsPartOfRoom(atom) ? !sight.SeesSomeOf(atom.Tile) : !sight.SeesMiddleOf(atom.Base);
    }

    /// <summary>
    /// Whether an atom is a wall, a window, a door, a table or the like, rather than something in the room
    /// </summary>
    private static bool IsPartOfRoom(in Atom atom) {
        return atom.IsTable || atom.IsDoorModel || atom.Kind is View3DKind.Block or View3DKind.Panel or View3DKind.Grating or View3DKind.Fence;
    }

    /// <summary>
    /// Whether an atom is what's left of a broken grille, which doesn't take a whole floor to stand on
    /// </summary>
    private static bool IsStub(in Atom atom) {
        return atom is { Kind: View3DKind.Grating, IsCurtain: false } && AtomShapes.IsLow(atom.Sprite);
    }

    /// <summary>
    /// Whether an atom lies flat among what stands up, like a conveyor belt or an open firelock, which cover their tile as a
    /// floor would. Something turned on its side doesn't.
    /// </summary>
    private bool IsOnFloor(in Atom atom) {
        return atom is { IsTurf: false, Kind: View3DKind.Flat } && rules.Current.UprightPlane != 0 &&
               atom.Sprite.Plane == rules.Current.UprightPlane && !AtomShapes.IsOnItsSide(atom.Sprite.TransformToApply);
    }

    /// <param name="atom">The atom</param>
    /// <param name="outOfSight">Its tile isn't drawn, but the player's sight flags let them see it anyway</param>
    private void ChooseSeen(in Atom atom, bool outOfSight) {
        if (sight.SeesTurfs) // Seeing the walls too, there's nothing to make up for
            return;

        if (outOfSight && atom.Kind != View3DKind.Light)
            atom.Sprite.View3D.Seen = View3DSeen.Walls;
        else if (sight.IsActive && atom is { IsTurf: false, Kind: View3DKind.Flat, Sprite.ShadowMasked: false })
            atom.Sprite.View3D.Seen = View3DSeen.Shade;
    }

    /// <summary>
    /// Decides what a box is like
    /// </summary>
    private void ChooseBox(ref Atom atom) {
        var sprite = atom.Sprite;

        if (atom.IsTable) {
            atom.Kind = View3DKind.Block;
            if (sprite.MainIcon?.IconState?.Contains("door", StringComparison.Ordinal) == true) {
                atom.Box = View3DBox.Flap;
                atom.Footprint = AtomShapes.FlapFootprint(sprite, rules.Current.TableFront);
            } else {
                atom.Box = View3DBox.Table;
                atom.Footprint = AtomShapes.TableFootprint(sprite, rules.Current.TableFront);
            }
        } else if (atom.IsDoorModel) {
            // One that would lie flat is open: in 2D it's under everything else on its tile. The glow on a door, above the
            // lighting, isn't a door itself.
            var isClosed = atom.IsWall || (sprite.Plane < tiles.LightingPlane && !LiesFlat(sprite.Plane, sprite.Layer));
            atom.Box = isClosed ? View3DBox.Door : View3DBox.Doorway;
        } else if (atom.Kind != View3DKind.Block) {
            atom.Box = View3DBox.Wall;
        } else if (atom.IsMovingDoor || rules.Current.Doors.Match(sprite)) {
            atom.Box = View3DBox.Door;
        } else if (atom.IsOnWall && tiles.HalfWalls.TryGetValue(atom.Tile, out atom.HalfCorner)) {
            atom.Box = View3DBox.Half;
        } else if (sprite.MainIcon is { DMI: { } dmi } icon && dmi.GetHalfCorner(icon.IconState, icon.Direction) is { } corner) {
            atom.Box = View3DBox.Half;
            atom.HalfCorner = corner;
            tiles.HalfWalls[atom.Tile] = corner;
        }
    }

    /// <summary>
    /// Notes what an atom is for those on the tiles around it
    /// </summary>
    private void NoteTile(in Atom atom) {
        if (atom is { IsTurf: true, Kind: View3DKind.Flat })
            underFloor.NoteTurf(atom.Tile, atom.Base);
        else if ((IsPartOfRoom(atom) && !IsStub(atom)) || IsOnFloor(atom))
            tiles.Level.Add(atom.Tile);

        if (atom.IsTable) {
            tiles.Tables[atom.Tile] = atom.Sprite;
        } else if (atom.Kind == View3DKind.Block) {
            tiles.Boxes.Add(atom.Tile);
            if (atom is { IsWindowHigh: true, IsOpaque: false })
                tiles.Windows.Add(atom.Tile);
            if (atom.Box == View3DBox.Door)
                NoteDoor(atom);
            else
                tiles.Filled.Add(atom.Tile);
        } else if (atom.IsDoorModel) {
            if (atom.Box == View3DBox.Door) {
                tiles.Boxes.Add(atom.Tile);
                NoteDoor(atom);
            } else {
                tiles.Doorways.Add(atom.Tile);
            }
        } else if (atom.IsCurtain) {
            tiles.Curtains.Add(atom.Tile);
        } else if (atom.Kind == View3DKind.Grating) {
            tiles.Gratings.Add(atom.Tile);
            tiles.Filled.Add(atom.Tile); // Windows are often panes around a grille
        } else if (atom.Kind == View3DKind.Light && atom.Sprite.Plane == tiles.LightingPlane) {
            tiles.Lighting[atom.Tile] = atom.Sprite;
        } else if (atom.Kind == View3DKind.Fence) {
            tiles.FenceEdges.Add((atom.Tile, FenceFacing(atom.Sprite)));
        }
    }

    private void NoteDoor(in Atom atom) {
        var iconSize = overlay.IconSize;
        var size = atom.Sprite.MainIcon?.DMI?.IconSize ?? new Vector2i(iconSize, iconSize);
        var along = DoorDrawer.IsWideEastWest(atom.Sprite, size.Y, iconSize) ? new Vector2i(1, 0) : new Vector2i(0, 1);

        tiles.Doors[atom.Tile] = atom.Sprite;
        for (var i = 1; i < size.X / iconSize; i++) {
            tiles.Boxes.Add(atom.Tile + along * i);
            tiles.Level.Add(atom.Tile + along * i);
        }
    }

    /// <summary>
    /// Works out where an atom stands
    /// </summary>
    /// <returns>False if it's on a wall the player has no line of sight to</returns>
    private bool PlaceOnGround(ref Atom atom) {
        // A card stands half a tile north of its sprite's bottom edge: on its tile's middle, unless its pixel offset
        // moves it. Its overlays stand with it.
        var iconSize = overlay.IconSize;
        var position = atom.Sprite.Position;
        var iconWidth = atom.Sprite.MainIcon?.DMI?.IconSize.X ?? iconSize;
        var middle = atom.Base + new Vector2(0.5f);
        atom.Anchor = position with { X = position.X + iconWidth / (2f * iconSize) };

        switch (atom.Kind) {
            case View3DKind.Upright when AtomShapes.IsCentred(atom.Sprite, atom.Base, iconSize):
                atom.IsCloud = true;
                atom.Anchor = atom.Base + new Vector2(0.5f, 0);
                atom.Ground = middle;
                return true;
            case View3DKind.Upright:
                atom.Ground = atom.Anchor + new Vector2(0, 0.5f);
                return !IsOnHiddenWall(atom.Ground - atom.Base, atom.Tile);
            case View3DKind.Panel:
                atom.Ground = atom.Panel.Center;
                return true;
            case View3DKind.Fence:
                atom.Ground = middle + (Vector2)View3DTurn.FacingStep(FenceFacing(atom.Sprite)) * (0.5f - FenceDrawer.Thickness / 2);
                return true;
            default:
                atom.Ground = middle;
                return true;
        }
    }

    /// <summary>
    /// Whether a card is moved onto a wall the player has no line of sight to. With nothing to hang on, it'd stand in the
    /// fog that covers the wall: a sign on the tile of an airlock, for the wall beside it.
    /// </summary>
    /// <param name="into">Where it stands, from its own tile's bottom-left corner</param>
    /// <param name="tile">Its own tile</param>
    private bool IsOnHiddenWall(Vector2 into, Vector2i tile) {
        var step = WallMounting.StepOffTile(into);

        return step != Vector2i.Zero && !sight.SeesTurfs && tiles.Find(tile + step) is { OpaqueTurf: true, Visibility: 0 };
    }

    /// <summary>
    /// Gives one of an atom's sprites what was decided for the atom
    /// </summary>
    private void Apply(in Atom atom, RendererMetaData sprite) {
        var into = sprite.View3D;
        var isText = !string.IsNullOrWhiteSpace(sprite.Maptext) && sprite.MaptextSize?.X > overlay.IconSize;

        into.Kind = isText ? View3DKind.Text : atom.Kind;
        into.Box = atom.Box;
        into.HalfCorner = atom.HalfCorner;
        into.Footprint = atom.Footprint;
        into.AtomBase = atom.Base;
        into.AtomTile = atom.Tile;
        into.Atom = atom.Sprite;
        into.IsTurf = atom.IsTurf;
        into.Anchor2D = atom.Anchor;
        into.Ground = atom.Ground;
        into.HangsOnWindow = atom.IsWindowHigh;
        into.PanelFootprint = atom.Panel;
        into.PanelGlass = sprite == atom.Sprite ? atom.Glass : null;
        into.Seen = atom.Sprite.View3D.Seen;
        into.IsBoxyRelief = atom.IsBoxyRelief;

        if (atom is { Kind: View3DKind.Block, Box: View3DBox.Door } && sprite.MainIcon is { } doorIcon)
            into.Heading = DoorDrawer.HeadingOf(doorIcon, overlay.IconSize);
        else if (atom.Kind == View3DKind.Fence) // As it's drawn facing south: the only way it's drawn from the front
            into.Heading = FenceFacing(sprite);
    }

    private static int FenceFacing(RendererMetaData sprite) {
        return View3DTurn.FacingOf(sprite.MainIcon?.Direction ?? AtomDirection.South);
    }
}
