using System.Threading.Tasks;
using DMCompiler.Json;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamRuntime.Procs;
using OpenDreamShared.Dream;

namespace OpenDreamRuntime;

// The arguments that players pick from a list, as in "mob/M in mob_list".
// The lists are made here each time, since most can only be evaluated on the server.
// The client gets their names, and sends back the one picked. What that stood for has to be in the list as it is by then.
public sealed partial class ServerVerbSystem {
    private const DreamValueType EnteredTypes = ~(DreamValueType.AllAtomTypes | DreamValueType.Null);

    private static VerbArgList GetArgumentList(DreamProc verb, int argument) {
        var types = verb.ArgumentTypes![argument];
        if ((types & EnteredTypes) != 0)
            return VerbArgList.None;

        return (verb as DMProc)?.ArgumentListProcs?[argument] switch {
            null => (types & DreamValueType.AllAtomTypes) != 0 ? VerbArgList.View : VerbArgList.None,
            ProcArgumentJson.ViewList => VerbArgList.View,
            _ => VerbArgList.Values
        };
    }

    private void OnVerbChoicesRequested(RequestVerbChoicesEvent msg, EntitySessionEventArgs args) {
        var connection = _dreamManager.GetConnectionBySession(args.SenderSession);
        var src = _dreamManager.GetFromClientReference(connection, msg.Src);
        var argument = msg.Arguments.Length;

        if (src == null || !_verbIdToProc.TryGetValue(msg.VerbId, out var verb) || !CanExecute(connection, src, verb) ||
            argument >= _verbs[msg.VerbId].Arguments.Length || _verbs[msg.VerbId].Arguments[argument].List == VerbArgList.None) {
            RaiseNetworkEvent(new VerbChoicesEvent(msg.RequestId, null, false), args.SenderSession);
            return;
        }

        DreamThread.Run($"List arguments of verb {msg.VerbId} for {args.SenderSession.Name}", async state => {
            var previous = new DreamValue[argument];

            try {
                string[]? names = null;
                var hasMore = false;

                var invalid = await ConvertArguments(state, connection, src, verb, msg.Arguments, previous, false);
                if (invalid == null) {
                    var list = await GetList(state, connection, src, verb, argument, previous);

                    names = GetNames(connection, list, verb.ArgumentTypes![argument], msg.Filter, out hasMore, out var choices);
                    if (!hasMore) // Otherwise there's nothing to pick from yet
                        connection.OfferedChoices.Add(msg.RequestId, choices);
                }

                if (connection.Session == null)
                    return DreamValue.Null;

                if (invalid != null)
                    RaiseNetworkEvent(new InvalidVerbArgumentEvent(msg.VerbId, invalid), connection.Session);
                RaiseNetworkEvent(new VerbChoicesEvent(msg.RequestId, names, hasMore), connection.Session);
                return DreamValue.Null;
            } finally {
                foreach (var value in previous)
                    value.DecRef();
            }
        }).Dispose();
    }

