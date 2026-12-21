using System.Globalization;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;

namespace OpenDreamClient.Interface.Controls;

internal sealed partial class ControlBar : InterfaceControl {
    [Dependency] private IConfigurationManager _configurationManager = default!;

    private ProgressBar? _bar;
    private SkinSetting<float>? _setting;

    /// <summary>Set while the slider is being moved to the descriptor's value, which isn't the player moving it</summary>
    private bool _updatingSlider;
    private Slider? _slider;
    private Control _container = default!; // Created by base constructor

    private ControlDescriptorBar BarDescriptor => (ControlDescriptorBar)ElementDescriptor;

    public ControlBar(ControlDescriptor controlDescriptor, ControlWindow window) : base(controlDescriptor, window) {
    }

    protected override void UpdateElementDescriptor() {
        base.UpdateElementDescriptor();

        UpdateSetting();

        //width
        float barWidth = BarDescriptor.Width.Value;

        //TODO dir - these both need RT level changes
        //TODO angles

        //is-slider
        if (BarDescriptor.IsSlider.Value) {
            if (_slider is null) {
                _slider = new Slider {
                    MaxValue = 100,
                    MinValue = 0,
                    Margin = new Thickness(4),
                    HorizontalExpand = true,
                    VerticalExpand = (barWidth == 0f),
                    MinHeight = barWidth,
                    Value = BarDescriptor.Value.Value
                };

                _slider.OnValueChanged += OnSliderMoved;
                _slider.OnReleased += _ => OnValueChanged(_slider);

                if (_bar is not null) {
                    _container.RemoveChild(_bar);
                    _bar = null;
                }

                _container.AddChild(_slider);
            } else {
                _updatingSlider = true;
                _slider.Value = BarDescriptor.Value.Value;
                _updatingSlider = false;
            }

            //bar-color, on a copy of the grabber the stylesheet gives every slider
            if (DreamStylesheet.IsNanotrasen && BarDescriptor.BarColor.Value == Color.Transparent) {
                _slider.GrabberStyleBoxOverride = null; // The theme's grabber, which this default color would hide
            } else if (_slider.TryGetStyleProperty<StyleBoxFlat>(Slider.StylePropertyGrabber, out var box)) {
                _slider.GrabberStyleBoxOverride = new StyleBoxFlat(box) { BackgroundColor = BarDescriptor.BarColor.Value };
            }
        } else {
            if (_bar is null) {
                _bar = new ProgressBar {
                    MaxValue = 100,
                    MinValue = 0,
                    Margin = new Thickness(4),
                    HorizontalExpand = true,
                    VerticalExpand = (barWidth == 0f),
                    MinHeight = barWidth,
                    Value = BarDescriptor.Value.Value
                };

                _bar.OnValueChanged += OnValueChanged;

                if (_slider is not null) {
                    _container.RemoveChild(_slider);
                    _slider = null;
                }

                _container.AddChild(_bar);
            } else {
                _bar.Value = BarDescriptor.Value.Value;
            }

            //bar-color
            if (_bar.TryGetStyleProperty<StyleBoxFlat>(ProgressBar.StylePropertyForeground, out var box)) {
                _bar.ForegroundStyleBoxOverride = new StyleBoxFlat(box) { BackgroundColor = BarDescriptor.BarColor.Value };
            }
        }
    }

    /// <summary>
    /// Keeps the value and the setting in step as the player drags the slider. Its on-change runs once they let go.
    /// </summary>
    private void OnSliderMoved(Robust.Client.UserInterface.Controls.Range range) {
        if (_updatingSlider)
            return;

        BarDescriptor.Value = new DMFPropertyNum(range.Value);
        _setting?.Set(range.Value);
    }

    /// <summary>
    /// Follows the client setting in the setting attribute, which isn't a BYOND attribute
    /// </summary>
    private void UpdateSetting() {
        var settingName = BarDescriptor.Setting.Value;
        if (_setting?.Name == settingName)
            return;

        _setting?.Dispose();
        _setting = null;
        if (string.IsNullOrEmpty(settingName))
            return;

        _setting = SkinSetting.ForSlider(_configurationManager, settingName, value => {
            BarDescriptor.Value = new DMFPropertyNum(value);
            if (_slider != null && _setting != null) { // Not while it's being made, before the slider is set
                _updatingSlider = true;
                _slider.Value = value;
                _updatingSlider = false;
            }
        });

        if (_setting == null)
            Logger.GetSawmill("opendream.interface").Warning($"Bar \"{Id.Value}\" has an unknown setting \"{settingName}\"");
    }

    public override void Shutdown() {
        base.Shutdown();
        _setting?.Dispose();
        _setting = null;
    }

    private void OnValueChanged(Robust.Client.UserInterface.Controls.Range range) {
        //don't run while you're still sliding, only after
        // TODO: RT doesn't update Grabbed until after OnValueChanged, fix that
        //if (_slider is not null && _slider.Grabbed)
        //    return;

        if (!string.IsNullOrEmpty(BarDescriptor.OnChange.Value)) {
            var valueReplaced =
                BarDescriptor.OnChange.Value.Replace("[[*]]", range.Value.ToString(CultureInfo.InvariantCulture));

            InterfaceManager.RunCommand(valueReplaced);
        }
    }

    protected override Control CreateUIElement() {
        _container = new Control();
        return _container;
    }
}
