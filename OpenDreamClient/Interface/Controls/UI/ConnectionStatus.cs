using Robust.Client.GameStates;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace OpenDreamClient.Interface.Controls.UI;

/// <summary>
/// How the connection to the server is, for a label with show-connection: a dot that goes from green to red as the
/// round trip gets longer, and the time it takes. "No response" when the server has sent nothing for a while,
/// which is when it's stuck or the connection is gone.
/// </summary>
internal sealed class ConnectionStatus : BoxContainer {
    public const string StyleClassConnectionText = "DMFConnectionText";

    private static readonly Color GoodColor = Color.FromHex("#4cb45a");
    private static readonly Color SlowColor = Color.FromHex("#d6a442");
    private static readonly Color BadColor = Color.FromHex("#d8383b");

    /// <summary>Round trips up to this are good, and up to twice it slow</summary>
    private const int GoodPing = 120;

    /// <summary>How long the server can send nothing before the connection counts as gone</summary>
    private static readonly TimeSpan NoResponseAfter = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan UpdateEvery = TimeSpan.FromSeconds(0.5);

    [Dependency] private IClientNetManager _netManager = default!;
    [Dependency] private IClientGameStateManager _gameStateManager = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly TextureRect _dot;
    public readonly Label Text;

    private TimeSpan _lastState;
    private TimeSpan _nextUpdate;

    public ConnectionStatus() {
        IoCManager.InjectDependencies(this);

        Orientation = LayoutOrientation.Horizontal;
        SeparationOverride = 6;

        _dot = new TextureRect {
            Texture = IoCManager.Resolve<IResourceCache>().GetResource<TextureResource>("/Textures/Interface/dot.png").Texture,
            Stretch = TextureRect.StretchMode.KeepCentered,
            VerticalAlignment = VAlignment.Center
        };

        Text = new Label {
            VAlign = Label.VAlignMode.Center,
            StyleClasses = { StyleClassConnectionText }
        };

        AddChild(_dot);
        AddChild(Text);
        Update();
    }

    protected override void EnteredTree() {
        base.EnteredTree();
        _lastState = _timing.RealTime;
        _gameStateManager.GameStateApplied += OnGameStateApplied;
    }

    protected override void ExitedTree() {
        base.ExitedTree();
        _gameStateManager.GameStateApplied -= OnGameStateApplied;
    }

    private void OnGameStateApplied(GameStateAppliedArgs args) {
        _lastState = _timing.RealTime;
    }

    protected override void FrameUpdate(FrameEventArgs args) {
        base.FrameUpdate(args);

        if (_timing.RealTime < _nextUpdate)
            return;

        _nextUpdate = _timing.RealTime + UpdateEvery;
        Update();
    }

    private void Update() {
        if (_netManager.ServerChannel is not { IsConnected: true } server || _timing.RealTime - _lastState > NoResponseAfter) {
            _dot.Modulate = BadColor;
            Text.Text = "No response";
            return;
        }

        var ping = server.Ping;
        _dot.Modulate = ping <= GoodPing ? GoodColor : ping <= GoodPing * 2 ? SlowColor : BadColor;
        Text.Text = $"{ping} ms";
    }
}
