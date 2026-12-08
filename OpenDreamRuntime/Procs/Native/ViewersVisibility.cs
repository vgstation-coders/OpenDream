using System.Runtime.CompilerServices;
using OpenDreamShared.Dream;

namespace OpenDreamRuntime.Procs.Native;

/// <summary>
/// viewers() and hearers(): is one tile (the center's) in the view of each mob near it?
/// Gives exactly the <see cref="ViewAlgorithm.VisibilityFlags"/> that <see cref="ViewAlgorithm.CalculateVisibility"/>
/// gives that tile in a grid built around the mob, without building and solving a whole grid for every mob.
/// </summary>
/// <remarks>
/// <para>Tiles are read at most once per call, when first needed, and shared by every mob. Results are kept while
/// the next mob stands on the same tile.</para>
/// <para>Why it matches, for a target tile T that isn't opaque, seen from the eye E (steps as in ViewAlgorithm):</para>
/// <list type="bullet">
/// <item>Step 3 sets Vis2 of a tile on ring r (Chebyshev distance from E) when a neighbour on ring r-1 has
/// Vis2 == r-1, which means that neighbour is clear and set (or, for r = 1, is the eye, whose Vis2 is 0).
/// Order within a ring doesn't matter, as a tile on ring r is only ever set to r or -1.</item>
/// <item>Step 4 does the same by Manhattan distance m, where only the neighbours one straight step closer to E can
/// have Vis == m-1 (a diagonal step changes m by 0 or 2). A clear tile also needs Vis2; an opaque one doesn't.</item>
/// <item>Step 9 only changes opaque tiles, so T's Normal flag is its Vis after step 5 when T is lit (or light is
/// ignored), and its LineOfSight flag is that Vis.</item>
/// <item>Only opaque tiles get light that depends on Vis, so the light on T is the highest L(S) - d(S, T) over the
/// lights S in the grid, d being the shortest 8-way path whose tiles after S are clear (and in the grid).
/// If T is in line of sight, the step 3 chain is such a path from E as short as it can be (one step per ring),
/// so the eye's own light (see_in_dark) reaches T exactly when it's at least Chebyshev(E, T) + 1.
/// Other lights are searched for out from T, no further than the brightest light that can exist could reach.</item>
/// </list>
/// <para>An opaque target is settled the same way where that's enough (in sight and lit, or no neighbour step 9
/// could make it visible through); otherwise the mob's grid is solved with ViewAlgorithm itself.</para>
/// </remarks>
public sealed class ViewersVisibility {
    public interface ITileSource {
        /// <summary>
        /// Reads the tile at a map position. False if there is none (off the map).
        /// </summary>
        bool TryGetTile(int x, int y, out bool opaque, out int luminosity, out bool lit);
    }

    /// <summary>
    /// Ranges whose box of tiles (<see cref="Begin"/>) is bigger than this aren't handled
    /// </summary>
    public const int MaxBoxTiles = 129 * 129;

    private const byte TileExists = 1, TileOpaque = 2, TileLit = 4;
    private const int MaxMemoStamp = (1 << 30) - 1;

    private ITileSource? _source;
    private int _targetX, _targetY, _width, _height, _maxLight;

    /// <summary>
    /// No tile's light starts above this (the eye's see_in_dark aside)
    /// </summary>
    private int _maxTileLevel;

    // Every tile any of the mobs' grids can hold: up to (range - 1) from the target, indexed by (x - _boxX) * _boxHeight + (y - _boxY)
    private int _boxX, _boxY, _boxHeight;

    private int[] _loadStamp = [];
    private byte[] _tileBits = [];
    private int[] _luminosity = [];
    private int[] _vis2Memo = []; // (eye stamp << 1) | result
    private int[] _visMemo = [];
    private int[] _searchStamp = [];
    private int[] _searchDistance = [];
    private int[] _searchQueue = [];
    private int _callStamp, _eyeStamp, _searchStampValue;

    // The eye being worked on and its grid's bounds (inclusive)
    private bool _haveEye;
    private int _eyeX, _eyeY;
    private int _windowLeft, _windowBottom, _windowRight, _windowTop;

    // The last answers that took more than a lookup, for the eye they were for
    private int _litEyeStamp;
    private bool _lit;
    private int _solvedEyeStamp, _solvedSeeInDark;
    private bool _solvedIgnoreLight;
    private ViewAlgorithm.VisibilityFlags _solvedFlags;
    private ViewAlgorithm.Tile?[,]? _grid;

