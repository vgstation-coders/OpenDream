using OpenDreamShared.Dream;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// The 3D view's tilted perspective camera. It only tilts and turns about the point of the ground it looks at.
/// </summary>
/// <remarks>
/// Positions are in map coordinates: tiles, x east, y north and z up. What the camera sees is put back into the map
/// coordinates of the 2D view it takes the place of, so whatever draws or clicks in 2D goes on working: at
/// <see cref="Target"/>, things are as big as in 2D.
/// </remarks>
internal sealed class View3DCamera {
    /// <summary>
    /// The most tiles the camera looks out in any direction. RT sends entities within net.pvs_range (25) of the eye.
    /// </summary>
    public const int MaxRange = 24;

    /// <summary>
    /// How quickly the camera turns to a new heading (1/seconds): it closes about 70% of the gap each tenth of a second
    /// </summary>
    private const float TurnRate = 12f;

    /// <summary>The part of the map the 2D view shows</summary>
    public Box2 View { get; private set; }

    /// <summary>Pixels per tile</summary>
    public int IconSize { get; private set; } = 32;

    /// <summary>The point of the ground the camera looks at</summary>
    public Vector2 Target { get; private set; }

    /// <summary>The middle of the view, where <see cref="Target"/> shows</summary>
    public Vector2 ScreenCenter { get; private set; }

    /// <summary>The way the camera looks, on the ground</summary>
    public Vector2 Forward { get; private set; }

    /// <summary>The way to the camera's right, on the ground</summary>
    public Vector2 Right { get; private set; }

    public Vector3 Position { get; private set; }
    public Vector2 GroundPosition { get; private set; }

    /// <summary>
    /// The heading nearest the way the camera looks: 0 north, 1 east, 2 south, 3 west
    /// </summary>
    public int Quarter { get; private set; }

    /// <summary>
    /// What's needed to find the ground that shows somewhere, see <see cref="GroundOffset"/>
    /// </summary>
    public DreamViewOverlay.GroundCamera Ground => new(Target, Forward, new(_sin, _cos), _distance);

    /// <summary>
    /// The sine and cosine of the tilt, and how far the camera is from what it looks at in tiles
    /// </summary>
    public Vector3 Lens => new(_sin, _cos, _distance);

    private float _sin, _cos, _distance; // Of the tilt, and to what it looks at
    private float _lead; // How far ahead of what the camera looks at the player stands

    /// <summary>
    /// The way the camera looks, in radians clockwise from north. Null until it's first turned somewhere.
    /// </summary>
    private float? _yaw;

    /// <summary>
    /// Turns the camera towards a heading for a frame: smoothly, unless it hasn't looked anywhere yet
    /// </summary>
    /// <param name="heading">In quarter turns clockwise from north</param>
    /// <param name="seconds">How long since the last frame</param>
    public void TurnTowards(int heading, float seconds) {
        var target = View3DTurn.Wrap(heading) * MathF.PI / 2;

        if (_yaw is { } yaw) {
            var turn = WrapAngle(target - yaw);
            var share = 1f - MathF.Exp(-TurnRate * seconds);
            _yaw = MathF.Abs(turn) < 0.001f ? target : WrapAngle(yaw + turn * share);
        } else {
            _yaw = target;
        }
    }

    /// <summary>
    /// Has the next <see cref="TurnTowards"/> go straight to its heading
    /// </summary>
    public void ForgetHeading() {
        _yaw = null;
    }

    /// <summary>
    /// Sets up the camera for a frame, once it's been turned
    /// </summary>
    /// <param name="view">The part of the map the 2D view shows, with the player in the middle</param>
    /// <param name="iconSize">Pixels per tile</param>
    /// <param name="tiltDegrees">How far it's tilted up from looking straight down</param>
    /// <param name="distance">How far away it is from what it looks at, in tiles</param>
    /// <param name="framing">How far up the view the player stands, from 0 to 1</param>
    public void SetUp(Box2 view, int iconSize, float tiltDegrees, float distance, float framing) {
        var yaw = _yaw ?? 0;
        var tilt = MathHelper.DegreesToRadians(Math.Clamp(tiltDegrees, 0f, 75f));

        _sin = MathF.Sin(tilt);
        _cos = MathF.Cos(tilt);
        _distance = Math.Max(2f, distance);
        Quarter = View3DTurn.Wrap((int)MathF.Round(yaw / (MathF.PI / 2)));
        Forward = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
        Right = new Vector2(Forward.Y, -Forward.X);
        View = view;
        IconSize = iconSize;
        ScreenCenter = view.Center;
        Position = new Vector3(0, 0, _distance * _cos);

        // The player stands ahead of what the camera looks at by however far the ground shown at their height on the screen is
        _lead = GroundOffset(new Vector2(0, (Math.Clamp(framing, 0.1f, 0.9f) - 0.5f) * view.Height))?.Y ?? 0;
        Target = view.Center - Forward * _lead;
        GroundPosition = Target - Forward * (_distance * _sin);
        Position = new Vector3(GroundPosition.X, GroundPosition.Y, _distance * _cos);
    }

