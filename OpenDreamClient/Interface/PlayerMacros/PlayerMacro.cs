namespace OpenDreamClient.Interface.PlayerMacros;

/// <summary>When a macro runs its command</summary>
public enum MacroTrigger {
    Press,
    Hold, // +REP, over and over until the key is let go of
    Release // +UP
}

/// <summary>
/// A macro that the player made, besides the ones in the game's skin
/// </summary>
public sealed class PlayerMacro {
    /// <summary>The key and its modifiers as macros write them, such as "CTRL+Q". Empty until the player picks one.</summary>
    public string Key {
        get;
        set {
            field = value;
            Keybind = ParsedKeybind.TryParse(Name, out var keybind) ? keybind : null;
        }
    } = string.Empty;

    public MacroTrigger Trigger {
        get;
        set {
            field = value;
            Keybind = ParsedKeybind.TryParse(Name, out var keybind) ? keybind : null;
        }
    }

    /// <summary>What it runs, one command on each line</summary>
    public string Command = string.Empty;

    /// <summary>Whether it's for every game, rather than only the one it was made in</summary>
    public bool ForAllGames;

    /// <summary>What it's on, or null if that's no key that OpenDream knows</summary>
    public ParsedKeybind? Keybind { get; private set; }

    /// <summary>The key, modifiers and trigger, as a macro's name has them in a skin</summary>
    public string Name => Trigger switch {
        MacroTrigger.Hold => $"{Key}+REP",
        MacroTrigger.Release => $"{Key}+UP",
        _ => Key
    };

    /// <param name="name">A macro's name as it is in a skin, such as "CTRL+Q+UP"</param>
    /// <param name="command">Its command</param>
    /// <param name="forAllGames">Whether it's for every game</param>
    public static PlayerMacro FromName(string name, string command, bool forAllGames) {
        var key = new List<string>();
        var trigger = MacroTrigger.Press;

        foreach (var part in name.Split('+', StringSplitOptions.TrimEntries)) {
            if (part.Equals("REP", StringComparison.OrdinalIgnoreCase))
                trigger = MacroTrigger.Hold;
            else if (part.Equals("UP", StringComparison.OrdinalIgnoreCase))
                trigger = MacroTrigger.Release;
            else
                key.Add(part);
        }

        return new PlayerMacro {
            Key = string.Join('+', key),
            Trigger = trigger,
            Command = command,
            ForAllGames = forAllGames
        };
    }

    /// <summary>Whether both do the same, no matter which games they're for</summary>
    public bool DoesSameAs(PlayerMacro other) {
        var sameKey = (Keybind is { } keybind && other.Keybind is { } otherKeybind)
            ? keybind.IsSameKey(otherKeybind)
            : Key.Equals(other.Key, StringComparison.OrdinalIgnoreCase);

        return sameKey && Trigger == other.Trigger && Command == other.Command;
    }
}
