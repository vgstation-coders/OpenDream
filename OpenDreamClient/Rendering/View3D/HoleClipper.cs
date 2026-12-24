using OpenDreamShared.Dream;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Cuts off the parts of what's under the floor that the floor around the hole hides from the camera: they aren't seen
/// through the square of their tile, at the height of the floor
/// </summary>
/// <remarks>
/// The floor drawn afterwards would cover most of them. It doesn't cover what's on a plane above it (blood, pumps), and bare
/// floor that's level is on the same plane as the bare floor in the hole.
/// </remarks>
internal sealed class HoleClipper(View3DCamera camera) {
    /// <summary>
    /// A corner of what's being cut
    /// </summary>
    public record struct Corner(Vector3 World, Vector2 UV, Color Color);

    /// <summary>
    /// How far past the edge of the hole things go on, in tiles. The camera puts corners on whole pixels, so they could leave
    /// a gap otherwise.
    /// </summary>
    public const float Slack = 0.01f;

    private List<Corner> _corners = new();
    private List<Corner> _cut = new();

    /// <summary>
    /// Cuts a convex shape that's under the floor, or level with it
    /// </summary>
    /// <param name="corners">Its corners, going round it</param>
    /// <param name="tile">The bottom-left corner of the hole's tile, in map coordinates</param>
    /// <param name="closed">The sides of the tile that the hole ends at. It goes on past the others.</param>
    /// <returns>The corners of what's left, or none. The list is used again for the next shape.</returns>
    public List<Corner> Cut(ReadOnlySpan<Corner> corners, Vector2 tile, AtomDirection closed) {
        _corners.Clear();
        foreach (var corner in corners)
            _corners.Add(corner);

        foreach (var step in BoxSides.Steps) {
            if ((closed & View3DTurn.DirectionOf(step)) == 0)
                continue;

            // How far out the edge is, and how far out the camera is
            var outward = (Vector2)step;
            var edge = Vector2.Dot(tile + new Vector2(0.5f), outward) + 0.5f + Slack;
            CutAlong(outward, edge, Vector2.Dot(camera.GroundPosition, outward));
            if (_corners.Count == 0)
                break;
        }

        return _corners;
    }

    /// <summary>
    /// Cuts off what's on the far side of the plane through the camera and one edge of the hole
    /// </summary>
    private void CutAlong(Vector2 outward, float edge, float cameraOut) {
        _cut.Clear();
        for (var i = 0; i < _corners.Count; i++) {
            Corner from = _corners[i], to = _corners[(i + 1) % _corners.Count];
            float fromPast = Past(from.World), toPast = Past(to.World);

            if (fromPast <= 0)
                _cut.Add(from);
            if (fromPast <= 0 == toPast <= 0)
                continue;

            var along = fromPast / (fromPast - toPast);
            _cut.Add(new Corner(Vector3.Lerp(from.World, to.World, along), Vector2.Lerp(from.UV, to.UV, along),
                Color.InterpolateBetween(from.Color, to.Color, along)));
        }

        (_corners, _cut) = (_cut, _corners);
        if (_corners.Count < 3)
            _corners.Clear();

        return;

        // More than 0 if the line from the camera to a point meets the floor past the edge
        float Past(Vector3 point) {
            var pointOut = point.X * outward.X + point.Y * outward.Y;
            return (pointOut - edge) * camera.Position.Z + (edge - cameraOut) * point.Z;
        }
    }
}
