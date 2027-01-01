using System.IO;
using System.Linq;
using System.Text;
using OpenDreamClient.Interface.PlayerMacros;
using Robust.Client.UserInterface;
using Robust.Shared.Network;

namespace OpenDreamClient.Interface;

/// <summary>
/// The player's own macros, and the window to change them
/// </summary>
internal sealed partial class DreamInterfaceManager {
    private const int MaxMacroFileLength = 1024 * 1024;

    [Dependency] private PlayerMacroManager _playerMacros = default!;

    private PlayerMacrosWindow? _playerMacrosWindow;
    private bool _playerMacrosChanged;
    private InterfaceMacroSet? _macroSetShown; // The active one when the window was last refreshed

    private void InitializePlayerMacros() {
        _playerMacros.Changed += () => _playerMacrosChanged = true;
        _netManager.Disconnect += OnDisconnectPlayerMacros;
    }

    private void OnDisconnectPlayerMacros(object? sender, NetDisconnectedArgs args) {
        _playerMacrosWindow?.Close();
        _playerMacros.LeaveGame();
    }

    /// <summary>
    /// Gives the macro sets what the player changed. Not when they change it, as the engine may be going through the
    /// key bindings then, to run what a click or key does.
    /// </summary>
    private void UpdatePlayerMacros() {
        if (_playerMacrosChanged) {
            _playerMacrosChanged = false;
            foreach (var macroSet in MacroSets.Values)
                macroSet.SetPlayerMacros(_playerMacros.Active);
        }

        if (_playerMacrosWindow == null)
            return;

        foreach (var macroSet in MacroSets.Values) {
            if (!macroSet.IsActive || macroSet == _macroSetShown)
                continue;

            _macroSetShown = macroSet; // Other keys are the game's own now
            _playerMacrosWindow.Refresh();
            break;
        }
    }

    private void OpenPlayerMacros() {
        if (_netManager.ServerChannel == null) // In a replay there's nothing to run them
            return;

        _playerMacrosWindow?.Close(); // The engine can't bring a window to the front, but a new one opens there

        var window = new PlayerMacrosWindow(_clyde.MainWindow, ImportPlayerMacros);
        window.Closed += () => {
            if (_playerMacrosWindow == window)
                _playerMacrosWindow = null;
        };

        _playerMacrosWindow = window;
        window.Show();
    }

    private async void ImportPlayerMacros() {
        var name = "The file";

        try {
            var filters = new FileDialogFilters(new FileDialogFilters.Group("dmf"));
            var (stream, pickedName) = await _fileDialogManager.GetFileAndName(filters, FileAccess.Read);
            if (stream == null || pickedName == null)
                return; // They cancelled

            await using (stream) {
                name = pickedName;
                if (stream.Length > MaxMacroFileLength) {
                    ShowImportProblem($"{name} is too large to be a macro file. The most is {MaxMacroFileLength / 1024 / 1024} MB.");
                    return;
                }

                var data = new byte[stream.Length];
                await stream.ReadExactlyAsync(data);
                if (_netManager.ServerChannel == null) // They left while picking it
                    return;

                var text = Encoding.UTF8.GetString(data);
                var result = _playerMacros.Import(text, out var found, out var added);
                if (GetImportProblem(name, text, result, found, added) is { } problem)
                    ShowImportProblem(problem);
            }
        } catch (Exception e) { // Another program may have it open, for example
            _sawmill.Error($"Couldn't import a macro file: {e}");
            ShowImportProblem($"{name} couldn't be imported.\n{e.Message}");
        }
    }

    /// <returns>What to tell the player, or null if the new macros in the window say enough</returns>
    internal static string? GetImportProblem(string name, string text, PlayerMacroFile.Result result, int found, int added) {
        return result switch {
            PlayerMacroFile.Result.Skin => $"{name} is a game's skin. Your own macros are in macros.dmf.",
            PlayerMacroFile.Result.NoMacroLine => $"{name} has no \"macro\" line. Add one above the first \"elem\".",
            PlayerMacroFile.Result.Utf16 => $"{name} is saved as UTF-16. Save it as UTF-8 instead.",
            PlayerMacroFile.Result.Blank => $"{name} is damaged. There's nothing but zeros in it.",
            PlayerMacroFile.Result.Unknown => $"{name} isn't a macro file. It starts with:\n{GetStart(text)}",
            _ when found == 0 => $"{name} has no macros in it.",
            _ when added == 0 => $"You already have all the macros in {name}.",
            _ => null
        };
    }

    /// <summary>The first line with something on it, to tell from a screenshot what kind of file it is</summary>
    private static string GetStart(string text) {
        const int maxLength = 40;

        var line = text.Split('\n', '\r').Select(line => line.Trim()).First(line => line.Length != 0);
        var start = line[..Math.Min(line.Length, maxLength)].ToCharArray();
        for (int i = 0; i < start.Length; i++) {
            if (char.IsControl(start[i]))
                start[i] = '?';
        }

        return new string(start) + (line.Length > maxLength ? "..." : "");
    }

    private void ShowImportProblem(string problem) {
        _sawmill.Warning($"Macro import: {problem}");
        OpenAlert("Macros", problem, "Ok", null, null, null);
    }

    /// <summary>Whether the player has a macro on a key that does something else in OpenDream, which it then goes before</summary>
    private bool HasPlayerMacroOn(Robust.Client.Input.Keyboard.Key key) {
        foreach (var macroSet in MacroSets.Values) {
            if (macroSet.IsActive)
                return macroSet.HasPlayerMacroOn(key);
        }

        return false;
    }
}
