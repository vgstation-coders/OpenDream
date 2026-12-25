using OpenDreamRuntime.Procs.Native;
using OpenDreamShared.Rendering;

namespace OpenDreamRuntime.Objects.Types;

public sealed class DreamObjectMob : DreamObjectMovable {
    public DreamConnection? Connection;
    public string? Key;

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
    }

    protected override void HandleDeletion() {
        DeleteContents(); // The Del() of these can give the player a new mob too
        Connection?.HandleMobDeletion();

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
                value = (Key != null) ? new(DreamProcNativeHelpers.Ckey(Key)) : DreamValue.Null;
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
                if (!value.TryGetValueAsString(out Key)) { // TODO: Does the key get set to a player's un-canonized username?
                    Connection?.Mob = null;
                    break;
                }

                // BYOND keeps the key as assigned and matches players by ckey.
                // A matching player's own key replaces it when they connect (see DreamConnection.Mob).
                // One who isn't here gets the mob, and its Login(), when they come back.
                var ckey = DreamProcNativeHelpers.Ckey(Key);

                foreach (var connection in DreamManager.Connections) {
                    if (connection.Session != null && DreamProcNativeHelpers.Ckey(connection.Key) == ckey) {
                        connection.Mob = this;
                        break;
                    }
                }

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

    public override void OperatorOutput(DreamValue b) {
        Connection?.OutputDreamValue(b);
    }
}
