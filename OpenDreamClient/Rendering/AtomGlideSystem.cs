using OpenDreamClient.Interface;
using OpenDreamShared.Dream;
using Robust.Client.GameObjects;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Disables RobustToolbox's transform lerping and replaces it with BYOND-style gliding.
/// </summary>
/// <remarks>
/// Like BYOND, a gliding atom is drawn at an offset from its real position that shrinks every frame:
/// <list type="bullet">
/// <item>glide_size is in pixels per server tick, so the speed scales with the server's tick rate and not the client's frame rate.</item>
/// <item>glide_size 0 picks a speed automatically: at least 4 pixels a tick, more when needed to keep up with how often the atom moves.</item>
/// <item>A move that starts while a glide is still going carries on from where the atom is drawn, so it never jumps.
/// A glide that has fallen more than a step behind speeds up to catch up.</item>
/// <item>A move further than one step (step_size, a full tile by default) in X or Y is a jump, not a glide.</item>
/// <item>With LONG_GLIDE a diagonal glide takes as long as a cardinal one; without it the speed is along the straight line.</item>
/// </list>
/// The client's eye is moved to its entity's position after this runs, so the map scrolls with the glide.
/// </remarks>
public sealed partial class AtomGlideSystem : EntitySystem {
    private sealed class Glide(EntityUid uid, TransformComponent transform, DMISpriteComponent sprite) {
        public readonly EntityUid Uid = uid;
        public readonly TransformComponent Transform = transform;
        public readonly DMISpriteComponent Sprite = sprite;

        /// <summary>The atom's real position, where the glide ends</summary>
        public Vector2 EndPos;
    }

    /// <summary>The smallest automatic glide, in pixels per server tick</summary>
    public const float MinAutoGlideSize = 4f;

    /// <summary>
    /// How far a glide may fall behind the atom's real position, in steps along X or Y, before the rest is skipped
    /// </summary>
    public const float MaxGlideLag = 2f;

    /// <summary>
    /// The length of one step, in tiles. BYOND uses step_size, which defaults to a full tile and isn't sent to the client.
    /// </summary>
    private const float StepSize = 1f;

    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IDreamInterfaceManager _interfaceManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    private EntityQuery<DMISpriteComponent> _spriteQuery;

    private readonly List<Glide> _currentGlides = new();

    /// <summary>
    /// Ignore MoveEvent when this is true.
    /// Prevents an infinite loop when setting the position within the event handler.
    /// </summary>
    private bool _ignoreMoveEvent;

    public override void Initialize() {
        UpdatesBefore.Add(typeof(SharedTransformSystem));

        _spriteQuery = _entityManager.GetEntityQuery<DMISpriteComponent>();

        _transformSystem.OnGlobalMoveEvent += OnTransformMove;
    }

    public override void Shutdown() {
        _currentGlides.Clear();
    }

    public override void FrameUpdate(float frameTime) {
        // As of writing, Reset() does nothing but clear the transform system's _lerpingTransforms list
        // We update before SharedTransformSystem so this serves to disable RT's lerping, which fights our gliding
        // TODO: This kinda fights RT. Would be nice to modify RT to make it play nicer.
        _transformSystem.Reset();

        _ignoreMoveEvent = false;

        // Glides go by the server's ticks, which aren't in real time when a replay plays faster or slower
        frameTime /= MathF.Max(_gameTiming.TimeScale, 0.01f);

        for (int i = 0; i < _currentGlides.Count; i++) {
            var glide = _currentGlides[i];
            var appearance = glide.Sprite.Icon.Appearance;

            if (_entityManager.Deleted(glide.Uid) || appearance == null) {
                _currentGlides.RemoveSwap(i--);
                continue;
            }

            var glideSize = appearance.GlideSize > 0 ? appearance.GlideSize : glide.Sprite.AutoGlideSize;
            var longGlide = (appearance.AppearanceFlags & AppearanceFlags.LongGlide) != 0;
            var newPos = StepGlide(glide.Transform.LocalPosition, glide.EndPos, glideSize, longGlide,
                _interfaceManager.IconSize, _gameTiming.TickRate, frameTime);

            if (newPos == glide.EndPos) // Glide is finished
                _currentGlides.RemoveSwap(i--);

            _ignoreMoveEvent = true;
            _transformSystem.SetLocalPositionNoLerp(glide.Uid, newPos, glide.Transform);
            _ignoreMoveEvent = false;
        }
    }

