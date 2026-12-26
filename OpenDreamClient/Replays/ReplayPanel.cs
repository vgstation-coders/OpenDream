using System.Globalization;
using System.Linq;
using Robust.Client.Graphics;
using Robust.Client.Replays.Playback;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Network;

namespace OpenDreamClient.Replays;

/// <summary>
/// The bar along the bottom of a replay: play and pause, the timeline, the speed, whose view is shown, and stop
/// </summary>
internal sealed class ReplayPanel : PanelContainer {
    // How far the skip buttons go
    private static readonly TimeSpan SkipTime = TimeSpan.FromSeconds(10);

    private const int FreeCameraId = -1;
    private const int FollowedEntityId = -2;

    private readonly DreamReplaySystem _replaySystem;
    private readonly IReplayPlaybackManager _playback;
    private readonly Button _playButton;
    private readonly Slider _timeline;
    private readonly Label _timeLabel;
    private readonly OptionButton _perspective;

    // The players in the perspective list, by item ID, and when it was last refilled
    private readonly List<NetUserId> _perspectiveUsers = new();
    private readonly List<string> _perspectiveNames = new();
    private string? _followedEntityName;
    private bool _perspectivesFilled;
    private float _refillTimer;

    public ReplayPanel(DreamReplaySystem replaySystem, IReplayPlaybackManager playback) {
        _replaySystem = replaySystem;
        _playback = playback;

        PanelOverride = new StyleBoxFlat(Color.FromHex("#202025")) {
            ContentMarginLeftOverride = 6, ContentMarginRightOverride = 6,
            ContentMarginTopOverride = 3, ContentMarginBottomOverride = 3
        };
        MouseFilter = MouseFilterMode.Stop;

        _playButton = new Button { Text = "Play", MinWidth = 56 };
        _playButton.OnPressed += _ => _replaySystem.TogglePlaying();

        var back = new Button { Text = "-10s" };
        back.OnPressed += _ => Skip(-SkipTime);
        var forward = new Button { Text = "+10s" };
        forward.OnPressed += _ => Skip(SkipTime);

        // OpenDream's stylesheet has no slider style, so it's drawn with its own
        _timeline = new Slider {
            HorizontalExpand = true,
            MinWidth = 200,
            VerticalAlignment = VAlignment.Center,
            BackgroundStyleBoxOverride = new StyleBoxFlat(Color.FromHex("#4A4A55")) {
                ContentMarginTopOverride = 5, ContentMarginBottomOverride = 5
            },
            FillStyleBoxOverride = new StyleBoxFlat(Color.FromHex("#3E7CC4")),
            GrabberStyleBoxOverride = new StyleBoxFlat(Color.White) {
                ContentMarginLeftOverride = 4, ContentMarginRightOverride = 4
            }
        };
        _timeline.OnKeyBindUp += args => { // Seek once the slider is let go
            if (args.Function != EngineKeyFunctions.Use)
                return;

            _replaySystem.Seek(TimeSpan.FromSeconds(_timeline.Value));
        };

        _timeLabel = new Label { MinWidth = 110, FontColorOverride = Color.White };

        var speed = new OptionButton();
        var speeds = DreamReplaySystem.SpeedOptions;
        for (int i = 0; i < speeds.Count; i++)
            speed.AddItem($"{speeds[i].ToString(CultureInfo.InvariantCulture)}x", i);
        speed.SelectId(speeds.Count(s => s < 1f));
        speed.OnItemSelected += args => {
            speed.SelectId(args.Id);
            _replaySystem.SetSpeed(speeds[args.Id]);
        };

        _perspective = new OptionButton { MinWidth = 180 };
        _perspective.OnItemSelected += args => {
            _perspective.SelectId(args.Id);
            if (args.Id == FollowedEntityId) // Only there while it's followed
                return;

            if (args.Id == FreeCameraId || args.Id >= _perspectiveUsers.Count)
                _replaySystem.SetFreeCamera();
            else
                _replaySystem.FollowPlayer(_perspectiveUsers[args.Id]);
        };

        var stop = new Button { Text = "Stop replay" };
        stop.OnPressed += _ => _playback.StopReplay();

        var view = new Label { Text = "View", FontColorOverride = Color.White, MouseFilter = MouseFilterMode.Pass };
        view.TooltipSupplier = _ => ViewTooltip();
        _perspective.TooltipSupplier = _ => ViewTooltip();

        AddChild(new BoxContainer {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 4,
            Children = {
                _playButton, back, forward, _timeline, _timeLabel,
                new Label { Text = "Speed", FontColorOverride = Color.White }, speed,
                view, _perspective,
                stop
            }
        });

        LayoutContainer.SetAnchorPreset(this, LayoutContainer.LayoutPreset.BottomWide);
        LayoutContainer.SetGrowVertical(this, LayoutContainer.GrowDirection.Begin);

        RefillPerspectives();
    }

