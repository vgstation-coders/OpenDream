using OpenDreamShared.Dream;

namespace OpenDreamClient.Rendering;

/// <summary>
/// How much of each tile an eye has line of sight to, past tiles that are opaque, and exactly which part. BYOND's view
/// algorithm only says yes or no for each whole tile.
/// </summary>
/// <remarks>
/// Positions are in tiles, from the bottom-left corner of the eye's own tile. The eye's own tile never hides anything.
/// <para>
/// Seen from the eye, a tile spans a range of angles. Going outwards, the angles that opaque tiles span are added up, so
/// the part of a tile that's hidden is the part at angles already added.
/// </para>
/// </remarks>
public sealed class SightLines {
    public enum Sight : byte {
        /// <summary>None of the tile is seen</summary>
        Hidden,

        /// <summary>Some of the tile is hidden. <see cref="Shades"/> says which.</summary>
        Part,

        /// <summary>All of the tile is seen</summary>
        Whole
    }

    /// <summary>
    /// The part of a tile between two lines from the eye, which is hidden or is the soft edge of what's hidden
    /// </summary>
    /// <param name="Tile">The tile, from the eye's</param>
    /// <param name="From">The angle of the line on its clockwise side, in radians</param>
    /// <param name="To">The angle of the line on its counterclockwise side</param>
    /// <param name="FromAlpha">How hidden it is along the first line, from 0 to 1</param>
    /// <param name="ToAlpha">How hidden it is along the second line</param>
    public readonly record struct Shade(Vector2i Tile, float From, float To, float FromAlpha, float ToAlpha) {
        public bool IsSoft => FromAlpha < 1 || ToAlpha < 1;
    }

    /// <summary>
    /// A point of a shade's outline
    /// </summary>
    public readonly record struct ShadePoint(Vector2 Position, float Alpha);

    /// <summary>
    /// How wide the soft edge of what's hidden is, in radians. It's on the side that's seen.
    /// </summary>
    public const float SoftEdge = 0.008f;

    /// <summary>
    /// Angles this close are the same, such as those of two walls that meet
    /// </summary>
    private const float Tolerance = 0.0001f;

    private const float Turn = MathF.PI * 2;

    /// <summary>
    /// The hidden and soft parts of the tiles that aren't opaque, and are seen at least in part
    /// </summary>
    public IReadOnlyList<Shade> Shades => _shades;

    private readonly List<Shade> _shades = new();

    /// <summary>
    /// The angles behind opaque tiles so far, lowest first, none touching. Angles from -pi to 2 pi, so the angles half a
    /// turn away are in here twice, and every tile's range is in one piece.
    /// </summary>
    private readonly List<(float From, float To)> _blocked = new();

    private ViewAlgorithm.Tile?[,] _tiles = new ViewAlgorithm.Tile?[0, 0];
    private Vector2 _eye;
    private Vector2i _eyeIndex;
    private Sight[,] _sight = new Sight[0, 0];
    private float[,] _cornerAngles = new float[0, 0];

    /// <summary>
    /// Every tile from the eye's, in an order where any that could hide another is before it
    /// </summary>
    private Vector2i[] _outwards = [];

    // For Outline()
    private readonly List<ShadePoint> _outline = new();
    private readonly List<ShadePoint> _clipped = new();

    /// <summary>
    /// Works out what the eye sees
    /// </summary>
    /// <param name="tiles">The tiles around the eye. Null ones are off the map.</param>
    /// <param name="eyeIndex">Where the eye's tile is in <paramref name="tiles"/></param>
    /// <param name="eye">The eye</param>
    public void Update(ViewAlgorithm.Tile?[,] tiles, Vector2i eyeIndex, Vector2 eye) {
        int width = tiles.GetLength(0), height = tiles.GetLength(1);

        if (_sight.GetLength(0) != width || _sight.GetLength(1) != height || _eyeIndex != eyeIndex || _outwards.Length == 0) {
            _sight = new Sight[width, height];
            _cornerAngles = new float[width + 1, height + 1];
            _outwards = OrderOutwards(width, height, eyeIndex);
        }

        // Off the edge of its tile, or it'd have no angle to the tile's corners
        eye = Vector2.Clamp(eye, new Vector2(0.001f), new Vector2(0.999f));

        _tiles = tiles;
        _eye = eye;
        _eyeIndex = eyeIndex;
        _shades.Clear();
        _blocked.Clear();

        for (var x = 0; x <= width; x++) {
            for (var y = 0; y <= height; y++)
                _cornerAngles[x, y] = MathF.Atan2(y - eyeIndex.Y - eye.Y, x - eyeIndex.X - eye.X);
        }

        foreach (var offset in _outwards) {
            var index = eyeIndex + offset;
            var tile = tiles[index.X, index.Y];

            if (offset == Vector2i.Zero) {
                _sight[index.X, index.Y] = Sight.Whole;
                continue;
            }

            if (tile == null) {
                _sight[index.X, index.Y] = Sight.Hidden;
                continue;
            }

            var (from, to) = AnglesOf(index);
            var sight = SightOf(from, to);

            _sight[index.X, index.Y] = sight;
            if (sight == Sight.Hidden)
                continue; // It can't hide anything that isn't already

            if (tile.Opaque) {
                Block(from, to);
                Block(from - Turn, to - Turn);
                Block(from + Turn, to + Turn);
            } else if (sight == Sight.Part) {
                AddShades(offset, from, to);
            }
        }
    }

