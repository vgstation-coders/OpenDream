using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace OpenDreamClient.Interface;

internal sealed class BrowsePopup {
    public event Action? Closed;

    public readonly ControlBrowser Browser;
    public readonly ControlWindow WindowElement;

    private readonly OSWindow _window;

    public BrowsePopup(
        string name,
        Vector2i size,
        IClydeWindow ownerWindow) {
        WindowDescriptor popupWindowDescriptor = new WindowDescriptor(name,
            new() {
                new ControlDescriptorBrowser {
                    Id = new DMFPropertyString("browser"),
                    Type = new DMFPropertyString("BROWSER"),
                    Size = new DMFPropertySize(size),
                    Anchor1 = new DMFPropertyPos(0, 0),
                    Anchor2 = new DMFPropertyPos(100, 100)
                }
            }) {
                Size = new DMFPropertySize(size),
                StatusBar = new DMFPropertyBool(false)
            };

        WindowElement = new ControlWindow(popupWindowDescriptor);
        WindowElement.CreateChildControls();

        _window = WindowElement.CreateWindow();
        _window.StartupLocation = WindowStartupLocation.CenterOwner;
        _window.Owner = ownerWindow;
        _window.Closed += OnWindowClosed;

        Browser = (ControlBrowser)WindowElement.ChildControls[0];
    }

    public void Open() {
        _window.Show();
        IoCManager.Resolve<MainWindowFocus>().WasShown(_window.ClydeWindow);
        // _window.Focus();
    }

    public void Close() {
        _window.Close();
    }

    private void OnWindowClosed() {
        // BYOND deletes a browse() popup when it closes, and its page with it.
        // Left running, a page's timers keep talking to the server as this window:
        // tgui's retried "suspend" message closes whatever UI opens in it next.
        // What was put in it goes too, like a camera console's map (winset parent=), which would go on drawing.
        foreach (var control in WindowElement.ChildControls)
            control.Shutdown();

        Closed?.Invoke();
    }
}
