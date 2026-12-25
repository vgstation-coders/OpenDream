using OpenDreamRuntime.Procs.Native;
using OpenDreamShared.Rendering;

namespace OpenDreamRuntime.Objects.Types;

public sealed class DreamObjectMob : DreamObjectMovable {
    public DreamConnection? Connection;

    /// <summary>
    /// The key of the player this belongs to, who gets it when they join. Only one mob can have a player's key, in any
    /// spelling: giving it to this one takes it from the one that had it.
    /// </summary>
    public string? Key {
        get;
        set {
            var ckey = value != null ? DreamProcNativeHelpers.Ckey(value) : null;
            if (ckey != Ckey) {
                if (Ckey != null)
                    DreamManager.MobsByCkey.Remove(Ckey);

                if (ckey != null) {
                    if (DreamManager.MobsByCkey.TryGetValue(ckey, out var previous))
                        previous.Key = null;

                    DreamManager.MobsByCkey.Add(ckey, this);
                }
            }

            Ckey = ckey;
            field = value;
        }
    }

    public string? Ckey { get; private set; }

    /// <summary>
    /// Whether this is being deleted and has let go of its player. Its vars are released after that, and a Del() that
    /// this runs can still see it: BYOND has null there, so giving it a player or a key does nothing.
    /// </summary>
    public bool ReleasedPlayer { get; private set; }

    // DM specific behavior, do not garbage collect mobs that have a key.
    public override bool ShouldGarbageCollect => string.IsNullOrEmpty(Key);

    public int SeeInvisible {
        get => _sightComponent.SeeInvisibility;
        private set {
            _sightComponent.SeeInvisibility = (sbyte)value;
            EntityManager.Dirty(Entity, _sightComponent);
        }
    }

    public SightFlags Sight {
        get => _sightComponent.Sight;
        private set {
            _sightComponent.Sight = value;
            EntityManager.Dirty(Entity, _sightComponent);
        }
    }

    public int SeeInDark {
        get => _sightComponent.SeeInDark;
        private set {
            if (_sightComponent.SeeInDark == value)
                return;

            _sightComponent.SeeInDark = value;
            EntityManager.Dirty(Entity, _sightComponent);
        }
    }

    private readonly DreamMobSightComponent _sightComponent;

    public DreamObjectMob(DreamObjectDefinition objectDefinition) : base(objectDefinition) {
        _sightComponent = EntityManager.AddComponent<DreamMobSightComponent>(Entity);

        objectDefinition.Variables["see_invisible"].TryGetValueAsInteger(out var seeVis);
        objectDefinition.Variables["sight"].TryGetValueAsInteger(out var sight);
        objectDefinition.TryGetVariable("see_in_dark", out var seeInDark);

        SeeInvisible = seeVis;
        Sight = (SightFlags)sight;
        _sightComponent.SeeInDark = AtomManager.GetLuminosityValue(seeInDark);

        // A key from the type or the map doesn't take a player who's here out of their mob
        if (objectDefinition.Variables["key"].TryGetValueAsString(out var key) && key != "" && FindPlayer(key) == null)
            Key = key;
    }

    protected override void HandleDeletion() {
        DeleteContents(); // The Del() of these can give the player a new mob too
        Connection?.HandleMobDeletion();
        Key = null;
        ReleasedPlayer = true;

        base.HandleDeletion();
    }

    protected override bool TryGetVar(string varName, out DreamValue value) {
        switch (varName) {
            case "group": // A list of its own, made when first read: it can't be assigned, only added to
                if (base.TryGetVar(varName, out value) && !value.IsNull)
                    return true;

                var group = ObjectTree.CreateList();
                value = new(group);
                SetVariableValue(varName, value);
                return true;
            case "client":
                Connection?.Client?.IncRef();
                value = new(Connection?.Client);
                return true;
            case "key":
                value = (Key != null) ? new(Key) : DreamValue.Null;
                return true;
            case "ckey":
                value = (Ckey != null) ? new(Ckey) : DreamValue.Null;
                return true;
            case "see_invisible":
                value = new(SeeInvisible);
                return true;
            case "sight":
                value = new((int)Sight);
                return true;
            case "see_in_dark":
                value = new(SeeInDark);
                return true;
            default:
                return base.TryGetVar(varName, out value);
        }
    }

    protected override void SetVar(string varName, DreamValue value) {
        switch (varName) {
            case "group":
                throw new DMException("Cannot write to mob.group.");
            case "client":
                // An invalid client or a null does nothing here
                if (value.TryGetValueAsDreamObject<DreamObjectClient>(out var newClient)) {
                    newClient.Connection.Mob = this;
                }

                break;
            // "key" uses ckey comparison when *assigning* according to docs so... Just make them use same code path
            // RobustToolbox auth allows usernames in form of a-z0-9_ so there can be a collision between User1 and User_1
            case "key":
            case "ckey":
                value.TryGetValueAsString(out var key);
                AssignKey(key != "" ? key : null);
                break;
            case "see_invisible":
                value.TryGetValueAsInteger(out int seeVis);

                SeeInvisible = seeVis;
                break;
            case "sight":
                value.TryGetValueAsInteger(out int sight);

                Sight = (SightFlags)sight;
                break;
            case "see_in_dark":
                // Same scale as luminosity: whole numbers, fractions truncated
                SeeInDark = AtomManager.GetLuminosityValue(value);
                break;
            default:
                base.SetVar(varName, value);
                break;
        }
    }

    /// <summary>
    /// Sets mob.key as BYOND does. A player with this key who's here moves into the mob. One who isn't gets it, and its
    /// Login(), when they come back: the mob that had the key loses it without a Logout().
    /// </summary>
    private void AssignKey(string? key) {
        if (ReleasedPlayer)
            return;

        if (key != null && FindPlayer(key) is { } player) {
            player.Mob = this;
            return;
        }

        // BYOND ignores its own key in another spelling
        if (key != null && DreamProcNativeHelpers.Ckey(key) == Ckey)
            return;

        Key = key;
        Connection?.HandleMobKeyChange();
    }

    private DreamConnection? FindPlayer(string key) {
        var ckey = DreamProcNativeHelpers.Ckey(key);
        foreach (var connection in DreamManager.Connections) {
            if (connection.Session != null && DreamProcNativeHelpers.Ckey(connection.Key) == ckey)
                return connection;
        }

        return null;
    }

    public override void OperatorOutput(DreamValue b) {
        Connection?.OutputDreamValue(b);
    }
}