    /// <summary>
    /// Sets up the entity's glide when the server moves it
    /// </summary>
    private void OnTransformMove(ref MoveEvent e) {
        if (_ignoreMoveEvent)
            return;
        if (!_spriteQuery.TryGetComponent(e.Sender, out var sprite) || sprite.Icon?.Appearance is null)
            return;

        // Look for any in-progress glides on this transform
        Glide? glide = null;
        foreach (var potentiallyThisTransform in _currentGlides) {
            if (potentiallyThisTransform.Transform != e.Component)
                continue;

            glide = potentiallyThisTransform;
            break;
        }

        // Entering or leaving a container, or changing z-level, never glides
        if (e.ParentChanged) {
            if (glide != null)
                _currentGlides.Remove(glide);

            return;
        }

        // The server's previous position, and where the atom is drawn right now (the same unless it's mid-glide)
        var previousPos = glide?.EndPos ?? e.OldPosition.Position;
        var drawnPos = e.OldPosition.Position;
        var newPos = e.NewPosition.Position;
        var moved = newPos - previousPos;
        var longGlide = (sprite.Icon.Appearance.AppearanceFlags & AppearanceFlags.LongGlide) != 0;

        if (IsJump(moved)) {
            if (glide != null)
                _currentGlides.Remove(glide);

            return;
        }

        if (moved != Vector2.Zero) {
            var tick = _gameTiming.CurTick;
            sprite.AutoGlideSize = CalculateAutoGlideSize(moved, longGlide, _interfaceManager.IconSize, sprite.LastMoveTick, tick);
            sprite.LastMoveTick = tick;
        }

        // Keep drawing the atom where it is, and glide from there to its new position
        var startPos = newPos + CapGlideOffset(drawnPos - newPos);
        if (startPos == newPos) {
            if (glide != null)
                _currentGlides.Remove(glide);

            return;
        }

        if (glide == null) {
            glide = new(e.Sender, e.Component, sprite);
            _currentGlides.Add(glide);
        }

        glide.EndPos = newPos;

        _ignoreMoveEvent = true;
        _transformSystem.SetLocalPositionNoLerp(e.Sender, startPos, e.Component);
        _ignoreMoveEvent = false;
    }

    /// <summary>
    /// Whether a move is too far to glide: further than a step in X or Y
    /// </summary>
    public static bool IsJump(Vector2 moved) {
        return MathF.Abs(moved.X) > StepSize + 0.001f || MathF.Abs(moved.Y) > StepSize + 0.001f;
    }

    /// <summary>
    /// Limits how far a glide can trail behind the atom (an offset from its real position, in tiles)
    /// </summary>
    public static Vector2 CapGlideOffset(Vector2 offset) {
        var maxOffset = MaxGlideLag * StepSize;

        return new(Math.Clamp(offset.X, -maxOffset, maxOffset), Math.Clamp(offset.Y, -maxOffset, maxOffset));
    }

    /// <summary>
    /// The glide size for glide_size 0: enough to cover this move before the next one if the atom keeps moving
    /// as often as it just did, but at least <see cref="MinAutoGlideSize"/> pixels per tick.
    /// </summary>
    /// <param name="moved">The move, in tiles</param>
    /// <param name="lastMoveTick">The tick of the atom's previous move</param>
    /// <param name="tick">The tick of this move</param>
    public static float CalculateAutoGlideSize(Vector2 moved, bool longGlide, int iconSize, GameTick lastMoveTick, GameTick tick) {
        var ticks = (tick > lastMoveTick) ? tick.Value - lastMoveTick.Value : 1;
        var pixels = GlideLength(moved, longGlide) * iconSize;

        return MathF.Max(MinAutoGlideSize, pixels / ticks);
    }

    /// <summary>
    /// Moves a glide along by one frame
    /// </summary>
    /// <param name="currentPos">Where the atom is drawn now</param>
    /// <param name="endPos">The atom's real position</param>
    /// <param name="glideSize">Pixels per server tick (automatic glide already resolved)</param>
    /// <param name="longGlide">Whether the atom has LONG_GLIDE</param>
    /// <param name="iconSize">world.icon_size</param>
    /// <param name="tickRate">Server ticks per second</param>
    /// <param name="frameTime">Seconds since the last frame</param>
    /// <returns>Where to draw the atom this frame; exactly <paramref name="endPos"/> once the glide is over</returns>
    public static Vector2 StepGlide(Vector2 currentPos, Vector2 endPos, float glideSize, bool longGlide, int iconSize, float tickRate, float frameTime) {
        var remaining = endPos - currentPos;
        var length = GlideLength(remaining, longGlide);
        if (length < 0.0001f)
            return endPos;

        // Tiles per second
        var speed = MathF.Max(glideSize, 0.01f) / iconSize * MathF.Max(tickRate, 1f);

        // More than a step behind in X or Y: speed up to catch up
        var behind = MathF.Max(MathF.Abs(remaining.X), MathF.Abs(remaining.Y));
        if (behind > StepSize)
            speed *= behind / StepSize;

        var movement = speed * frameTime;
        if (movement >= length)
            return endPos;

        return currentPos + remaining * (movement / length);
    }

    /// <summary>
    /// The distance glide_size is measured along: the dominant X or Y distance with LONG_GLIDE, else the straight line
    /// </summary>
    private static float GlideLength(Vector2 distance, bool longGlide) {
        return longGlide ? MathF.Max(MathF.Abs(distance.X), MathF.Abs(distance.Y)) : distance.Length();
    }
}
