using System.Text;

namespace OpenDreamClient.Interface.PlayerMacros;

/// <summary>
/// Reads and writes macros the way BYOND keeps a player's own: a macros.dmf with one macro set that has no name.
/// OpenDream's files are the same, so either can be used for the other.
/// </summary>
internal static class PlayerMacroFile {
    public enum Result {
        Ok,
        Skin, // A game's own skin. BYOND keeps its skin.dmf next to the macros.dmf for that game.
        NoMacroLine, // There are macros, but not the "macro" line that BYOND needs above them
        Utf16,
        Blank, // Only zeros, as a crash while saving can leave it
        Unknown
    }

    /// <summary>
    /// Reads what BYOND does, which is more than it writes: players also edit these files by hand. One bad macro doesn't
    /// keep the others out. Measured in BYOND 516.1689. Only a macro without a key is kept here, for the player to give
    /// it one, where BYOND leaves it out.
    /// </summary>
    public static Result Read(string text, bool forAllGames, out List<PlayerMacro> macros) {
        macros = [];

        var reader = new Reader(text.TrimStart('\uFEFF'));
        var hasMacroSet = false;
        var hasElement = false;
        var inMacro = false;
        string? name = null, command = null;

        while (reader.NextStatement(out var word, out var hasEquals, out var value)) {
            switch (word.ToLowerInvariant()) {
                case "window" or "menu" when !hasEquals:
                    macros.Clear();
                    return Result.Skin;
                case "macro" when !hasEquals:
                    FinishMacro(macros);
                    hasMacroSet = true;
                    break;
                case "elem" when !hasEquals:
                    FinishMacro(macros);
                    inMacro = hasMacroSet;
                    hasElement = true;
                    break;
                case "name": // The last one counts
                    name = value;
                    break;
                case "command":
                    command = value;
                    break;
            }
        }

        FinishMacro(macros);
        if (hasMacroSet || string.IsNullOrWhiteSpace(text))
            return Result.Ok;
        if (hasElement)
            return Result.NoMacroLine;

        // UTF-16 that's read as UTF-8 has a zero next to each letter, and two invalid characters in front
        var withoutZeros = text.Replace("\0", "").TrimStart('\uFFFD');
        if (string.IsNullOrWhiteSpace(withoutZeros))
            return Result.Blank;
        return withoutZeros.Length != text.Length && Read(withoutZeros, forAllGames, out _) != Result.Unknown
            ? Result.Utf16
            : Result.Unknown;

        void FinishMacro(List<PlayerMacro> finished) {
            if (inMacro && (name != null || command != null))
                finished.Add(PlayerMacro.FromName(name?.Replace(' ', '+') ?? string.Empty, command ?? string.Empty, forAllGames));

            inMacro = false;
            name = command = null;
        }
    }

    public static string Write(IEnumerable<PlayerMacro> macros) {
        var builder = new StringBuilder("macro \n");
        foreach (var macro in macros) {
            builder.Append("\telem \n\t\tname = \"").Append(Escape(macro.Name))
                .Append("\"\n\t\tcommand = \"").Append(Escape(macro.Command)).Append("\"\n");
        }

        return builder.ToString();
    }

    private static string Escape(string value) {
        return value.Replace("\\", @"\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", @"\n").Replace("\t", @"\t");
    }

    /// <summary>
    /// Goes through the lines of a file, each a word with a value: <c>elem "id"</c> or <c>name = "F8"</c>
    /// </summary>
    private sealed class Reader(string text) {
        private int _index;

        public bool NextStatement(out string word, out bool hasEquals, out string value) {
            while (_index < text.Length && (char.IsWhiteSpace(text[_index]) || IsSeparator(text[_index])))
                _index++;

            var start = _index;
            while (_index < text.Length && text[_index] != '=' && !char.IsWhiteSpace(text[_index]) && !IsSeparator(text[_index]))
                _index++;
            word = text[start.._index];

            SkipSpaces();
            hasEquals = _index < text.Length && text[_index] == '=';
            if (hasEquals) {
                _index++;
                SkipSpaces();
            }

            value = ReadValue();
            while (_index < text.Length && !IsEndOfLine(text[_index]) && !IsSeparator(text[_index])) // Nothing else counts
                _index++;

            return word.Length != 0 || hasEquals;
        }

        private string ReadValue() {
            if (_index < text.Length && text[_index] is ('"' or '\''))
                return ReadString(text[_index++]);

            var start = _index;
            while (_index < text.Length && !char.IsWhiteSpace(text[_index]) && !IsSeparator(text[_index]))
                _index++;
            return text[start.._index];
        }

        /// <summary>One left open runs on to the next quote, or the end of the file</summary>
        private string ReadString(char quote) {
            var builder = new StringBuilder();

            for (; _index < text.Length && text[_index] != quote; _index++) {
                var c = text[_index];
                if (c == '\\' && _index + 1 < text.Length) {
                    c = text[++_index] switch {
                        'n' => '\n',
                        't' => '\t',
                        var escaped => escaped
                    };
                }

                if (c != '\r') // BYOND writes one in front of the \n between two commands
                    builder.Append(c);
            }

            if (_index < text.Length)
                _index++; // The quote
            return builder.ToString();
        }

        private void SkipSpaces() {
            while (_index < text.Length && char.IsWhiteSpace(text[_index]) && !IsEndOfLine(text[_index]))
                _index++;
        }

        private static bool IsEndOfLine(char c) => c is '\n' or '\r';

        private static bool IsSeparator(char c) => c is ';' or '&';
    }
}
