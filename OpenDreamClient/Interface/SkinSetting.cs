using OpenDreamShared;
using Robust.Shared;
using Robust.Shared.Configuration;

namespace OpenDreamClient.Interface;

/// <summary>
/// The client settings a skin's checkboxes and sliders can show and change with their setting attribute,
/// which isn't a BYOND attribute. Only these few: a skin can't reach any other client setting.
/// </summary>
internal static class SkinSetting {
    /// <param name="onChanged">Called with the setting's value now, and whenever it changes</param>
    /// <returns>Null for a setting checkboxes can't have</returns>
    public static SkinSetting<bool>? ForCheckBox(IConfigurationManager config, string name, Action<bool> onChanged) {
        CVarDef<bool>? cvar = name.ToLowerInvariant() switch {
            "view3d" => OpenDreamCVars.View3D,
            "light-shadows" => OpenDreamCVars.LightShadows,
            "weather-flashes" => OpenDreamCVars.WeatherFlashes,
            "mute-unfocused" => CVars.AudioMuteUnfocused,
            _ => null
        };

        return (cvar != null) ? new SkinSetting<bool>(config, name, cvar, value => value, value => value, onChanged) : null;
    }

    /// <param name="onChanged">Called with the setting's value now, and whenever it changes, from 0 to 100</param>
    /// <returns>Null for a setting sliders can't have</returns>
    public static SkinSetting<float>? ForSlider(IConfigurationManager config, string name, Action<float> onChanged) {
        return name.ToLowerInvariant() switch {
            "volume" => new SkinSetting<float>(config, name, CVars.AudioMasterVolume,
                value => value * 100f, value => Math.Clamp(value, 0f, 100f) / 100f, onChanged),
            _ => null
        };
    }
}

/// <summary>
/// A client setting that a skin control is following, until disposed
/// </summary>
internal sealed class SkinSetting<T> : IDisposable where T : notnull {
    public readonly string Name;

    private readonly IConfigurationManager _config;
    private readonly CVarDef<T> _cvar;
    private readonly Func<T, T> _toControl, _fromControl;
    private readonly Action<T> _onChanged;

    public SkinSetting(IConfigurationManager config, string name, CVarDef<T> cvar, Func<T, T> toControl,
        Func<T, T> fromControl, Action<T> onChanged) {
        Name = name;
        _config = config;
        _cvar = cvar;
        _toControl = toControl;
        _fromControl = fromControl;
        _onChanged = onChanged;

        _config.OnValueChanged(_cvar, OnCVarChanged, invokeImmediately: true);
    }

    /// <summary>Changes the setting to the control's new value</summary>
    public void Set(T controlValue) {
        _config.SetCVar(_cvar, _fromControl(controlValue));
    }

    private void OnCVarChanged(T value) {
        _onChanged(_toControl(value));
    }

    public void Dispose() {
        _config.UnsubValueChanged(_cvar, OnCVarChanged);
    }
}
