using Robust.Shared.Configuration;

namespace OpenDreamClient;

/// <summary>
/// Saves the settings changed while playing, which the engine only keeps until the client closes. It doesn't matter how
/// they're changed: by a command, a key, a verb or a skin's checkbox or slider.
/// </summary>
/// <remarks>
/// Only settings with <see cref="CVar.ARCHIVE"/> are saved. Servers can change them too, by having the client run a command
/// with winset(). That's saved as well: it can't be told apart from a verb doing what the player asked for. A setting that
/// shouldn't carry over to the next server can't have that flag.
/// <br/>
/// Nothing is saved once a replay has been opened, see <see cref="Stop"/>.
/// </remarks>
public sealed partial class SettingsSaver {
    [Dependency] private IConfigurationManager _configurationManager = default!;

    // Dragging a slider changes its setting many times a second, so the file is written once the changes stop
    private const float SaveDelay = 1f;

    private float? _timeUntilSave;

    public void Initialize() {
        _configurationManager.OnCVarValueChanged += OnCVarValueChanged;
    }

    public void FrameUpdate(float deltaSeconds) {
        _timeUntilSave -= deltaSeconds;
        if (_timeUntilSave <= 0f)
            Save();
    }

    /// <summary>
    /// Saves what's still waiting to be saved, and nothing that changes after this. For when the client closes, and for
    /// when it opens a replay: the engine loads the recording server's settings as if they came from the player's settings
    /// file, so they'd be written to it, over the player's own network settings.
    /// </summary>
    public void Stop() {
        _configurationManager.OnCVarValueChanged -= OnCVarValueChanged;

        if (_timeUntilSave != null)
            Save();
    }

    private void Save() {
        _timeUntilSave = null;
        _configurationManager.SaveToFile();
    }

    private void OnCVarValueChanged(CVarChangeInfo change) {
        // Replicated ones are mostly the server's settings, which it sends to every client that connects
        var flags = _configurationManager.GetCVarFlags(change.Name);
        if ((flags & CVar.ARCHIVE) != 0 && (flags & CVar.REPLICATED) == 0)
            _timeUntilSave = SaveDelay;
    }
}
