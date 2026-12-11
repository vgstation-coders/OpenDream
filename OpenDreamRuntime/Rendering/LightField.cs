using OpenDreamShared.Rendering;

namespace OpenDreamRuntime.Rendering;

/// <summary>
/// What the tiles of a z-level are like, for <see cref="LightField"/>. Tiles are counted from (0, 0) at the bottom-left one.
/// </summary>
public interface ILightTiles {
    /// <summary>
    /// Whether a tile stops light
    /// </summary>
    public bool IsOpaque(Vector2i tile);

    /// <summary>
    /// The color of the light a tile's floor reflects, see <see cref="LightGrid.FloorTint"/>
    /// </summary>
    public Vector3 TintOf(Vector2i tile);
}

/// <summary>
/// The light on each tile of one z-level from the lights made with opendream_light(), as clients draw it, for DM code
/// (opendream_lumcount()). Not BYOND behaviour.
/// </summary>
/// <remarks>
/// Uses the same <see cref="LightGrid"/> as clients, the same way, so what a player sees on a tile is what DM code is told is
/// there. The only difference is the soft edges of shadows, which clients draw inside the tiles at a shadow's edge.
///
/// It's worked out in chunks, only where it's asked for. A chunk is kept until a light or a wall near enough to change it
/// does, and where each light shines is kept until it or the walls around it change.
/// </remarks>
public sealed class LightField {
    /// <summary>
    /// How many tiles wide and high the chunks the light is worked out in are
    /// </summary>
    public const int ChunkSize = 16;

    /// <summary>
    /// How big the area the light on a chunk is worked out in is: the chunk, and as far around it as light bounces from
    /// </summary>
    private const int AreaSize = ChunkSize + LightGrid.BounceMargin * 2;

    /// <summary>
    /// How many chunks away a light can be and still light a chunk, directly or by bouncing
    /// </summary>
    private const int LightChunks = (LightGrid.BounceMargin + LightGrid.MaxRange + 1 + ChunkSize - 1) / ChunkSize;

    /// <summary>
    /// How many chunks away a wall can be and still change the light on a chunk, by stopping a light that shines on it
    /// </summary>
    private const int WallChunks = (LightGrid.BounceMargin + LightGrid.MaxRange * 2 + 3 + ChunkSize - 1) / ChunkSize;

    private static readonly Vector2i[] Sides = [new(-1, 0), new(1, 0), new(0, -1), new(0, 1)];

    public Vector2i Size { get; }

    /// <summary>
    /// How much light bounces off floors and walls, from 0 to 1. Changing it starts all the light over.
    /// </summary>
    public float Bounce {
        get => _bounce;
        set {
            if (value.Equals(_bounce))
                return;

            _bounce = value;
            _settingsVersion++;
        }
    }

    private readonly ILightTiles _tiles;
    private readonly Vector2i _chunks;

    /// <summary>
    /// Whether each tile stops light. Only found once light is first asked for.
    /// </summary>
    private readonly LightGrid _walls = new();

    private bool _wallsFound;

    /// <summary>
    /// For each chunk, how many times a tile of it changed in a way that could change light: what stops light, or a floor's
    /// color
    /// </summary>
    private readonly int[] _wallVersions;

    /// <summary>
    /// For each chunk, how many times a light in it changed
    /// </summary>
    private readonly int[] _lightVersions;

    private int _settingsVersion;
    private float _bounce;

    private readonly Dictionary<int, FieldLight> _lights = new();
    private readonly List<int>?[] _lightsIn;
    private readonly Chunk?[] _chunkLight;

    // For working out a chunk's light, kept to be used again
    private readonly LightGrid _area = new();
    private readonly Vector3[] _direct = new Vector3[AreaSize * AreaSize];
    private readonly Vector3[] _tints = new Vector3[AreaSize * AreaSize];
    private readonly Vector3[] _bounced = new Vector3[AreaSize * AreaSize];

