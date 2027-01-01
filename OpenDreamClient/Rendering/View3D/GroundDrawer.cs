using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Which of the planes that <see cref="GroundDrawer"/> adds something to is being drawn
/// </summary>
internal enum PlanePass : byte {
    /// <summary>None of them</summary>
    None,

    /// <summary>What stands up, see <see cref="WorldPlane"/></summary>
    World,

    /// <summary>The lighting plane</summary>
    Light,

    /// <summary>What can be clicked of what stands up</summary>
    MouseMap
}

/// <summary>
/// Draws what the 3D view adds to the planes, among their own sprites: fog, shadows, the cover over ground that's out of
/// sight, the sides of holes in the floor, and the light on what stands up
/// </summary>
internal sealed class GroundDrawer(IView3DOverlay overlay, View3DTiles tiles, WorldPlane world, Fog fog, FogDrawer fogDrawer,
    ShadeDrawer shade, CardShadows shadows, StandingLight standing, ModelDrawer models, ReliefDrawer reliefs, HoleDrawer holes, WaterDrawer water) {
    private PlanePass _pass;
    private int _nextFog;

    /// <summary>
    /// The light still has to be taken off ground that's out of sight
    /// </summary>
    private bool _shadesLight;

    /// <summary>
    /// Forgets the last frame's sprites
    /// </summary>
    public void Clear() {
        standing.Clear();
        holes.Clear();
    }

    /// <summary>
    /// Draws what goes under a plane's sprites
    /// </summary>
    public void Begin(DreamPlane plane) {
        holes.DrawSides(plane);
        _nextFog = 0;
        _shadesLight = false;
        if (plane == world.Plane)
            _pass = PlanePass.World;
        else if (tiles.LightingPlane != int.MaxValue && overlay.Planes.GetValueOrDefault(tiles.LightingPlane) == plane)
            _pass = PlanePass.Light;
        else
            _pass = PlanePass.None;

        if (_pass == PlanePass.None)
            return;

        if (_pass == PlanePass.World) {
            fogDrawer.FindVision();
            water.Draw();
        } else {
            standing.Restart();
            if (!overlay.IsDrawingCoverage) { // It's the same as for the plane itself
                standing.Collect(world.Plane!.Sprites);
                _shadesLight = tiles.ShowsUnlit; // Without light, the ground is covered no less
            }
        }

        fogDrawer.DrawUnder(_pass);
        if (_pass != PlanePass.World)
            return;

        fogDrawer.DrawEdges();
        shade.Draw();
        shadows.Draw(plane.Sprites);
    }

    /// <summary>
    /// Starts a plane's mouse map, where the fog and ground that's out of sight stop clicks on what they hide
    /// </summary>
    public void BeginMouseMap(DreamPlane plane) {
        _nextFog = 0;
        _pass = plane == world.Plane ? PlanePass.MouseMap : PlanePass.None;
        if (_pass != PlanePass.None)
            shade.BlockClicks();
    }

    /// <summary>
    /// Draws what goes behind a sprite, before it's drawn
    /// </summary>
    public void DrawBehind(DrawingHandleWorld handle, Vector2i renderTargetSize, RendererMetaData sprite) {
        // On the lighting plane, the lighting that lies flat comes first
        if (_pass == PlanePass.None || sprite is { IsScreen: false, View3D: { StandsUp: false, Seen: View3DSeen.Normally } })
            return;

        ShadeLight();
        while (_pass == PlanePass.Light && standing.Next is { } next && (sprite.IsScreen || WorldPlane.DrawOrder(next, sprite) <= 0)) {
            DrawFogBehind(next);
            standing.DrawNext(handle, renderTargetSize);
        }

        DrawFogBehind(sprite);
    }

    /// <summary>
    /// Draws what's left to draw, after a plane's sprites
    /// </summary>
    public void End(DrawingHandleWorld handle, Vector2i renderTargetSize) {
        ShadeLight();
        while (_pass == PlanePass.Light && standing.Next is { } next) {
            DrawFogBehind(next);
            standing.DrawNext(handle, renderTargetSize);
        }

        reliefs.Flush();
        models.Flush();
        if (_pass != PlanePass.None) {
            while (_nextFog < fog.Patches.Count)
                fogDrawer.Draw(fog.Patches[_nextFog++], _pass);
        }

        _pass = PlanePass.None;
    }

    /// <summary>
    /// Draws the cover over ground that's out of sight onto the lighting plane, once: after the lighting that lies flat
    /// </summary>
    private void ShadeLight() {
        if (!_shadesLight)
            return;

        _shadesLight = false;
        shade.DrawOnLight();
    }

    private void DrawFogBehind(RendererMetaData sprite) {
        if (_nextFog >= fog.Patches.Count)
            return;

        reliefs.Flush();
        models.Flush(sprite);
        while (_nextFog < fog.Patches.Count && fog.Patches[_nextFog].IsBehind(sprite))
            fogDrawer.Draw(fog.Patches[_nextFog++], _pass);
    }
}
