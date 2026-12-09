using System.Threading.Tasks;
using Robust.Shared.Timing;

namespace OpenDreamRuntime.Procs;

// Handles delay processing for sleep() and spawn().

public sealed partial class ProcScheduler {
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private DreamManager _dreamManager = default!;

    private readonly PriorityQueue<DelayEntry, uint> _tickers = new();

    // This is for deferred tasks that need to fire in the current tick.
    private readonly Queue<DelayEntry> _deferredTasks = new();

    /// <summary>
    /// Create a task that will delay by an amount of time, following the rules for <c>sleep</c> and <c>spawn</c>.
    /// </summary>
    /// <param name="deciseconds">
    /// The amount of time, in deciseconds, to sleep. Gets rounded down to a number of ticks.
    /// </param>
    public Task CreateDelay(float deciseconds) {
        return CreateDelayTicks(DelayToTicks(deciseconds));
    }

    private int DelayToTicks(float deciseconds) {
        // BYOND stores sleep/spawn delays with an exact amount of ticks.
        // Yes, this means that if you change world.fps/tick_lag while sleeping,
        // those sleep delays can speed up/slow down. We're replicating that here.
        // Count in world.tick_lag, not RT's tick period. They differ when tick_lag isn't a whole number of ticks a second
        // (tick_lag 0.33 runs 30 ticks a second), and sleep(0.66) should still be 2 ticks there, as in BYOND.
        var tickLag = _dreamManager.WorldInstance?.TickLag ?? (float)(_gameTiming.TickPeriod.TotalSeconds * 10);
        var countTicks = (int)(deciseconds / tickLag);

        // Anything above 0 deciseconds should be at least 1 tick
        countTicks = (deciseconds > 0f) ? Math.Max(countTicks, 1) : countTicks;

        return countTicks;
    }

    /// <summary>
    /// Create a task that will delay by an amount of game ticks
    /// </summary>
    /// <param name="ticks">
    /// The amount of ticks to sleep.
    /// </param>
    public Task CreateDelayTicks(int ticks) {
        var tcs = new TaskCompletionSource();

        EnqueueDelay(ticks, new DelayEntry(tcs));
        return tcs.Task;
    }

    /// <summary>
    /// Starts a spawn()ed thread after a delay, following the rules for <c>spawn</c>.
    /// The same as resuming it after awaiting <see cref="CreateDelay"/>, without the task and async state machine.
    /// </summary>
    public void ResumeAfterDelay(DreamThread thread, float deciseconds) {
        EnqueueDelay(DelayToTicks(deciseconds), new DelayEntry(thread));
    }

    private void EnqueueDelay(int ticks, DelayEntry entry) {
        if (ticks <= 0) {
            // When the delay is <= zero, we should run again in the current tick.
            // Now, BYOND apparently does have a difference between 0 and -1, but we're not quite sure what it is yet.
            // This is "good enough" for now.
            // They both delay execution and allow other sleeping procs in the current tick to run immediately.
            // We achieve this by putting the proc on the _deferredTasks lists, so it can be immediately executed again.
            _deferredTasks.Enqueue(entry);
            return;
        }

        _tickers.Enqueue(entry, _gameTiming.CurTick.Value + (uint)ticks); //safe cast because ticks is always positive here
    }

    private void UpdateDelays() {
        while (_tickers.TryPeek(out var entry, out var ticksAt)) {
            if (ticksAt > _gameTiming.CurTick.Value)
                break; //queue is sorted, so if we hit a ticker that isn't ready, we can stop
            CompleteDelay(entry);
            _tickers.Dequeue();
        }
    }

    private void CompleteDelay(DelayEntry entry) {
        switch (entry.Target) {
            case AsyncNativeProc.AsyncNativeProcState sleeper:
                WakeSleeper(sleeper);
                break;
            case DreamThread spawned:
                spawned.Resume().Dispose();
                break;
            default:
                ((TaskCompletionSource)entry.Target).TrySetResult();
                break;
        }
    }

    /// <summary>
    /// A pending delay: a <see cref="TaskCompletionSource"/> that async code awaits,
    /// a sleep() proc to wake, or a spawn()ed thread to start.
    /// </summary>
    private readonly record struct DelayEntry(object Target);
}
