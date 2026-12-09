using OpenDreamShared;
using Robust.Client;
using Robust.Client.GameStates;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;

namespace OpenDreamClient;

/// <summary>
/// Times the client's ticks so each game state is applied in the frame it arrives in, the way BYOND's client shows a
/// server update as soon as it gets it.
/// </summary>
/// <remarks>
/// RT ticks the client on its own clock and steers that clock to keep at least one received state waiting after each
/// tick, so every server change shows 1-2 ticks after it arrives: ~90-180 ms at vgstation13's ~11 ticks a second.
/// Instead, when a state is waiting at the start of a frame, the next tick is shortened so the game loop runs it in that
/// frame and applies the state. After each tick the next one is stretched to 1.5 tick periods, so a tick with nothing to
/// apply doesn't run just before the next state arrives: it would number the client's inputs a tick ahead of the
/// server, and the server holds an input until it reaches the input's tick.
/// </remarks>
public sealed class StateApplyTiming {
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IClientGameStateManager _gameStateManager = default!;
    [Dependency] private readonly IBaseClient _client = default!;
    [Dependency] private readonly IConfigurationManager _configurationManager = default!;

    // As a TickTimingAdjustment, the length of the tick after a state is applied: 1.5 tick periods
    private const float AfterTickAdjustment = -0.5f;

    // GameTiming clamps TickTimingAdjustment to this either way, so a tick lasts 1% to 199% of a tick period
    private const float AdjustmentLimit = 0.99f;

    private bool Active => _configurationManager.GetCVar(OpenDreamCVars.ApplyStatesOnArrival)
                           && !_gameStateManager.IsPredictionEnabled
                           && _client.RunLevel is ClientRunLevel.InGame or ClientRunLevel.Connected;

    /// <summary>
    /// Call every frame after the network packets are read, before the game loop runs the frame's ticks
    /// </summary>
    public void FrameInputUpdate() {
        if (!Active || _gameStateManager.GetApplicableStateCount() == 0)
            return;

        // The game loop runs a tick this frame if the time it has built up since the last tick, measured a moment after
        // the frame started, covers the tick's length. Make the tick as long as the time from the last tick to the frame's
        // start: it runs now, and the next tick is timed from about now.
        var elapsed = _timing.FrameStartTime - _timing.LastTick;
        var adjustment = 1f - (float)(elapsed / (_timing.TickPeriod * _timing.TimeScale));
        if (adjustment > AdjustmentLimit)
            return; // A tick ran too recently for one to fit this frame; it'll run next frame

        _timing.TickTimingAdjustment = Math.Max(adjustment, -AdjustmentLimit);
    }

    /// <summary>
    /// Call after every tick, once RT has applied the tick's game state
    /// </summary>
    public void TickUpdate() {
        if (!Active)
            return;

        _timing.TickTimingAdjustment = AfterTickAdjustment;
    }
}
