using OpenDreamShared.Dream;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Lays fog over what the player can't see (opendream.view3d_fog)
/// </summary>
/// <remarks>
/// Tiles the player can't see draw nothing, so on their own they're black holes in the ground. Instead fog lies over
/// them, as high as walls: it runs on from the top of the wall in front of a room, and slopes down to the ground where
/// there's no wall, so it hardly hides the floor behind it. It goes on the 3D world plane among what stands up, far to
/// near, and it's lit on the lighting plane, which has no light there otherwise (<see cref="FogDrawer"/>).
/// Floor in the player's line of sight that's too dark to see is dark rather than unknown, so it's only filled in on the
/// ground. So is what's hidden by something that isn't a box, such as smoke or a mech, as fog would stand up behind it.
/// Space stays black, unless it's a gap among tiles the player can't see.
/// </remarks>
internal sealed class Fog(IView3DOverlay overlay, View3DCamera camera, ClientView3DRulesManager rules, View3DTiles tiles, View3DSight sight,
    TurfMatcher openTurfs, TileLighting lighting) {
    /// <summary>
    /// The light of the fog, where there's nothing else to go by
    /// </summary>
    public static readonly Color Light = TileLighting.Gray(0.3f);

    /// <summary>
    /// Some fog to draw: one tile, or more across the view if they're all level and as dark as it gets
    /// </summary>
    /// <param name="Right">Its first tile's place in <see cref="Cover"/>, to the right</param>
    /// <param name="Ahead">Its place in <see cref="Cover"/>, ahead</param>
    /// <param name="Length">How many tiles to the right it goes</param>
    /// <param name="Depth">As <see cref="View3DSprite.Depth"/></param>
    /// <param name="Lateral">As <see cref="View3DSprite.Lateral"/></param>
    public readonly record struct Patch(int Right, int Ahead, int Length, float Depth, float Lateral) {
        /// <summary>Whether a sprite goes after this, so the fog is behind it</summary>
        public bool IsBehind(RendererMetaData sprite) {
            return sprite.IsScreen || (Depth >= sprite.View3D.Depth - 0.01f &&
                                       (Depth >= sprite.View3D.Depth + 0.01f || Lateral >= sprite.View3D.Lateral));
        }
    }

    public readonly FogCover Cover = new();

    /// <summary>
    /// This frame's fog, in the order it's drawn
    /// </summary>
    public readonly List<Patch> Patches = new();

    /// <summary>
    /// Fog that lies on the ground, and the light on it
    /// </summary>
    public readonly List<(Patch Patch, Color Light)> Low = new();

    /// <summary>
    /// Floor that's too dark to see
    /// </summary>
    public readonly List<Patch> DarkPatches = new();

    /// <summary>
    /// The places of tiles the player sees that fog comes down next to
    /// </summary>
    public readonly List<(int Right, int Ahead)> Edges = new();

    private readonly Dictionary<Vector2i, Color> _lowLight = new(); // By the place of the tile in Cover

    public void Clear() {
        Patches.Clear();
        Low.Clear();
        DarkPatches.Clear();
        Edges.Clear();
        _lowLight.Clear();
    }

    /// <summary>
    /// Lays this frame's fog, once every box the player sees is known
    /// </summary>
    /// <param name="eyeCorner">The bottom-left corner of the eye's tile, in map coordinates</param>
    public void Lay(Vector2 eyeCorner) {
        Cover.SetUp(camera.Quarter, tiles.Range.CenterX + 1, eyeCorner);
        for (var ahead = 0; ahead < Cover.Width; ahead++) {
            for (var right = 0; right < Cover.Width; right++)
                Cover[right, ahead] = CoverOf(tiles.EyeTile + Cover.OffsetOf(right, ahead));
        }

        Cover.CoverGaps();
        Lower();
        Cover.FindCorners();

        // Far to near, and from the sides to the middle, as WorldPlane.DrawOrder
        for (var ahead = Cover.Width - 1; ahead >= 0; ahead--) {
            AddRuns(ahead);
            for (var aside = Cover.Reach; aside >= 0; aside--) {
                AddTile(Cover.Reach - aside, ahead);
                if (aside != 0)
                    AddTile(Cover.Reach + aside, ahead);
            }
        }
    }

    /// <summary>
    /// What covers the tile this far from the eye's, if there's any fog
    /// </summary>
    public TileCover CoverAt(Vector2i offset) {
        if (Patches.Count == 0 && DarkPatches.Count == 0)
            return TileCover.Seen;

        return Cover.TryFind(offset, out var right, out var ahead) ? Cover[right, ahead] : TileCover.Seen;
    }

    /// <summary>
    /// Whether fog on the next tile covers the whole side of a box on a tile, see <see cref="FogCover.IsHighAgainst"/>
    /// </summary>
    public bool IsHighAgainst(Vector2i tile, Vector2i next) {
        return Patches.Count != 0 && Cover.IsHighAgainst(tile - tiles.EyeTile, next - tiles.EyeTile);
    }

    private TileCover CoverOf(Vector2i tile) {
        if (tiles.Find(tile) is not { } info)
            return TileCover.Open;

        if (overlay.IsTileDrawn(info))
            return tiles.Boxes.Contains(tile) ? TileCover.Box : TileCover.Seen;
        if (info.Opaque)
            return TileCover.Fog;
        if (openTurfs.Contains(tile))
            return TileCover.Open;

        var inSight = sight.IsActive ? sight.SeesSomeOf(tile) : (info.Visibility & ViewAlgorithm.VisibilityFlags.LineOfSight) != 0;
        return inSight ? TileCover.Dark : TileCover.Fog;
    }

    /// <summary>
    /// Lays the fog on the ground where what's first in the way from the eye isn't a box, but a mech or smoke
    /// </summary>
    private void Lower() {
        var any = false;
        foreach (var tile in tiles.OpaqueCards)
            any |= IsLow(tile);
        if (!any)
            return;

        for (var ahead = 0; ahead < Cover.Width; ahead++) {
            for (var right = 0; right < Cover.Width; right++) {
                if (Cover[right, ahead] != TileCover.Fog || FindFirstInTheWay(Cover.OffsetOf(right, ahead)) is not { } first || !IsLow(first))
                    continue;

                Cover[right, ahead] = TileCover.LowFog;
                _lowLight[new Vector2i(right, ahead)] = lighting.LightAt(first) ?? Light;
            }
        }

        return;

        // It hides what's behind it, but isn't as high as a wall
        bool IsLow(Vector2i tile) {
            return tiles.OpaqueCards.Contains(tile) && !tiles.Curtains.Contains(tile) && !tiles.Boxes.Contains(tile);
        }
    }

    /// <summary>
    /// The first opaque tile on the line from the eye's to the one this far from it
    /// </summary>
    private Vector2i? FindFirstInTheWay(Vector2i offset) {
        var steps = Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y));
        for (var step = 1; step < steps; step++) {
            var between = new Vector2i((int)MathF.Round(offset.X * step / (float)steps), (int)MathF.Round(offset.Y * step / (float)steps));

            if (tiles.IsOpaque(tiles.EyeTile + between))
                return tiles.EyeTile + between;
        }

        return null;
    }

    /// <summary>
    /// Adds a row's patches that are drawn before the single tiles in the row: fog that's level and dark for several tiles,
    /// fog on the ground and dark floor
    /// </summary>
    private void AddRuns(int ahead) {
        for (var right = 0; right < Cover.Width; right++) {
            var cover = Cover[right, ahead];
            if (cover is not (TileCover.Fog or TileCover.LowFog or TileCover.Dark))
                continue;

            var length = 0;
            while (right + length < Cover.Width && GoesOn(right + length, length)) {
                if (cover == TileCover.Fog)
                    tiles.HighFog.Add(tiles.EyeTile + Cover.OffsetOf(right + length, ahead));
                length++;
            }

            if (length == 0)
                continue;

            var patch = new Patch(right, ahead, length, camera.DepthOf(Cover.CenterOf(right, ahead)), float.MaxValue);
            if (cover == TileCover.Dark)
                DarkPatches.Add(patch);
            else if (cover == TileCover.LowFog)
                Low.Add((patch, _lowLight[new Vector2i(right, ahead)]));
            else
                Patches.Add(patch);

            right += length - 1;
            continue;

            bool GoesOn(int next, int soFar) => Cover[next, ahead] == cover &&
                                                (cover != TileCover.Fog || Cover.IsLevel(next, ahead, darkest: true)) &&
                                                (cover != TileCover.LowFog || soFar == 0) && // Each has its own light
                                                IsOnScreen(next, ahead);
        }
    }

    /// <summary>
    /// Adds the fog on a tile that isn't level or as dark as it gets, or the edge of the floor next to some
    /// </summary>
    private void AddTile(int right, int ahead) {
        switch (Cover[right, ahead]) {
            case TileCover.Seen:
                if ((Cover.IsEdge(right, ahead) || Cover.IsEdge(right + 1, ahead) || Cover.IsEdge(right, ahead + 1) ||
                     Cover.IsEdge(right + 1, ahead + 1)) && IsOnScreen(right, ahead))
                    Edges.Add((right, ahead));
                break;
            case TileCover.Fog when !Cover.IsLevel(right, ahead, darkest: true) && IsOnScreen(right, ahead):
                // Level fog hides the sides of what's next to it, like a box
                if (Cover.IsLevel(right, ahead, darkest: false))
                    tiles.HighFog.Add(tiles.EyeTile + Cover.OffsetOf(right, ahead));

                var center = Cover.CenterOf(right, ahead);
                Patches.Add(new Patch(right, ahead, 1, camera.DepthOf(center), camera.LateralOf(center)));
                break;
        }
    }

    /// <summary>
    /// Whether any fog on a tile may show: many more tiles are worked out than the camera sees
    /// </summary>
    private bool IsOnScreen(int right, int ahead) {
        if (!camera.Project(new Vector3(Cover.CenterOf(right, ahead), rules.Current.WallHeight / 2), out var shown, out var scale))
            return false;

        var margin = scale * (1f + rules.Current.WallHeight / 2);
        return MathF.Abs(shown.X - camera.ScreenCenter.X) <= camera.View.Width / 2 + margin &&
               MathF.Abs(shown.Y - camera.ScreenCenter.Y) <= camera.View.Height / 2 + margin;
    }
}
