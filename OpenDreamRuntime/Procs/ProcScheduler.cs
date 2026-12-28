using System.Threading.Tasks;

//
// A quick note about how we get timing right here, since it is sensitive. (I don't know where else to write it down.)
//
// When we complete a task via TaskCompletionSource, any awaiters will be **synchronously** completed.
// (assuming the awaiter doesn't have a synchronization context from a different thread, which we don't here.)
// We make heavy use of this.
//
// At the start of a tick, any spawn()/sleep()s that are supposed to resume this tick
// are still very much awaiting. The first thing we do in the update loop here is complete those one by one (UpdateDelays).
// When we complete one, it will **synchronously** end up in _scheduled (through proc state stuff).
// And that then makes it available to us, to correctly resume the proc for real before we complete the next.
//
// Before I fixed this, there were some uses of task schedulers etc that all added various delays/thread pool jumping.
// The current system relies on async void, which works correctly.
//
// I don't like the fact that we're indirecting through so much complex .NET async logic for all of this,
// but ah well. Works for now.
//

namespace OpenDreamRuntime.Procs;

public sealed partial class ProcScheduler {
    private readonly HashSet<AsyncNativeProc.AsyncNativeProcState> _sleeping = new();
    private readonly Queue<AsyncNativeProc.AsyncNativeProcState> _scheduled = new();
    private AsyncNativeProc.AsyncNativeProcState? _current;

    public Task Schedule(AsyncNativeProc.AsyncNativeProcState state, Func<AsyncNativeProc.AsyncNativeProcState, Task<DreamValue>> taskFunc) {
        async Task Foo() {
            state.Result = await taskFunc(state);
            if (!_sleeping.Remove(state))
                return;

            _scheduled.Enqueue(state);
        }

        var task = Foo();
        if (!task.IsCompleted) // No need to schedule the proc if it's already finished
            _sleeping.Add(state);

        return task;
    }

    /// <summary>
    /// Puts a sleep() proc to sleep. Works like <see cref="Schedule"/> with a task that awaits <see cref="CreateDelay"/>,
    /// but without allocating tasks, continuations or async state machines for every sleep.
    /// </summary>
    public void Sleep(AsyncNativeProc.AsyncNativeProcState state, float deciseconds) {
        _sleeping.Add(state);
        EnqueueDelay(DelayToTicks(deciseconds), new DelayEntry(state));
    }

    private void WakeSleeper(AsyncNativeProc.AsyncNativeProcState state) {
        state.Result = DreamValue.Null;
        state.SleepFinished = true;
        if (!_sleeping.Remove(state))
            return;

        _scheduled.Enqueue(state);
    }

    public void Process() {
        UpdateDelays();

        // Update all asynchronous tasks that have finished waiting and are ready to resume.
        //
        // Note that this is in a loop with _deferredTasks.
        // If a proc calls sleep(0) or such, it gets put into _deferredTasks.
        // When we complete a deferred task, it'll indirectly schedule things into _scheduled again.
        // This should all happen synchronously (see above).
        // Each one is resumed before the next is completed, to keep sleep(0)s and spawn(0)s in the order they were made.
        ProcessDeferred();
    }

    /// <summary>
    /// Runs what's waiting for the end of a sleep(0) or spawn(0), and procs whose async work has finished
    /// </summary>
    public void ProcessDeferred() {
        ResumeScheduled();
        while (_deferredTasks.TryDequeue(out var entry)) {
            CompleteDelay(entry);
            ResumeScheduled();
        }
    }

    private void ResumeScheduled() {
        while (_scheduled.TryDequeue(out _current)) {
            _current.SafeResume();
        }
    }

    public IEnumerable<DreamThread> InspectThreads() {
        // TODO: We shouldn't need to check if Thread is null here
        //       I think we're keeping disposed states somewhere here

        if (_current?.Thread is not null) {
            yield return _current.Thread;
        }

        foreach (var state in _scheduled) {
            if (state.Thread == null)
                continue;
            yield return state.Thread;
        }

        foreach (var state in _sleeping) {
            if (state.Thread == null)
                continue;
            yield return state.Thread;
        }
    }
}
