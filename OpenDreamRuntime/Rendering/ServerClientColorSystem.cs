using OpenDreamRuntime.Objects.Types;
using OpenDreamRuntime.Replays;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Shared.Timing;

namespace OpenDreamRuntime.Rendering;

/// <summary>
/// Sends every client its client.color. That's kept as an appearance with nothing but a color, so that it's read, written
/// and animated as an atom's is.
/// </summary>
public sealed partial class ServerClientColorSystem : EntitySystem {
    [Dependency] private AtomManager _atomManager = default!;
    [Dependency] private ServerAppearanceSystem _appearanceSystem = default!;
    [Dependency] private DreamReplayRecorder _replayRecorder = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    /// <summary>Clients whose color changed since the last <see cref="SendChangedColors"/></summary>
    private readonly HashSet<DreamObjectClient> _changed = new();

    public void SetColor(DreamObjectClient client, DreamValue color) {
        using var appearance = CopyColor(client);

        _atomManager.SetAppearanceVar(appearance, "color", color);
        TrySetAppearance(client, appearance);
    }

    /// <summary>
    /// Changes a client's color with animate()
    /// </summary>
    /// <param name="client">The client</param>
    /// <param name="call">How to animate it</param>
    /// <param name="animate">Changes the color</param>
    public void Animate(DreamObjectClient client, AnimateCall call, Action<MutableAppearance> animate) {
        using var end = CopyColor(client);
        var start = client.Color ?? _appearanceSystem.AddAppearance(MutableAppearance.Default);

        animate(end);
        if (!TrySetAppearance(client, end))
            return;

        client.ColorAnimations ??= new();
        client.ColorAnimations.Prune(call.Time);
        _appearanceSystem.AddAnimation(client.ColorAnimations, call, start, client.Color!);
    }

    /// <summary>
    /// Sends the colors that DM code changed. Called after it runs each tick, so that only what it ended up with is sent.
    /// </summary>
    public void SendChangedColors() {
        if (_changed.Count == 0)
            return;

        foreach (var client in _changed) {
            if (client.Deleted || client.Connection.Session is not { } session || MakeColorEvent(client) is not { } ev)
                continue;

            _replayRecorder.RecordClientEvent(session, ev);
            RaiseNetworkEvent(ev, session.Channel);
        }

        _changed.Clear();
    }

    /// <returns>What a client is told about its color, or null if it never had one</returns>
    public ClientColorEvent? MakeColorEvent(DreamObjectClient client) {
        if (client.Color == null)
            return null;
        if (client.ColorAnimations?.Prune(_gameTiming.CurTime) is false)
            client.ColorAnimations = null;

        return new(client.Color.MustGetId(), client.ColorAnimations?.GetCalls() ?? []);
    }

    private static MutableAppearance CopyColor(DreamObjectClient client) {
        return client.Color?.ToMutable() ?? MutableAppearance.GetCopy(MutableAppearance.Default);
    }

    /// <returns>False if the client never had a color, and this isn't one either</returns>
    private bool TrySetAppearance(DreamObjectClient client, MutableAppearance color) {
        if (client.Color == null && color.Equals(MutableAppearance.Default))
            return false;

        client.Color = _appearanceSystem.AddAppearance(color);
        _changed.Add(client);
        return true;
    }
}