    /// <param name="size">How many tiles wide and high the z-level is</param>
    /// <param name="tiles">What its tiles are like</param>
    /// <param name="bounce">How much light bounces off floors and walls, from 0 to 1</param>
    public LightField(Vector2i size, ILightTiles tiles, float bounce) {
        Size = size;
        _tiles = tiles;
        _bounce = bounce;
        _chunks = new((size.X + ChunkSize - 1) / ChunkSize, (size.Y + ChunkSize - 1) / ChunkSize);
        _wallVersions = new int[_chunks.X * _chunks.Y];
        _lightVersions = new int[_chunks.X * _chunks.Y];
        _lightsIn = new List<int>?[_chunks.X * _chunks.Y];
        _chunkLight = new Chunk?[_chunks.X * _chunks.Y];
    }

    /// <summary>
    /// Makes a light, or changes or moves one
    /// </summary>
    /// <param name="id">The light's number</param>
    /// <param name="position">Where the light is, in tiles from the bottom-left corner of tile (0, 0)</param>
    /// <param name="range">How far it reaches, in tiles</param>
    /// <param name="color">Its color times its power</param>
    public void SetLight(int id, Vector2 position, float range, Vector3 color) {
        range = Math.Min(range, LightGrid.MaxRange);
        if (LightGrid.Reach(range) <= 0) { // A light this small lights nothing, as clients draw it
            RemoveLight(id);
            return;
        }

        var chunk = ChunkIndex(ChunkOf(LightGrid.TileOf(position)));

        if (_lights.TryGetValue(id, out var light)) {
            if (light.Position == position && light.Range.Equals(range) && light.Color == color)
                return;

            _lightVersions[light.InChunk]++;
            if (light.InChunk != chunk)
                _lightsIn[light.InChunk]!.Remove(id);
        } else {
            light = new FieldLight { InChunk = -1 };
            _lights.Add(id, light);
        }

        if (light.InChunk != chunk)
            (_lightsIn[chunk] ??= new()).Add(id);

        light.Position = position;
        light.Range = range;
        light.Color = color;
        light.InChunk = chunk;
        _lightVersions[chunk]++;
    }

    public void RemoveLight(int id) {
        if (!_lights.Remove(id, out var light))
            return;

        _lightsIn[light.InChunk]!.Remove(id);
        _lightVersions[light.InChunk]++;
    }

    /// <summary>
    /// Something on a tile changed that might change whether it stops light, or the color of its floor
    /// </summary>
    /// <param name="tile">The tile</param>
    /// <param name="tintChanged">Whether its floor might be a different color</param>
    public void TileChanged(Vector2i tile, bool tintChanged) {
        if (!_wallsFound || !_walls.Contains(tile)) // Nothing is kept yet
            return;

        var opaque = _tiles.IsOpaque(tile);
        if (opaque == _walls.IsOpaque(tile) && !tintChanged)
            return;

        _walls.SetOpaque(tile, opaque);
        _wallVersions[ChunkIndex(ChunkOf(tile))]++;
    }

    /// <summary>
    /// The light that shows on a tile, as <see cref="LightGrid.Shown"/> gives it. An opaque tile shows the light on the
    /// brightest floor beside it, as the side of a wall facing a lit room does.
    /// </summary>
    /// <param name="tile">From (0, 0) at the bottom-left one</param>
    public Vector3 LightAt(Vector2i tile) {
        if (tile.X < 0 || tile.Y < 0 || tile.X >= Size.X || tile.Y >= Size.Y)
            return Vector3.Zero;

        FindWalls();
        if (!_walls.IsOpaque(tile))
            return FloorLightAt(tile);

        var brightest = Vector3.Zero;
        foreach (var side in Sides) {
            var beside = tile + side;
            if (beside.X < 0 || beside.Y < 0 || beside.X >= Size.X || beside.Y >= Size.Y || _walls.IsOpaque(beside))
                continue;

            var light = FloorLightAt(beside);
            if (light.X + light.Y + light.Z > brightest.X + brightest.Y + brightest.Z)
                brightest = light;
        }

        return brightest;
    }

