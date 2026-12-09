using DMCompiler.Bytecode;
using JetBrains.Annotations;
using OpenDreamRuntime.Procs;

namespace OpenDreamRuntime.Objects.Types;

/// <summary>
/// A pointer made with the &amp; operator, such as <c>&amp;obj.var</c>, <c>&amp;L[i]</c> or <c>&amp;local</c>.
/// Reading or writing it with the * operator reads or writes the var it points at.
/// </summary>
/// <remarks>
/// Like in BYOND, a pointer holds a reference to the object or list it points into,
/// every &amp; makes a new pointer, and a pointer to a proc's var reads as null once that proc has returned.
/// </remarks>
public sealed class DreamObjectPointer(DreamObjectDefinition objectDefinition) : DreamObject(objectDefinition) {
    private enum TargetType : byte {
        None,
        Field,
        Global,
        ProcVar,
        ListIndex
    }

    public override bool ShouldCallNew => false;

    private TargetType _targetType;

    /// <summary>Field: the object holding the var. ListIndex: what is being indexed.</summary>
    private DreamValue _owner;

    /// <summary>ListIndex: the index</summary>
    private DreamValue _index;

    /// <summary>Field: the var's name. ProcVar: the argument or local's name, for display.</summary>
    private string _name = string.Empty;

    /// <summary>Global: the global's id. ProcVar: the argument or local's slot in the proc.</summary>
    private int _id;

    private DMProcState? _procState;
    private int _procStateId;

    public void PointToField(DreamObject owner, string field) {
        owner.IncRef();
        _owner = new DreamValue(owner);
        _name = field;
        _targetType = TargetType.Field;
    }

    public void PointToGlobal(int globalId) {
        _id = globalId;
        _targetType = TargetType.Global;
    }

    public void PointToProcVar(DMProcState procState, int slot, string name) {
        _procState = procState;
        _procStateId = procState.Id;
        _id = slot;
        _name = name;
        _targetType = TargetType.ProcVar;
    }

    public void PointToListIndex(DreamValue indexing, DreamValue index) {
        indexing.IncRef();
        index.IncRef();
        _owner = indexing;
        _index = index;
        _targetType = TargetType.ListIndex;
    }

    /// <summary>Whether the proc a ProcVar pointer points into is still running. Proc states get reused.</summary>
    private bool ProcVarIsLive => _procState is { Proc: not null } && _procState.Id == _procStateId;

    [MustDisposeResource]
    public DreamValue Read(DMProcState state) {
        switch (_targetType) {
            case TargetType.Field: {
                var owner = GetFieldOwner("read");
                if (!owner.TryGetVariable(_name, out var value))
                    throw new DMException($"Type {owner.ObjectDefinition.Type} has no field called \"{_name}\"");

                return value;
            }
            case TargetType.Global: {
                var value = DreamManager.Globals[_id];

                value.IncRef();
                return value;
            }
            case TargetType.ProcVar:
                return ProcVarIsLive ? _procState!.GetVarSlot(_id) : DreamValue.Null;
            case TargetType.ListIndex:
                return state.GetIndex(_owner, _index, state);
            default:
                throw new DMException("bad pointer");
        }
    }

    public void Write(DMProcState state, DreamValue value) {
        switch (_targetType) {
            case TargetType.Field:
                GetFieldOwner("modify").SetVariable(_name, value);
                break;
            case TargetType.Global:
                DreamManager.SetGlobal(_id, value);
                break;
            case TargetType.ProcVar:
                if (ProcVarIsLive)
                    _procState!.SetVarSlot(_id, value);
                break;
            case TargetType.ListIndex:
                if (_owner.TryGetValueAsIDreamList(out var list)) {
                    list.Set(_index, value);
                } else if (_owner.TryGetValueAsDreamObject(out var indexed) && indexed != null) {
                    indexed.OperatorIndexAssign(_index, state, value);
                } else {
                    throw new DMException($"Cannot assign to index {_index} of {_owner}");
                }

                break;
            default:
                throw new DMException("bad pointer");
        }
    }

    private DreamObject GetFieldOwner(string action) {
        // A deleted object reads as null, as it would through the var that held it
        if (!_owner.TryGetValueAsDreamObject(out var owner) || owner == null)
            throw new DMException($"Cannot {action} null.{_name}");

        return owner;
    }

    public override string GetDisplayName(StringFormatEncoder.FormatSuffix? article = null, ProcState? state = null) {
        switch (_targetType) {
            case TargetType.Field: {
                if (!_owner.TryGetValueAsDreamObject(out var owner) || owner == null)
                    return $"&null.{_name}";

                return $"&{owner.GetDisplayName()} ({owner.ObjectDefinition.Type}).{_name}";
            }
            case TargetType.Global:
                return $"&global[{_id}]";
            case TargetType.ProcVar:
                return $"&{_name}";
            case TargetType.ListIndex:
                return $"&{_owner}[{_index}]";
            default:
                return string.Empty;
        }
    }

    protected override void HandleDeletion() {
        _owner.DecRef();
        _owner = DreamValue.Null;
        _index.DecRef();
        _index = DreamValue.Null;
        _procState = null;
        _targetType = TargetType.None;

        base.HandleDeletion();
    }
}