    /// <summary>
    /// Converts the arguments a client gave to DreamValues, and checks that it may give them
    /// </summary>
    /// <param name="state">The state of the running thread</param>
    /// <param name="connection">The user</param>
    /// <param name="src">The target of the verb</param>
    /// <param name="verb">The verb. Takes at least as many arguments as are given.</param>
    /// <param name="given">What the client gave</param>
    /// <param name="converted">Where the values go, each with a reference that the caller has to release</param>
    /// <param name="receiveFiles">Whether to get the files the client gave. Otherwise they're null.</param>
    /// <returns>The first argument that isn't valid, or null if they all are</returns>
    private async Task<string?> ConvertArguments(AsyncNativeProc.AsyncNativeProcState state, DreamConnection connection, DreamObject src, DreamProc verb, object?[] given, DreamValue[] converted, bool receiveFiles) {
        for (int i = 0; i < given.Length; i++) {
            var types = verb.ArgumentTypes![i];
            var hasList = GetArgumentList(verb, i) != VerbArgList.None;
            var value = DreamValue.Null;
            bool valid;

            if (hasList && given[i] is VerbArgChoice choice) {
                DreamObjectAtom? picked = null;

                if (choice.RequestId is { } requestId && !connection.OfferedChoices.TryGet(requestId, choice.Name, out picked))
                    return $"{choice.Name} (no longer there)";

                if (picked != null) {
                    value = new(picked);
                    value.IncRef(); // Nothing else may hold it while we get the list
                    converted[i] = value;
                    if (!IsOfAtomType(picked, types)) // It can be from another argument's list
                        return choice.Name;
                    if (!Contains(await GetList(state, connection, src, verb, i, converted[..i]), value))
                        return $"{choice.Name} (no longer there)";
                    valid = true;
                } else {
                    var list = await GetList(state, connection, src, verb, i, converted[..i]);

                    valid = TryFindByName(connection, list, types, choice.Name, out value);
                    value.IncRef();
                }
            } else if (hasList && given[i] is null) {
                valid = (types & DreamValueType.Null) != 0;
            } else if (given[i] is FileUpload file) {
                var resource = receiveFiles ? await connection.ReceiveUpload(state, types, file) : null;

                valid = !receiveFiles || resource != null;
                if (resource != null)
                    value = new(resource);
            } else {
                valid = (!hasList || given[i] is ClientObjectReference) && connection.TryConvertPromptResponse(types, given[i], out value);
                if (!valid)
                    value = DreamValue.Null;
                value.IncRef(); // Nothing else may hold it while we get the list

                // It was picked on the map, without asking for the list
                if (valid && hasList)
                    valid = Contains(await GetList(state, connection, src, verb, i, converted[..i]), value);
            }

            converted[i] = value;
            if (!valid) {
                _sawmill.Info($"User \"{connection.Key}\" gave an invalid value for argument #{i + 1} of verb \"{verb.Name}\"");
                return value.IsNull ? given[i]?.ToString() ?? "null" : value.StringifyWithoutArticle();
            }
        }

        return null;
    }

    /// <summary>
    /// Evaluates the list that an argument is picked from. This runs DM code.
    /// </summary>
    /// <param name="previous">The arguments before this one</param>
    /// <returns>The list, valid until the state's next call</returns>
    private Task<DreamValue> GetList(AsyncNativeProc.AsyncNativeProcState state, DreamConnection connection, DreamObject src, DreamProc verb, int argument, DreamValue[] previous) {
        if (GetArgumentList(verb, argument) == VerbArgList.Values)
            return state.Call(_objectTree.Procs[((DMProc)verb).ArgumentListProcs![argument]!.Value], src, connection.Mob, previous);
        if (!_objectTree.TryGetGlobalProc("view", out var view))
            return Task.FromResult(DreamValue.Null);

        return state.Call(view, null, connection.Mob);
    }