    /// <summary>
    /// How much of a tile the eye sees
    /// </summary>
    /// <param name="offset">The tile, from the eye's</param>
    public Sight this[Vector2i offset] {
        get {
            var index = _eyeIndex + offset;

            return index is { X: >= 0, Y: >= 0 } && index.X < _sight.GetLength(0) && index.Y < _sight.GetLength(1)
                ? _sight[index.X, index.Y]
                : Sight.Hidden;
        }
    }

    /// <summary>
    /// Whether the eye has line of sight to a point. It has none to a point on an opaque tile.
    /// </summary>
    public bool Sees(Vector2 point) {
        var direction = point - _eye;
        int x = 0, y = 0;
        int endX = (int)MathF.Floor(point.X), endY = (int)MathF.Floor(point.Y);
        int stepX = Math.Sign(endX), stepY = Math.Sign(endY);

        // How far along the line the next column and row of tiles start, and how far apart they are, the point being at 1
        var nextX = stepX == 0 ? float.MaxValue : ((stepX > 0 ? 1 : 0) - _eye.X) / direction.X;
        var nextY = stepY == 0 ? float.MaxValue : ((stepY > 0 ? 1 : 0) - _eye.Y) / direction.Y;
        var apartX = stepX == 0 ? 0 : stepX / direction.X;
        var apartY = stepY == 0 ? 0 : stepY / direction.Y;

        while (x != endX || y != endY) {
            if (y == endY || (x != endX && nextX < nextY)) {
                x += stepX;
                nextX += apartX;
            } else {
                y += stepY;
                nextY += apartY;
            }

            int indexX = _eyeIndex.X + x, indexY = _eyeIndex.Y + y;
            if (indexX < 0 || indexY < 0 || indexX >= _tiles.GetLength(0) || indexY >= _tiles.GetLength(1) ||
                _tiles[indexX, indexY]?.Opaque != false)
                return false;
        }

        return true;
    }

    /// <summary>
    /// The outline of a shade, a convex polygon. Empty if rounding left nothing of it.
    /// </summary>
    /// <returns>The same list each time</returns>
    public IReadOnlyList<ShadePoint> Outline(Shade shade) {
        _outline.Clear();
        for (var i = 0; i < 4; i++)
            _outline.Add(new(shade.Tile + new Vector2(i is 1 or 2 ? 1 : 0, i >= 2 ? 1 : 0), 0));

        Clip(new Vector2(-MathF.Sin(shade.From), MathF.Cos(shade.From)));
        Clip(new Vector2(MathF.Sin(shade.To), -MathF.Cos(shade.To)));
        if (_outline.Count < 3) {
            _outline.Clear();
            return _outline;
        }

        for (var i = 0; i < _outline.Count; i++) {
            var position = _outline[i].Position;
            var alpha = shade.FromAlpha;

            if (shade.IsSoft) { // A narrow range of angles, so how far across it this is goes by the distance from the line
                var fromEye = position - _eye;
                var across = -MathF.Sin(shade.From) * fromEye.X + MathF.Cos(shade.From) * fromEye.Y;
                var width = fromEye.Length() * (shade.To - shade.From);

                alpha = MathHelper.Lerp(shade.FromAlpha, shade.ToAlpha, width <= 0 ? 0.5f : Math.Clamp(across / width, 0f, 1f));
            }

            _outline[i] = new(position, alpha);
        }

        return _outline;
    }

