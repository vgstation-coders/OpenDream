using System.Buffers;
using OpenDreamRuntime.Rendering;

namespace OpenDreamRuntime.Objects.Types;

// client.screen list
public sealed class ClientScreenList(DreamObjectTree objectTree, ServerScreenOverlaySystem? screenOverlaySystem, DreamConnection connection)
    : DreamEagerList(objectTree.List.ObjectDefinition, 0) {
    protected override void HandleDeletion() {
        Cut();
        base.HandleDeletion();
    }

    public override DreamValue GetElement(DreamValue key) {
        if (!key.TryGetValueAsInteger(out var screenIndex) || screenIndex < 1 || screenIndex > Elements.Count)
            throw new DMException($"Invalid index into screen list: {key}");

        var value = Elements[screenIndex - 1];
        value.IncRef();
        return value;
    }

    public override void Set(DreamValue key, DreamValue value, bool allowGrowth = false) {
        throw new DMException("Cannot write to an index of a screen list");
    }

    public override void Add(DreamValue value) {
        if (!value.TryGetValueAsDreamObject<DreamObjectMovable>(out var movable) || movable.Deleted)
            return;

        // What's already in the list stays where it is, as in BYOND. Most things aren't in any, so there's nothing to search.
        if (movable.ScreenCount > 0 && FindLastElementIndex(value) != -1)
            return;

        movable.ScreenCount++;
        screenOverlaySystem?.AddScreenObject(connection, movable);
        Elements.Add(value);
        value.IncRef();
    }

    public override void Remove(DreamValue value) {
        if (!value.TryGetValueAsDreamObject<DreamObjectMovable>(out var movable))
            return;

        var index = movable.ScreenCount > 0 ? FindLastElementIndex(value) : -1;
        if (index == -1)
            return;

        movable.ScreenCount--;
        screenOverlaySystem?.RemoveScreenObject(connection, movable);
        Elements.RemoveAt(index);
        value.DecRef();
    }

    public override void Insert(int index, DreamValue value) {
        Add(value); // BYOND puts it at the end whatever the index is
    }

    public override void Cut(int start = 1, int end = 0) {
        if (start == 0) start = 1;
        if (end == 0 || end > Elements.Count + 1) end = Elements.Count + 1;
        if (end <= start)
            return;

        var count = end - start;
        var removed = ArrayPool<DreamValue>.Shared.Rent(count);
        Elements.CopyTo(start - 1, removed, 0, count);
        Elements.RemoveRange(start - 1, count);

        for (int i = 0; i < count; i++) {
            if (removed[i].TryGetValueAsDreamObject<DreamObjectMovable>(out var movable)) {
                movable.ScreenCount--;
                screenOverlaySystem?.RemoveScreenObject(connection, movable);
            }
        }

        ReleaseRented(removed, count); // Once they are out of the list, as in DreamList.Cut()
    }
}