    /// <summary>
    /// The names of what the player can pick from a list
    /// </summary>
    /// <param name="filter">Only names with this in them</param>
    /// <param name="hasMore">Whether there are more names than <see cref="VerbChoicesEvent.MaxNames"/></param>
    /// <param name="choices">What the names stand for, see <see cref="OfferedChoices"/></param>
    private string[] GetNames(DreamConnection connection, DreamValue list, DreamValueType types, string filter, out bool hasMore, out Dictionary<string, WeakReference<DreamObjectAtom>?> choices) {
        var names = new List<string>();

        choices = new(StringComparer.OrdinalIgnoreCase);
        hasMore = false;
        foreach (var (name, value) in EnumerateNames(connection, list, types)) {
            if (!name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;

            if (names.Count == VerbChoicesEvent.MaxNames) {
                hasMore = true;
                break;
            }

            names.Add(name);
            choices.Add(name, value.TryGetValueAsDreamObject<DreamObjectAtom>(out var atom) ? new(atom) : null);
        }

        return names.ToArray();
    }

    private bool TryFindByName(DreamConnection connection, DreamValue list, DreamValueType types, string toFind, out DreamValue found) {
        found = DreamValue.Null;

        foreach (var (name, value) in EnumerateNames(connection, list, types)) {
            if (name.Equals(toFind, StringComparison.OrdinalIgnoreCase)) {
                found = value;
                return true;
            }

            // Spaces can be typed as dashes
            if (found.IsNull && name.Length == toFind.Length && name.Replace(' ', '-').Equals(toFind, StringComparison.OrdinalIgnoreCase))
                found = value;
        }

        return !found.IsNull;
    }

    /// <summary>
    /// Everything in a list that the player can pick, with its name. That's what is of the right type and what they can see.
    /// Of things with the same name there's only the first, as in BYOND.
    /// </summary>
    private IEnumerable<(string Name, DreamValue Value)> EnumerateNames(DreamConnection connection, DreamValue list, DreamValueType types) {
        var hasAtomTypes = (types & DreamValueType.AllAtomTypes) != 0;
        var seeInvisible = connection.Mob?.SeeInvisible ?? 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Most of the world looks the same as something before it, and this is a lot faster than comparing names
        var appearances = new HashSet<ImmutableAppearance>(ReferenceEqualityComparer.Instance);
        ImmutableAppearance? lastAppearance = null;

        foreach (var value in EnumerateList(list, types)) {
            string name;

            if (value.TryGetValueAsDreamObject<DreamObjectAtom>(out var atom)) {
                if (!IsOfAtomType(atom, types))
                    continue;
                if (!_atomManager.TryGetAppearance(atom, out var appearance) || ReferenceEquals(appearance, lastAppearance))
                    continue;

                lastAppearance = appearance;
                if (!appearances.Add(appearance) || appearance.Invisibility > seeInvisible)
                    continue;

                name = appearance.Name;
            } else if (!hasAtomTypes && !value.IsNull) {
                name = value.StringifyWithoutArticle();
            } else {
                continue;
            }

            name = StringFormatDecoder.RemoveFormatting(name);
            if (name.Length != 0 && names.Add(name))
                yield return (name, value);
        }
    }

    /// <summary>
    /// Whether an atom is one of the types that an argument takes. Any is, if it doesn't name a type of atom.
    /// </summary>
    private static bool IsOfAtomType(DreamObjectAtom atom, DreamValueType types) {
        var atomTypes = types & DreamValueType.AllAtomTypes;

        return atomTypes == 0 || (atomTypes & GetAtomType(atom)) != 0;
    }

    private static DreamValueType GetAtomType(DreamObjectAtom atom) {
        return atom switch {
            DreamObjectMob => DreamValueType.Mob,
            DreamObjectMovable => DreamValueType.Obj,
            DreamObjectTurf => DreamValueType.Turf,
            _ => DreamValueType.Area
        };
    }

    private IEnumerable<DreamValue> EnumerateList(DreamValue list, DreamValueType types) {
        if (IsWorld(list)) {
            var type = (types & DreamValueType.AllAtomTypes) switch {
                DreamValueType.Mob => _objectTree.Mob,
                DreamValueType.Obj => _objectTree.Obj,
                DreamValueType.Turf => _objectTree.Turf,
                DreamValueType.Area => _objectTree.Area,
                _ => null // EnumerateNames() leaves out the other types
            };

            foreach (var atom in _atomManager.EnumerateAtoms(type))
                yield return new(atom);
            yield break;
        }

        if (list.TryGetValueAsDreamObject<DreamObjectAtom>(out var container)) { // "in usr" is everything in its contents
            using var contents = container.GetVariable("contents");

            foreach (var value in EnumerateList(contents, types))
                yield return value;
        } else if (list.TryGetValueAsDreamList(out var values)) {
            foreach (var value in values.Enumerate())
                yield return value;
        }
    }

    private bool Contains(DreamValue list, DreamValue value) {
        if (IsWorld(list))
            return true;

        foreach (var element in EnumerateList(list, DreamValueType.Anything)) {
            if (element.Equals(value))
                return true;
        }

        return false;
    }

    private static bool IsWorld(DreamValue list) {
        return list.TryGetValueAsDreamObject(out var dreamObject) && dreamObject is DreamObjectWorld or WorldContentsList;
    }
}
