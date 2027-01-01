using System.Text;
using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Interface.Descriptors;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace OpenDreamClient.Interface;

/// <summary>
/// Remembers the attributes each element lists in its "saved-params" between connections,
/// the way BYOND keeps them in the player's preferences.
/// </summary>
/// <remarks>
/// Values are stored per server, one "element, attribute, value" line each, in the user data directory.
/// </remarks>
internal sealed partial class DreamInterfaceManager {
    private static readonly ResPath SavedParamsDirectory = new("/OpenDream/SavedParams");

    /// <summary>
    /// Window attributes that BYOND saves but that we can't restore yet (RT can't place, maximize or minimize windows)
    /// </summary>
    private static readonly HashSet<string> UnrestorableWindowParams = ["pos", "size", "is-minimized", "is-maximized"];

    /// <summary>
    /// The key of the client's own values, which no window has: a window's id can't be empty
    /// </summary>
    private const string ClientParamsKey = "";
    private const string SkinParam = "skin";

    // Element key -> attribute -> raw value
    private readonly Dictionary<string, Dictionary<string, string>> _savedParams = new();
    private ResPath? _savedParamsFile;

    /// <summary>
    /// Set while saved values are put back. An element that saves itself when changed would otherwise
    /// overwrite the values not put back yet with its defaults.
    /// </summary>
    private bool _applyingSavedParams;

    private void InitializeSavedParams() {
        _netManager.Disconnect += OnDisconnectSaveParams;
    }

    /// <summary>
    /// Reads this server's saved values and applies them to the interface that was just loaded
    /// </summary>
    private void LoadSavedParams() {
        ReadSavedParams();

        _applyingSavedParams = true;
        try {
            foreach (var (key, element) in EnumerateSavableElements()) {
                if (!_savedParams.TryGetValue(key, out var elementParams))
                    continue;

                foreach (var param in GetSavedParamNames(element)) {
                    if (!elementParams.TryGetValue(param, out var value))
                        continue;

                    element.SetProperty(param, value);
                }
            }
        } finally {
            _applyingSavedParams = false;
        }
    }

    /// <summary>
    /// Reads this server's saved values, without applying them to anything
    /// </summary>
    private void ReadSavedParams() {
        _savedParams.Clear();
        _savedParamsFile = null;

        if (_netManager.ServerChannel is null)
            return;

        // Colons aren't legal in Windows file names
        var address = _netManager.ServerChannel.RemoteEndPoint.ToString().Replace(':', '.');
        _savedParamsFile = SavedParamsDirectory / $"{address}.txt";

        try {
            if (_resourceManager.UserData.Exists(_savedParamsFile.Value)) {
                using var reader = _resourceManager.UserData.OpenText(_savedParamsFile.Value);

                while (reader.ReadLine() is { } line) {
                    var parts = line.Split('\t');
                    if (parts.Length != 3)
                        continue;

                    if (!_savedParams.TryGetValue(parts[0], out var elementParams)) {
                        elementParams = new();
                        _savedParams.Add(parts[0], elementParams);
                    }

                    elementParams[parts[1]] = Unescape(parts[2]);
                }
            }
        } catch (Exception e) {
            _sawmill.Warning($"Failed to read saved interface params from {_savedParamsFile}: {e.Message}");
            _savedParams.Clear();
        }
    }

    /// <summary>
    /// The skin the player picked for this server, from the values <see cref="ReadSavedParams"/> read
    /// </summary>
    private string? GetSavedSkin() {
        return _savedParams.GetValueOrDefault(ClientParamsKey)?.GetValueOrDefault(SkinParam);
    }

    /// <summary>
    /// Remembers the skin the player picked for this server
    /// </summary>
    private void SaveSkin(string skin) {
        if (!_savedParams.TryGetValue(ClientParamsKey, out var clientParams)) {
            clientParams = new();
            _savedParams.Add(ClientParamsKey, clientParams);
        }

        clientParams[SkinParam] = skin;
        WriteSavedParams();
    }

    /// <summary>
    /// Records the current values of an element's saved-params and writes them to disk
    /// </summary>
    public void SaveParams(InterfaceElement element) {
        if (_applyingSavedParams)
            return;

        foreach (var (key, savable) in EnumerateSavableElements()) {
            if (savable != element)
                continue;

            CaptureParams(key, savable);
            break;
        }

        WriteSavedParams();
    }

    /// <summary>
    /// Records the current values of every element's saved-params and writes them to disk, and the macro that's being typed
    /// </summary>
    public void SaveAllParams() {
        _playerMacrosWindow?.SaveCommands();

        if (_savedParamsFile is null)
            return;

        foreach (var (key, element) in EnumerateSavableElements())
            CaptureParams(key, element);

        WriteSavedParams();
    }

    private void OnDisconnectSaveParams(object? sender, NetDisconnectedArgs args) {
        SaveAllParams();
    }

    private void CaptureParams(string key, InterfaceElement element) {
        foreach (var param in GetSavedParamNames(element)) {
            if (!element.TryGetProperty(param, out var value))
                continue;

            if (!_savedParams.TryGetValue(key, out var elementParams)) {
                elementParams = new();
                _savedParams.Add(key, elementParams);
            }

            elementParams[param] = value.AsRaw();
        }
    }

    private void WriteSavedParams() {
        if (_savedParamsFile is not { } file)
            return;

        try {
            var builder = new StringBuilder();
            foreach (var (key, elementParams) in _savedParams) {
                foreach (var (param, value) in elementParams) {
                    builder.Append(key).Append('\t').Append(param).Append('\t').Append(Escape(value)).Append('\n');
                }
            }

            _resourceManager.UserData.CreateDir(SavedParamsDirectory);
            using var writer = _resourceManager.UserData.OpenWriteText(file);
            writer.Write(builder.ToString());
        } catch (Exception e) {
            _sawmill.Warning($"Failed to save interface params to {file}: {e.Message}");
        }
    }

    /// <summary>
    /// Every window and control, keyed by "window" or "window.control" so same-named controls in different windows don't collide
    /// </summary>
    private IEnumerable<(string Key, InterfaceElement Element)> EnumerateSavableElements() {
        foreach (var (windowId, window) in Windows) {
            yield return (windowId, window);

            foreach (var control in window.ChildControls)
                yield return ($"{windowId}.{control.Id.Value}", control);
        }
    }

    private static IEnumerable<string> GetSavedParamNames(InterfaceElement element) {
        if (element.ElementDescriptor is not ControlDescriptor descriptor)
            yield break;

        var savedParams = descriptor.SavedParams.Value; // Null when the DMF gave none
        if (string.IsNullOrWhiteSpace(savedParams))
            yield break;

        foreach (var param in savedParams.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            if (element is ControlWindow && UnrestorableWindowParams.Contains(param))
                continue;

            yield return param;
        }
    }

    private static string Escape(string value) {
        return value.Replace("\\", @"\\").Replace("\t", @"\t").Replace("\n", @"\n").Replace("\r", @"\r");
    }

    private static string Unescape(string value) {
        var builder = new StringBuilder(value.Length);

        for (int i = 0; i < value.Length; i++) {
            if (value[i] != '\\' || i == value.Length - 1) {
                builder.Append(value[i]);
                continue;
            }

            i++;
            builder.Append(value[i] switch {
                't' => '\t',
                'n' => '\n',
                'r' => '\r',
                _ => value[i]
            });
        }

        return builder.ToString();
    }
}