    /// <summary>
    /// Cuts off the outline past a line through the eye
    /// </summary>
    /// <param name="inside">At a right angle to the line, towards what's kept</param>
    private void Clip(Vector2 inside) {
        _clipped.Clear();
        for (var i = 0; i < _outline.Count; i++) {
            Vector2 a = _outline[i].Position, b = _outline[(i + 1) % _outline.Count].Position;
            float insideA = Vector2.Dot(a - _eye, inside), insideB = Vector2.Dot(b - _eye, inside);

            if (insideA >= 0)
                _clipped.Add(new(a, 0));
            if (insideA >= 0 != insideB >= 0)
                _clipped.Add(new(Vector2.Lerp(a, b, insideA / (insideA - insideB)), 0));
        }

        _outline.Clear();
        _outline.AddRange(_clipped);
    }

    private static Vector2i[] OrderOutwards(int width, int height, Vector2i eyeIndex) {
        var offsets = new Vector2i[width * height];
        for (var i = 0; i < offsets.Length; i++)
            offsets[i] = new Vector2i(i / height, i % height) - eyeIndex;

        // A line from the eye only ever goes further out along each axis
        Array.Sort(offsets, (a, b) => {
            int aX = Math.Abs(a.X), aY = Math.Abs(a.Y), bX = Math.Abs(b.X), bY = Math.Abs(b.Y);
            var ring = Math.Max(aX, aY).CompareTo(Math.Max(bX, bY));

            return ring != 0 ? ring : Math.Min(aX, aY).CompareTo(Math.Min(bX, bY));
        });

        return offsets;
    }

    /// <summary>
    /// The angles a tile spans. It's never more than half a turn, as the eye isn't inside it.
    /// </summary>
    private (float From, float To) AnglesOf(Vector2i index) {
        float a = _cornerAngles[index.X, index.Y], b = _cornerAngles[index.X + 1, index.Y];
        float c = _cornerAngles[index.X, index.Y + 1], d = _cornerAngles[index.X + 1, index.Y + 1];
        var from = MathF.Min(MathF.Min(a, b), MathF.Min(c, d));
        var to = MathF.Max(MathF.Max(a, b), MathF.Max(c, d));
        if (to - from <= MathF.PI + Tolerance)
            return (from, to);

        // It's across the direction where angles go from pi to -pi
        a = Unwrap(a);
        b = Unwrap(b);
        c = Unwrap(c);
        d = Unwrap(d);
        return (MathF.Min(MathF.Min(a, b), MathF.Min(c, d)), MathF.Max(MathF.Max(a, b), MathF.Max(c, d)));

        static float Unwrap(float angle) => angle < 0 ? angle + Turn : angle;
    }

    private Sight SightOf(float from, float to) {
        var sight = Sight.Whole;
        foreach (var blocked in _blocked) {
            if (blocked.From <= from + Tolerance && blocked.To >= to - Tolerance)
                return Sight.Hidden;
            if (blocked.From < to + SoftEdge && blocked.To > from - SoftEdge)
                sight = Sight.Part;
        }

        return sight;
    }

    private void Block(float from, float to) {
        from = MathF.Max(from, -MathF.PI);
        to = MathF.Min(to, Turn);
        if (from >= to)
            return;

        var index = 0;
        while (index < _blocked.Count && _blocked[index].To < from - Tolerance)
            index++;

        var end = index;
        for (; end < _blocked.Count && _blocked[end].From <= to + Tolerance; end++) {
            from = MathF.Min(from, _blocked[end].From);
            to = MathF.Max(to, _blocked[end].To);
        }

        _blocked.RemoveRange(index, end - index);
        _blocked.Insert(index, (from, to));
    }

    private void AddShades(Vector2i tile, float from, float to) {
        foreach (var blocked in _blocked) {
            float hiddenFrom = MathF.Max(blocked.From, from), hiddenTo = MathF.Min(blocked.To, to);

            if (hiddenTo > hiddenFrom)
                _shades.Add(new(tile, hiddenFrom, hiddenTo, 1, 1));
            if (blocked.From > from && blocked.From - SoftEdge < to)
                _shades.Add(new(tile, blocked.From - SoftEdge, blocked.From, 0, 1));
            if (blocked.To < to && blocked.To + SoftEdge > from)
                _shades.Add(new(tile, blocked.To, blocked.To + SoftEdge, 1, 0));
        }
    }
}