    private Vector3 FloorLightAt(Vector2i tile) {
        var chunk = ChunkOf(tile);
        var index = ChunkIndex(chunk);
        var stamp = StampOf(chunk);
        var light = _chunkLight[index] ??= new();
        if (!light.Found || light.Stamp != stamp) {
            FindChunkLight(chunk, light);
            light.Stamp = stamp;
            light.Found = true;
        }

        return light.Light[(tile.Y - chunk.Y * ChunkSize) * ChunkSize + tile.X - chunk.X * ChunkSize];
    }

    private void FindWalls() {
        if (_wallsFound)
            return;

        _wallsFound = true;
        _walls.Begin(Size.X, Size.Y);
        for (var y = 0; y < Size.Y; y++) {
            for (var x = 0; x < Size.X; x++) {
                if (_tiles.IsOpaque(new(x, y)))
                    _walls.SetOpaque(new(x, y));
            }
        }
    }

    /// <summary>
    /// Works out the light on every tile of a chunk, as a client does around its view
    /// </summary>
    private void FindChunkLight(Vector2i chunk, Chunk light) {
        var origin = chunk * ChunkSize - new Vector2i(LightGrid.BounceMargin, LightGrid.BounceMargin);

        _area.Begin(AreaSize, AreaSize);
        for (var y = 0; y < AreaSize; y++) {
            for (var x = 0; x < AreaSize; x++) {
                var tile = origin + new Vector2i(x, y);
                var inside = _walls.Contains(tile);

                if (inside && _walls.IsOpaque(tile))
                    _area.SetOpaque(new(x, y));

                // Clients have no tiles outside the map, so nothing there to reflect light
                _tints[y * AreaSize + x] = inside ? _tiles.TintOf(tile) : Vector3.Zero;
            }
        }

        Array.Clear(_direct);
        var (low, high) = ChunksAround(chunk, LightChunks);
        for (var y = low.Y; y <= high.Y; y++) {
            for (var x = low.X; x <= high.X; x++) {
                if (_lightsIn[ChunkIndex(new(x, y))] is not { } ids)
                    continue;

                foreach (var id in ids)
                    AddDirectLight(_lights[id], origin);
            }
        }

        Array.Clear(_bounced);
        if (_bounce > 0)
            _area.Bounce(_direct, _tints, _bounce, UIBox2i.FromDimensions(Vector2i.Zero, new(AreaSize, AreaSize)), _bounced);

        for (var y = 0; y < ChunkSize; y++) {
            for (var x = 0; x < ChunkSize; x++) {
                var tile = new Vector2i(x + LightGrid.BounceMargin, y + LightGrid.BounceMargin);

                light.Light[y * ChunkSize + x] = _area.IsOpaque(tile)
                    ? Vector3.Zero
                    : LightGrid.Shown(_direct[tile.Y * AreaSize + tile.X] + _area.SmoothedOnTile(_bounced, tile));
            }
        }
    }

    /// <summary>
    /// Adds the light a light shines on the tiles of the area a chunk's light is worked out in
    /// </summary>
    /// <param name="light">The light</param>
    /// <param name="origin">The bottom-left tile of the area</param>
    private void AddDirectLight(FieldLight light, Vector2i origin) {
        var reach = LightGrid.TileReach(light.Range);
        var corner = LightGrid.TileOf(light.Position) - new Vector2i(reach, reach) - origin;
        var width = reach * 2 + 1;
        if (corner.X >= AreaSize || corner.Y >= AreaSize || corner.X + width <= 0 || corner.Y + width <= 0)
            return;

        Shine(light);
        for (var y = Math.Max(corner.Y, 0); y < Math.Min(corner.Y + width, AreaSize); y++) {
            for (var x = Math.Max(corner.X, 0); x < Math.Min(corner.X + width, AreaSize); x++)
                _direct[y * AreaSize + x] += light.Color * light.Tiles[(y - corner.Y) * width + x - corner.X];
        }
    }