    /// <summary>
    /// Whether a range is small enough to use this for
    /// </summary>
    public static bool CanHandle(ViewRange range) {
        if (range.Width <= 0 || range.Height <= 0)
            return true; // Nothing is ever in view

        return (2L * range.Width - 1) * (2L * range.Height - 1) <= MaxBoxTiles;
    }

    /// <summary>
    /// Starts a call: the target is the tile at (targetX, targetY), each eye's grid is <paramref name="range"/>
    /// around it. Tiles are read from <paramref name="source"/> until <see cref="End"/>, and must not change meanwhile.
    /// </summary>
    /// <param name="maxLuminosity">No tile's luminosity is above this</param>
    public void Begin(ITileSource source, int targetX, int targetY, ViewRange range, int maxLuminosity = int.MaxValue) {
        _source = source;
        _targetX = targetX;
        _targetY = targetY;
        _width = range.Width;
        _height = range.Height;
        _haveEye = false;

        if (_width <= 0 || _height <= 0) // Nothing is in view
            return;

        _maxLight = _width + _height; // As ViewAlgorithm clamps light
        _maxTileLevel = Math.Clamp(maxLuminosity, 0, _maxLight);

        _boxX = targetX - _width + 1;
        _boxY = targetY - _height + 1;
        _boxHeight = 2 * _height - 1;
        EnsureCapacity((2 * _width - 1) * _boxHeight);

        if (_callStamp == int.MaxValue) {
            Array.Clear(_loadStamp);
            _callStamp = 0;
        }

        _callStamp++;
    }

    /// <summary>
    /// Ends a call, letting go of the tile source
    /// </summary>
    public void End() {
        _source = null;
    }

    /// <summary>
    /// The target's <see cref="ViewAlgorithm.VisibilityFlags.Normal"/> and
    /// <see cref="ViewAlgorithm.VisibilityFlags.LineOfSight"/> flags in the view of an eye at (eyeX, eyeY),
    /// as <see cref="ViewAlgorithm.CalculateVisibility"/> gives them. 0 if the target is outside that view.
    /// The eye has to be on a tile.
    /// </summary>
    public ViewAlgorithm.VisibilityFlags GetTargetVisibility(int eyeX, int eyeY, int seeInDark, bool ignoreLight) {
        if (!TrySetEye(eyeX, eyeY, out var targetBits))
            return 0;

        const ViewAlgorithm.VisibilityFlags seen = ViewAlgorithm.VisibilityFlags.Normal | ViewAlgorithm.VisibilityFlags.LineOfSight;
        if ((targetBits & TileOpaque) == 0) {
            if (!LineOfSight(_targetX, _targetY))
                return 0;

            return (ignoreLight || ClearTargetLit(seeInDark)) ? seen : ViewAlgorithm.VisibilityFlags.LineOfSight;
        }

        var inSight = LineOfSight(_targetX, _targetY);
        if (inSight && (ignoreLight || OpaqueTargetLitByItself(targetBits, seeInDark)))
            return seen;
        if (!inSight && !Step9CouldReveal())
            return 0;

        return Solve(seeInDark, ignoreLight);
    }

    /// <summary>
    /// What viewers() and hearers() need: whether the target is visible to an eye at (eyeX, eyeY), or (unless light
    /// is ignored) just in its line of sight when <paramref name="lineOfSightSuffices"/> (sight flags).
    /// The same as checking <see cref="GetTargetVisibility"/>, but stops as soon as the answer is known.
    /// </summary>
    public bool CanSeeOrHear(int eyeX, int eyeY, int seeInDark, bool ignoreLight, bool lineOfSightSuffices) {
        if (!TrySetEye(eyeX, eyeY, out var targetBits))
            return false;

        if (ignoreLight)
            lineOfSightSuffices = false; // hearers() only takes a visible tile

        if ((targetBits & TileOpaque) == 0) {
            if (!LineOfSight(_targetX, _targetY))
                return false;

            return ignoreLight || lineOfSightSuffices || ClearTargetLit(seeInDark);
        }

        var inSight = LineOfSight(_targetX, _targetY);
        if (inSight) {
            if (ignoreLight || lineOfSightSuffices || OpaqueTargetLitByItself(targetBits, seeInDark))
                return true;
        } else if (!Step9CouldReveal()) {
            return false;
        }

        var flags = Solve(seeInDark, ignoreLight);
        return (flags & ViewAlgorithm.VisibilityFlags.Normal) != 0 ||
               (lineOfSightSuffices && (flags & ViewAlgorithm.VisibilityFlags.LineOfSight) != 0);
    }

