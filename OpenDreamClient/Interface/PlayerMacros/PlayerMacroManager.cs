using System.IO;
using System.Linq;
using Robust.Shared.ContentPack;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Utility;

namespace OpenDreamClient.Interface.PlayerMacros;

/// <summary>
/// The player's own macros, which every macro set of a skin gets on top of its own. As in BYOND, they're either for one
/// game, told apart by world.hub, or for all of them.
/// </summary>
internal sealed partial class PlayerMacroManager {
    private static readonly ResPath Directory = new("/OpenDream/Macros");
    private static readonly ResPath AllGamesFile = Directory / "all_games.txt"; // The engine doesn't let it be a .dmf

    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private ISerializationManager _serializationManager = default!;

    private static ISawmill Sawmill => Logger.GetSawmill("opendream.macros");
    private readonly List<PlayerMacro> _macros = new();
    private readonly Dictionary<ResPath, string> _savedText = new(); // What this client knows to be in each file
    private ResPath? _gameFile;

    /// <summary>The ones for this game and for all games, in the order the player made them</summary>
    public IReadOnlyList<PlayerMacro> Macros => _macros;

    /// <summary>world.hub, or empty if the game has none</summary>
    public string Hub { get; private set; } = string.Empty;

    /// <summary>Whether the game lets the player use macros of their own</summary>
    public bool IsAllowed { get; private set; }

    public event Action? Changed;

    /// <summary>The ones to use, those that go before the others first</summary>
    public IEnumerable<PlayerMacro> Active => IsAllowed ? _macros.OrderBy(macro => macro.ForAllGames) : [];

    /// <summary>
    /// Loads the macros for a game, unless it's the one they're already loaded for
    /// </summary>
    /// <param name="hub">world.hub</param>
    /// <param name="address">The server's address, to tell a game without a hub apart</param>
    /// <param name="isAllowed">Whether the game lets the player use them</param>
    public void JoinGame(string hub, string address, bool isAllowed) {
        var gameFile = Directory / "games" / $"{GetFileName(hub.Length != 0 ? hub : $"address {address}")}.txt";
        if (gameFile == _gameFile && isAllowed == IsAllowed)
            return;

        IsAllowed = isAllowed;
        Hub = hub;
        if (gameFile != _gameFile) {
            _gameFile = gameFile;
            _macros.Clear();
            _macros.AddRange(Load(gameFile, false));
            _macros.AddRange(Load(AllGamesFile, true));
        }

        Changed?.Invoke();
    }

    public void LeaveGame() {
        _gameFile = null;
        IsAllowed = false;
        _macros.Clear();
        Changed?.Invoke();
    }

    public void Add(PlayerMacro macro) {
        _macros.Add(macro);
        SaveChanges();
    }

    public void Remove(PlayerMacro macro) {
        _macros.Remove(macro);
        SaveChanges();
    }

    /// <summary>
    /// Adds the macros in one of BYOND's files to those for this game, without the ones that are already there
    /// </summary>
    /// <param name="text">What's in the file</param>
    /// <param name="found">How many it has</param>
    /// <param name="added">How many of them are new</param>
    public PlayerMacroFile.Result Import(string text, out int found, out int added) {
        var result = PlayerMacroFile.Read(text, false, _serializationManager, out var macros);

        found = macros.Count;
        added = 0;
        foreach (var macro in macros) {
            if (_macros.Any(other => other.DoesSameAs(macro)))
                continue;

            _macros.Add(macro);
            added++;
        }

        if (added != 0)
            SaveChanges();
        return result;
    }

    /// <summary>
    /// Call after changing one of the macros
    /// </summary>
    public void SaveChanges() {
        if (_gameFile is { } gameFile) {
            Save(gameFile, false);
            Save(AllGamesFile, true);
        }

        Changed?.Invoke();
    }

    private List<PlayerMacro> Load(ResPath file, bool forAllGames) {
        var macros = Read(file, forAllGames);

        _savedText[file] = PlayerMacroFile.Write(macros);
        return macros;
    }

    private List<PlayerMacro> Read(ResPath file, bool forAllGames) {
        try {
            if (!_resourceManager.UserData.Exists(file))
                return [];

            var text = _resourceManager.UserData.ReadAllText(file);
            if (PlayerMacroFile.Read(text, forAllGames, _serializationManager, out var macros) == PlayerMacroFile.Result.Ok)
                return macros;

            // The next change replaces the file
            var backup = file.WithExtension("bak");
            _resourceManager.UserData.WriteAllText(backup, text);
            Sawmill.Error($"Couldn't read the macros in {file}, so they're kept in {backup}");
        } catch (Exception e) {
            Sawmill.Error($"Couldn't load the macros in {file}: {e}");
        }

        return [];
    }

    /// <summary>
    /// Only writes the file if these macros changed, as another client may have changed the ones for all games since
    /// </summary>
    private void Save(ResPath file, bool forAllGames) {
        try {
            var text = PlayerMacroFile.Write(_macros.Where(macro => macro.ForAllGames == forAllGames));
            if (_savedText.GetValueOrDefault(file) == text)
                return;

            _resourceManager.UserData.CreateDir(file.Directory);
            _resourceManager.UserData.WriteAllText(file, text);
            _savedText[file] = text;
        } catch (Exception e) {
            Sawmill.Error($"Couldn't save the macros in {file}: {e}");
        }
    }

    /// <summary>
    /// The server picks its hub, so this only leaves what can't make it a path, or a name that Windows keeps for itself
    /// </summary>
    private static string GetFileName(string game) {
        var name = game.ToLowerInvariant().ToCharArray();
        for (int i = 0; i < name.Length; i++) {
            if (!char.IsAsciiLetterOrDigit(name[i]))
                name[i] = '_';
        }

        return $"game_{new string(name, 0, Math.Min(name.Length, 100))}";
    }
}
