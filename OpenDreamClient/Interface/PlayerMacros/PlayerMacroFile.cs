using System.Linq;
using System.Text;
using OpenDreamShared.Interface.DMF;
using Robust.Shared.Serialization.Manager;

namespace OpenDreamClient.Interface.PlayerMacros;

/// <summary>
/// Reads and writes macros the way BYOND keeps a player's own: a macros.dmf with one macro set that has no name.
/// OpenDream's files are the same, so either can be used for the other.
/// </summary>
internal static class PlayerMacroFile {
    public enum Result {
        Ok,
        Unreadable,
        Skin // A game's own skin. BYOND keeps its skin.dmf next to the macros.dmf for that game.
    }

    public static Result Read(string text, bool forAllGames, ISerializationManager serializationManager, out List<PlayerMacro> macros) {
        macros = [];

        try {
            var parser = new DMFParser(new DMFLexer(text.TrimStart('\uFEFF')), serializationManager);
            var descriptor = parser.Interface();
            if (descriptor.WindowDescriptors.Count != 0 || descriptor.MenuDescriptors.Count != 0)
                return Result.Skin;
            if (parser.Errors.Count != 0 || (descriptor.MacroSetDescriptors.Count == 0 && !string.IsNullOrWhiteSpace(text)))
                return Result.Unreadable;

            macros.AddRange(descriptor.MacroSetDescriptors
                .SelectMany(macroSet => macroSet.Macros)
                .Select(macro => PlayerMacro.FromName(macro.Name.AsRaw(), macro.Command.AsRaw() ?? string.Empty, forAllGames))); // Null if it has none
            return Result.Ok;
        } catch (Exception) { // The parser throws at some of what isn't a skin at all
            macros.Clear();
            return Result.Unreadable;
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
}