    /// <summary>
    /// The tiles the camera can see: far more ahead of it than the 2D view, where the ground recedes. The same whichever
    /// way the camera looks, so turning it doesn't redo the tile visibility every frame.
    /// </summary>
    /// <param name="view">The tiles the 2D view shows</param>
    public ViewRange TileRange(ViewRange view) {
        float reach = Math.Max(view.CenterX, view.CenterY);
        var half = View.Size / 2;

        for (var i = 0; i < 4; i++) {
            var corner = new Vector2((i & 1) == 0 ? -half.X : half.X, (i & 2) == 0 ? -half.Y : half.Y);
            var ground = GroundOffset(corner);
            if (ground == null) { // Looking above the horizon
                reach = MaxRange;
                break;
            }

            reach = Math.Max(reach, Math.Max(Math.Abs(ground.Value.X), Math.Abs(ground.Value.Y - _lead)));
        }

        // The tops of walls past the far edge still show
        var range = Math.Clamp((int)MathF.Ceiling(reach) + 2, Math.Max(view.CenterX, view.CenterY), MaxRange);
        return new ViewRange(range * 2 + 1, range * 2 + 1);
    }

    /// <summary>
    /// Where a point in the 3D world shows up in the 2D view
    /// </summary>
    /// <param name="point">The point: its map coordinates, and its height above the ground in tiles</param>
    /// <param name="projected">Where it shows up, in the 2D view's map coordinates</param>
    /// <param name="scale">How much bigger things are there than in the 2D view</param>
    /// <returns>False if the point is behind the camera</returns>
    public bool Project(Vector3 point, out Vector2 projected, out float scale) {
        var d = point - Position;
        var ahead = d.X * Forward.X + d.Y * Forward.Y;
        var side = d.X * Right.X + d.Y * Right.Y;
        var depth = ahead * _sin - d.Z * _cos;
        if (depth < 0.05f) {
            projected = default;
            scale = 0;
            return false;
        }

        scale = _distance / depth;
        projected = ScreenCenter + new Vector2(side, ahead * _cos + d.Z * _sin) * scale;
        return true;
    }

    /// <summary>
    /// The point on the ground shown at a point of the 2D view's map coordinates, or null if no ground is
    /// </summary>
    public Vector2? ScreenToGround(Vector2 viewPosition) {
        return GroundOffset(viewPosition - ScreenCenter) is { } offset ? Target + Right * offset.X + Forward * offset.Y : null;
    }

    /// <summary>
    /// The point this high up that shows where a point of the ground does, in tiles
    /// </summary>
    public Vector2 RaiseTo(float height, Vector2 ground) {
        return Vector2.Lerp(ground, GroundPosition, height / Position.Z);
    }

    /// <summary>
    /// How far ahead of the camera a point on the ground is. It only ever turns about what it looks at, so drawing things
    /// from far to near goes by this.
    /// </summary>
    public float DepthOf(Vector2 ground) {
        return Vector2.Dot(ground, Forward);
    }

    /// <summary>
    /// How far to either side of the middle of the view a point on the ground is
    /// </summary>
    public float LateralOf(Vector2 ground) {
        return MathF.Abs(Vector2.Dot(ground - Target, Right));
    }

    /// <summary>
    /// From map coordinates to icon pixels down from the top-left of a render target that shows <see cref="View"/>
    /// </summary>
    /// <param name="map">The point</param>
    /// <param name="targetSize">The render target's size, in icon pixels</param>
    public Vector2 MapToTarget(Vector2 map, Vector2i targetSize) {
        return new Vector2((map.X - View.Left) * IconSize, targetSize.Y - (map.Y - View.Bottom) * IconSize);
    }

    /// <summary>
    /// The other way around from <see cref="MapToTarget"/>
    /// </summary>
    public Vector2 TargetToMap(Vector2 pixel, Vector2i targetSize) {
        return new Vector2(pixel.X / IconSize + View.Left, (targetSize.Y - pixel.Y) / IconSize + View.Bottom);
    }

    /// <summary>
    /// Where the line of sight through a point of the screen meets the ground, relative to what the camera looks at
    /// </summary>
    /// <param name="screenOffset">The point, in tiles from the middle of the view</param>
    /// <returns>Tiles to the camera's right and ahead of it, or null if that line of sight never meets the ground</returns>
    private Vector2? GroundOffset(Vector2 screenOffset) {
        var a = screenOffset.X / _distance;
        var b = screenOffset.Y / _distance;
        var direction = new Vector3(a, b * _cos + _sin, b * _sin - _cos); // Right, ahead, up
        if (direction.Z > -0.01f)
            return null;

        var distance = -Position.Z / direction.Z;
        return new Vector2(direction.X * distance, direction.Y * distance - _distance * _sin);
    }

    /// <summary>
    /// The same angle, between -π and π
    /// </summary>
    private static float WrapAngle(float angle) {
        angle %= MathF.Tau;
        if (angle > MathF.PI)
            angle -= MathF.Tau;
        else if (angle < -MathF.PI)
            angle += MathF.Tau;

        return angle;
    }
}