    /// <summary>
    /// Makes (eyeX, eyeY) the eye being worked on, if the target is inside its grid and is a tile
    /// </summary>
    private bool TrySetEye(int eyeX, int eyeY, out byte targetBits) {
        targetBits = 0;

        var x = _targetX - eyeX + _width / 2;
        var y = _targetY - eyeY + _height / 2;
        if (x < 0 || y < 0 || x >= _width || y >= _height)
            return false;

        if (!_haveEye || eyeX != _eyeX || eyeY != _eyeY) {
            _haveEye = true;
            _eyeX = eyeX;
            _eyeY = eyeY;
            _windowLeft = eyeX - _width / 2;
            _windowBottom = eyeY - _height / 2;
            _windowRight = _windowLeft + _width - 1;
            _windowTop = _windowBottom + _height - 1;

            if (_eyeStamp == MaxMemoStamp) {
                Array.Clear(_vis2Memo);
                Array.Clear(_visMemo);
                _eyeStamp = 0;
                _litEyeStamp = 0;
                _solvedEyeStamp = 0;
            }

            _eyeStamp++;
        }

        targetBits = Bits(Index(_targetX, _targetY), _targetX, _targetY);
        return (targetBits & TileExists) != 0;
    }

    /// <summary>
    /// The tile's Vis after step 5 isn't 0: the eye itself, or set by step 4
    /// </summary>
    private bool LineOfSight(int x, int y) {
        if (x == _eyeX && y == _eyeY)
            return true;

        var bits = Bits(Index(x, y), x, y);
        if ((bits & TileExists) == 0)
            return false;
        if ((bits & TileOpaque) == 0)
            return VisClear(x, y);

        return StraightStepReaches(x, y); // Opaque tiles don't need Vis2
    }

    /// <summary>
    /// A clear tile (not the eye) that step 4 sets: its Vis is its Manhattan distance from the eye
    /// </summary>
    private bool VisClear(int x, int y) {
        var index = Index(x, y);
        var memo = _visMemo[index];
        if ((memo >> 1) == _eyeStamp)
            return (memo & 1) != 0;

        var result = (Bits(index, x, y) & (TileExists | TileOpaque)) == TileExists && Vis2Clear(x, y) && StraightStepReaches(x, y);

        _visMemo[index] = (_eyeStamp << 1) | (result ? 1 : 0);
        return result;
    }

    /// <summary>
    /// Step 4's neighbour check for a tile that isn't the eye: a neighbour has Vis == its Manhattan distance - 1
    /// </summary>
    private bool StraightStepReaches(int x, int y) {
        var dx = x - _eyeX;
        var dy = y - _eyeY;
        if (Math.Abs(dx) + Math.Abs(dy) == 1) // The eye's Vis is still 0
            return true;

        // Moving toward the eye stays inside its grid
        return (dx != 0 && VisClear(x - Math.Sign(dx), y)) || (dy != 0 && VisClear(x, y - Math.Sign(dy)));
    }

    /// <summary>
    /// A clear tile (not the eye) that step 3 sets: its Vis2 is its ring
    /// </summary>
    private bool Vis2Clear(int x, int y) {
        var index = Index(x, y);
        var memo = _vis2Memo[index];
        if ((memo >> 1) == _eyeStamp)
            return (memo & 1) != 0;

        var result = (Bits(index, x, y) & (TileExists | TileOpaque)) == TileExists && DiagonalStepReaches(x, y);

        _vis2Memo[index] = (_eyeStamp << 1) | (result ? 1 : 0);
        return result;
    }