    /// <summary>
    /// Works out where a light shines, unless neither it nor the walls around it have changed since it last was
    /// </summary>
    private void Shine(FieldLight light) {
        var tile = LightGrid.TileOf(light.Position);
        var reach = LightGrid.TileReach(light.Range);

        // As far as CastShadows() looks for walls
        var wallsStamp = SumAround(_wallVersions, ChunkOf(tile - new Vector2i(reach + 2, reach + 2)),
            ChunkOf(tile + new Vector2i(reach + 2, reach + 2)));

        if (light.Depths != null && light.ShonePosition == light.Position && light.ShoneRange.Equals(light.Range) &&
            light.ShoneWalls == wallsStamp)
            return;

        var width = reach * 2 + 1;
        light.Depths ??= new float[LightGrid.Directions];
        if (light.Tiles.Length != width * width)
            light.Tiles = new float[width * width];

        _walls.Shine(light.Position, light.Range, light.Depths, light.Tiles);
        light.ShonePosition = light.Position;
        light.ShoneRange = light.Range;
        light.ShoneWalls = wallsStamp;
    }

    /// <summary>
    /// Something that changes whenever anything that could change the light on a chunk does
    /// </summary>
    private (long Walls, long Lights, int Settings) StampOf(Vector2i chunk) {
        var (wallsLow, wallsHigh) = ChunksAround(chunk, WallChunks);
        var (lightsLow, lightsHigh) = ChunksAround(chunk, LightChunks);

        return (SumAround(_wallVersions, wallsLow, wallsHigh), SumAround(_lightVersions, lightsLow, lightsHigh), _settingsVersion);
    }

    /// <summary>
    /// The chunks at most some number of chunks from one, from the bottom-left one to the top-right one
    /// </summary>
    private (Vector2i Low, Vector2i High) ChunksAround(Vector2i middle, int distance) {
        return (Vector2i.ComponentMax(middle - new Vector2i(distance, distance), Vector2i.Zero),
            Vector2i.ComponentMin(middle + new Vector2i(distance, distance), _chunks - Vector2i.One));
    }

    /// <summary>
    /// Adds up the versions of the chunks from one to another. As versions only go up, this changes whenever any does.
    /// </summary>
    private long SumAround(int[] versions, Vector2i low, Vector2i high) {
        var sum = 0L;
        for (var y = low.Y; y <= high.Y; y++) {
            for (var x = low.X; x <= high.X; x++)
                sum += versions[y * _chunks.X + x];
        }

        return sum;
    }

    /// <summary>
    /// The chunk a tile is in, or the nearest one for a tile off the map
    /// </summary>
    private Vector2i ChunkOf(Vector2i tile) {
        return new(
            Math.Clamp((int)MathF.Floor(tile.X / (float)ChunkSize), 0, _chunks.X - 1),
            Math.Clamp((int)MathF.Floor(tile.Y / (float)ChunkSize), 0, _chunks.Y - 1));
    }

    private int ChunkIndex(Vector2i chunk) {
        return chunk.Y * _chunks.X + chunk.X;
    }

    private sealed class FieldLight {
        public Vector2 Position;
        public float Range;
        public Vector3 Color;
        public int InChunk; // Which chunk it's in

        // Where it shines, from Shine()
        public float[]? Depths;
        public float[] Tiles = [];
        public Vector2 ShonePosition;
        public float ShoneRange;
        public long ShoneWalls;
    }

    private sealed class Chunk {
        public readonly Vector3[] Light = new Vector3[ChunkSize * ChunkSize];
        public (long Walls, long Lights, int Settings) Stamp;
        public bool Found;
    }
}