    private void Skip(TimeSpan by) {
        if (_playback.Replay is not { } replay)
            return;

        _replaySystem.Seek(replay.CurrentReplayTime + by);
    }

    public void Update(float frameTime) {
        if (_playback.Replay is not { } replay)
            return;

        _playButton.Text = _playback.Playing || _replaySystem.ResumingAfterSeek ? "Pause" : "Play";

        var end = replay.ReplayTime[^1];
        _timeline.MinValue = 0;
        _timeline.MaxValue = (float)end.TotalSeconds;
        if (!_timeline.Grabbed)
            _timeline.SetValueWithoutEvent((float)replay.CurrentReplayTime.TotalSeconds);

        var shown = _timeline.Grabbed ? TimeSpan.FromSeconds(_timeline.Value) : replay.CurrentReplayTime;
        _timeLabel.Text = $"{FormatTime(shown)} / {FormatTime(end)}";

        _refillTimer += frameTime;
        if (_refillTimer >= 1f || _replaySystem.FollowedEntityName != _followedEntityName) {
            _refillTimer = 0;
            RefillPerspectives();
        }

        SelectCurrentPerspective();
    }

    /// <summary>
    /// What the view list does, and how to move the free camera
    /// </summary>
    private PanelContainer ViewTooltip() {
        var text = "View\n" +
                   "The free camera, what it follows, or what one player saw and heard.\n" +
                   "Click someone on the map to follow them, or the floor for the free camera.\n\n" +
                   "WASD or arrows: move, faster with Shift\n" +
                   "Page Up, Page Down: change z-level\n" +
                   "+, -: zoom";
        if (_replaySystem.FollowedPlayer is { } followed && !_replaySystem.FollowedPlayerPresent)
            text += $"\n\n{_replaySystem.PlayerName(followed)} isn't in the round at this point.";

        // OpenDream's stylesheet has no tooltip style, so it's drawn like the bar
        return new PanelContainer {
            PanelOverride = new StyleBoxFlat(Color.FromHex("#202025")) {
                BorderColor = Color.FromHex("#4A4A55"), BorderThickness = new Thickness(1),
                ContentMarginLeftOverride = 6, ContentMarginRightOverride = 6,
                ContentMarginTopOverride = 3, ContentMarginBottomOverride = 3
            },
            Children = { new Label { Text = text, FontColorOverride = Color.White } }
        };
    }

    private static string FormatTime(TimeSpan time) {
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"mm\:ss");
    }

    /// <summary>
    /// Lists the players there are now, keeping the followed one, and what the free camera follows
    /// </summary>
    private void RefillPerspectives() {
        var users = _replaySystem.RecordedSessions().Select(session => session.UserId).ToList();
        if (_replaySystem.FollowedPlayer is { } followed && !users.Contains(followed))
            users.Add(followed);

        users.Sort((a, b) => string.Compare(_replaySystem.PlayerName(a), _replaySystem.PlayerName(b), StringComparison.OrdinalIgnoreCase));
        var names = users.Select(_replaySystem.PlayerName).ToList();
        var followedEntityName = _replaySystem.FollowedEntityName;
        if (_perspectivesFilled && users.SequenceEqual(_perspectiveUsers) && names.SequenceEqual(_perspectiveNames) &&
            followedEntityName == _followedEntityName)
            return;

        _perspectivesFilled = true;
        _followedEntityName = followedEntityName;
        _perspectiveUsers.Clear();
        _perspectiveUsers.AddRange(users);
        _perspectiveNames.Clear();
        _perspectiveNames.AddRange(names);

        _perspective.Clear();
        _perspective.AddItem("Free camera", FreeCameraId);
        if (followedEntityName != null)
            _perspective.AddItem(followedEntityName, FollowedEntityId);
        for (int i = 0; i < users.Count; i++)
            _perspective.AddItem(names[i], i);

        SelectCurrentPerspective();
    }

    private void SelectCurrentPerspective() {
        var id = _followedEntityName != null ? FollowedEntityId : FreeCameraId;
        if (_replaySystem.FollowedPlayer is { } followed) {
            var index = _perspectiveUsers.IndexOf(followed);
            if (index != -1)
                id = index;
        }

        if (_perspective.SelectedId != id)
            _perspective.TrySelectId(id);
    }
}
