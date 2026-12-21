using System.Globalization;
using OpenDreamClient.Interface.Controls.UI;
using OpenDreamShared.Interface.Descriptors;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace OpenDreamClient.Interface.Controls;

internal sealed class ControlLabel(ControlDescriptor controlDescriptor, ControlWindow window) : InterfaceControl(controlDescriptor, window) {
    private PanelContainer _container = default!;
    private Label _label = default!;

    /// <summary>What it shows in place of its text with show-connection, which isn't a BYOND attribute</summary>
    private ConnectionStatus? _connection;

    protected override Control CreateUIElement() {
        _label = new Label {
            HorizontalExpand = true,
            VerticalExpand = true
        };

        _container = new PanelContainer();
        _container.AddChild(_label);

        return _container;
    }

    protected override void UpdateElementDescriptor() {
        base.UpdateElementDescriptor();

        ControlDescriptorLabel controlDescriptor = (ControlDescriptorLabel)ElementDescriptor;
        _label.Text = controlDescriptor.Text.AsRaw();
        _label.FontColorOverride = DreamStylesheet.SkinTextColor(ControlDescriptor.TextColor.Value);
        UpdateConnection(controlDescriptor);

        (_label.Align, _label.VAlign) = controlDescriptor.Align.AsRaw().ToLower(CultureInfo.InvariantCulture) switch {
            "center" => (Label.AlignMode.Center, Label.VAlignMode.Center),
            "left" => (Label.AlignMode.Left, Label.VAlignMode.Center),
            "right" => (Label.AlignMode.Right, Label.VAlignMode.Center),
            "top" => (Label.AlignMode.Center, Label.VAlignMode.Top),
            "bottom" => (Label.AlignMode.Center, Label.VAlignMode.Bottom),
            "top-left" => (Label.AlignMode.Left, Label.VAlignMode.Top),
            "top-right" => (Label.AlignMode.Right, Label.VAlignMode.Top),
            "bottom-left" => (Label.AlignMode.Left, Label.VAlignMode.Bottom),
            "bottom-right" => (Label.AlignMode.Right, Label.VAlignMode.Bottom),
            _ => (Label.AlignMode.Center, Label.VAlignMode.Center)
            // TODO: This can also take DM direction flags like WEST, or 0 for center
        };

        if (_connection != null) {
            _connection.HorizontalAlignment = _label.Align switch {
                Label.AlignMode.Left => Control.HAlignment.Left,
                Label.AlignMode.Right => Control.HAlignment.Right,
                _ => Control.HAlignment.Center
            };

            _connection.VerticalAlignment = _label.VAlign switch {
                Label.VAlignMode.Top => Control.VAlignment.Top,
                Label.VAlignMode.Bottom => Control.VAlignment.Bottom,
                _ => Control.VAlignment.Center
            };
        }
    }

    private void UpdateConnection(ControlDescriptorLabel descriptor) {
        if (descriptor.ShowConnection.Value == (_connection != null)) {
            if (_connection != null)
                _connection.Text.FontColorOverride = _label.FontColorOverride;

            return;
        }

        if (descriptor.ShowConnection.Value) {
            _connection = new ConnectionStatus();
            _connection.Text.FontColorOverride = _label.FontColorOverride;
            _container.AddChild(_connection);
            _label.Visible = false;
        } else {
            _connection!.Orphan();
            _connection = null;
            _label.Visible = true;
        }
    }
}