    /// <summary>
    /// Step 3's neighbour check for a tile that isn't the eye: a neighbour in the grid has Vis2 == its ring - 1
    /// </summary>
    private bool DiagonalStepReaches(int x, int y) {
        var ring = Math.Max(Math.Abs(x - _eyeX), Math.Abs(y - _eyeY));
        if (ring == 1) // The eye's Vis2 is 0
            return true;

        // A neighbour within ring - 1 of the eye on both axes is on ring - 1, as no neighbour is closer
        var inner = ring - 1;
        var left = Math.Max(Math.Max(x - 1, _windowLeft), _eyeX - inner);
        var right = Math.Min(Math.Min(x + 1, _windowRight), _eyeX + inner);
        var bottom = Math.Max(Math.Max(y - 1, _windowBottom), _eyeY - inner);
        var top = Math.Min(Math.Min(y + 1, _windowTop), _eyeY + inner);

        for (var nx = left; nx <= right; nx++) {
            for (var ny = bottom; ny <= top; ny++) {
                if (Vis2Clear(nx, ny))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The light on a clear target in the eye's line of sight is above 0, or its area is lit
    /// </summary>
    private bool ClearTargetLit(int seeInDark) {
        var target = Index(_targetX, _targetY);
        if ((_tileBits[target] & TileLit) != 0)
            return true;

        var eye = Index(_eyeX, _eyeY);
        Bits(eye, _eyeX, _eyeY);

        var eyeLevel = EyeLevel(eye, seeInDark);
        var targetIsEye = target == eye;
        if ((targetIsEye ? eyeLevel : Level(target)) >= 1)
            return true;
        if (!targetIsEye && eyeLevel > Math.Max(Math.Abs(_targetX - _eyeX), Math.Abs(_targetY - _eyeY)))
            return true; // See the remarks: the line of sight is a path for the eye's light

        // Otherwise no path is short enough for the eye's light, so only the tiles' own lights are left,
        // and the answer is the same whatever the eye's see_in_dark
        if (_maxTileLevel < 2) // Light 1 doesn't spread
            return false;

        if (_litEyeStamp != _eyeStamp) {
            _litEyeStamp = _eyeStamp;
            _lit = TileLightReaches(target);
        }

        return _lit;
    }

    /// <summary>
    /// Searches out from a clear tile through clear tiles for a tile whose light reaches it
    /// </summary>
    private bool TileLightReaches(int target) {
        if (_searchStampValue == int.MaxValue) {
            Array.Clear(_searchStamp);
            _searchStampValue = 0;
        }

        var stamp = ++_searchStampValue;
        var head = 0;
        var tail = 0;

        _searchStamp[target] = stamp;
        _searchDistance[target] = 0;
        _searchQueue[tail++] = target;

        while (head < tail) {
            var tile = _searchQueue[head++];
            var distance = _searchDistance[tile];
            var needed = distance + 2; // A light this bright one step from here reaches the target
            var searchFurther = needed + 1 <= _maxTileLevel; // Whether any light could reach it from a step further

            var x = tile / _boxHeight + _boxX;
            var y = tile % _boxHeight + _boxY;

            for (var nx = Math.Max(x - 1, _windowLeft); nx <= Math.Min(x + 1, _windowRight); nx++) {
                for (var ny = Math.Max(y - 1, _windowBottom); ny <= Math.Min(y + 1, _windowTop); ny++) {
                    var neighbor = Index(nx, ny);
                    var bits = Bits(neighbor, nx, ny);
                    if ((bits & TileExists) == 0 || neighbor == tile)
                        continue;

                    if (Level(neighbor) >= needed)
                        return true;

                    if (searchFurther && (bits & TileOpaque) == 0 && _searchStamp[neighbor] != stamp) {
                        _searchStamp[neighbor] = stamp;
                        _searchDistance[neighbor] = distance + 1;
                        _searchQueue[tail++] = neighbor;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// An opaque target is lit regardless of its neighbours: its area is lit, or its own light (or the eye's, if it's
    /// the eye's tile) is above 0
    /// </summary>
    private bool OpaqueTargetLitByItself(byte targetBits, int seeInDark) {
        if ((targetBits & TileLit) != 0)
            return true;

        var target = Index(_targetX, _targetY);
        var level = (_targetX == _eyeX && _targetY == _eyeY) ? EyeLevel(target, seeInDark) : Level(target);
        return level >= 1;
    }

    /// <summary>
    /// Whether step 9 could make an opaque target that's out of sight visible.
    /// It would need its west or south neighbour visible (those get their turn after it, so still have their Vis
    /// from step 8), or a clear diagonal one visible (step 9 never changes clear tiles). All of those need a line of sight.
    /// </summary>
    private bool Step9CouldReveal() {
        if (InWindow(_targetX - 1, _targetY) && LineOfSight(_targetX - 1, _targetY))
            return true;
        if (InWindow(_targetX, _targetY - 1) && LineOfSight(_targetX, _targetY - 1))
            return true;

        return ClearAndInSight(_targetX + 1, _targetY + 1) ||
               ClearAndInSight(_targetX + 1, _targetY - 1) ||
               ClearAndInSight(_targetX - 1, _targetY - 1) ||
               ClearAndInSight(_targetX - 1, _targetY + 1);
    }

    private bool ClearAndInSight(int x, int y) {
        if (!InWindow(x, y))
            return false;
        if ((Bits(Index(x, y), x, y) & (TileExists | TileOpaque)) != TileExists)
            return false;

        return LineOfSight(x, y);
    }

    /// <summary>
    /// Builds the eye's grid and solves it with <see cref="ViewAlgorithm.CalculateVisibility"/>
    /// </summary>
    private ViewAlgorithm.VisibilityFlags Solve(int seeInDark, bool ignoreLight) {
        if (_solvedEyeStamp == _eyeStamp && _solvedSeeInDark == seeInDark && _solvedIgnoreLight == ignoreLight)
            return _solvedFlags;

        if (_grid == null || _grid.GetLength(0) != _width || _grid.GetLength(1) != _height)
            _grid = new ViewAlgorithm.Tile?[_width, _height];

        for (var viewX = 0; viewX < _width; viewX++) {
            for (var viewY = 0; viewY < _height; viewY++) {
                var x = _windowLeft + viewX;
                var y = _windowBottom + viewY;
                var index = Index(x, y);
                var bits = Bits(index, x, y);
                if ((bits & TileExists) == 0) {
                    _grid[viewX, viewY] = null;
                    continue;
                }

                // A reused tile has to be reset entirely
                var tile = _grid[viewX, viewY] ??= new ViewAlgorithm.Tile();
                tile.Opaque = (bits & TileOpaque) != 0;
                tile.Luminosity = _luminosity[index];
                tile.Lit = (bits & TileLit) != 0;
                tile.InfraredLuminosity = 0;
                tile.DeltaX = viewX - _width / 2;
                tile.DeltaY = viewY - _height / 2;
                tile.Vis = 0;
                tile.Vis2 = 0;
                tile.Lamp = 0;
                tile.Visibility = 0;
            }
        }

        ViewAlgorithm.CalculateVisibility(_grid, ignoreLight, seeInDark);

        _solvedEyeStamp = _eyeStamp;
        _solvedSeeInDark = seeInDark;
        _solvedIgnoreLight = ignoreLight;
        _solvedFlags = _grid[_targetX - _windowLeft, _targetY - _windowBottom]!.Visibility &
                       (ViewAlgorithm.VisibilityFlags.Normal | ViewAlgorithm.VisibilityFlags.LineOfSight);
        return _solvedFlags;
    }

    private bool InWindow(int x, int y) {
        return x >= _windowLeft && x <= _windowRight && y >= _windowBottom && y <= _windowTop;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Index(int x, int y) {
        return (x - _boxX) * _boxHeight + (y - _boxY);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte Bits(int index, int x, int y) {
        if (_loadStamp[index] != _callStamp)
            Load(index, x, y);

        return _tileBits[index];
    }

    private void Load(int index, int x, int y) {
        byte bits = 0;
        var luminosity = 0;

        if (_source!.TryGetTile(x, y, out var opaque, out var tileLuminosity, out var lit)) {
            bits = TileExists;
            if (opaque)
                bits |= TileOpaque;
            if (lit)
                bits |= TileLit;

            luminosity = tileLuminosity;
        }

        _tileBits[index] = bits;
        _luminosity[index] = luminosity;
        _loadStamp[index] = _callStamp;
    }

    /// <summary>
    /// A loaded tile's light as the light loop starts it
    /// </summary>
    private int Level(int index) {
        return Math.Clamp(_luminosity[index], 0, _maxLight);
    }

    /// <summary>
    /// The eye's light as the light loop starts it: its tile's, or see_in_dark if that's more
    /// </summary>
    private int EyeLevel(int eyeIndex, int seeInDark) {
        return Math.Max(Level(eyeIndex), Math.Min(seeInDark, _maxLight));
    }

    private void EnsureCapacity(int tiles) {
        if (_loadStamp.Length >= tiles)
            return;

        _loadStamp = new int[tiles];
        _tileBits = new byte[tiles];
        _luminosity = new int[tiles];
        _vis2Memo = new int[tiles];
        _visMemo = new int[tiles];
        _searchStamp = new int[tiles];
        _searchDistance = new int[tiles];
        _searchQueue = new int[tiles];

        // New arrays hold no stamps, and the old ones are gone
        _callStamp = 0;
        _eyeStamp = 0;
        _searchStampValue = 0;
        _litEyeStamp = 0;
        _solvedEyeStamp = 0;
    }
}
