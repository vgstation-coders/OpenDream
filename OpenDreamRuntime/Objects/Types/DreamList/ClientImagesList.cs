using System.Buffers;
using OpenDreamRuntime.Rendering;

namespace OpenDreamRuntime.Objects.Types;

// client.images list
public sealed class ClientImagesList(DreamObjectTree objectTree, ServerClientImagesSystem? clientImagesSystem, DreamConnection connection) : DreamEagerList(objectTree.List.ObjectDefinition, 0) {
    protected override void HandleDeletion() {
        Cut();
        base.HandleDeletion();
    }

    public override DreamValue GetElement(DreamValue key) {
        if (!key.TryGetValueAsInteger(out var imageIndex) || imageIndex < 1 || imageIndex > Elements.Count)
            throw new DMException($"Invalid index into client images list: {key}");

        var value = Elements[imageIndex - 1];
        value.IncRef();
        return value;
    }

    public override void Set(DreamValue key, DreamValue value, bool allowGrowth = false) {
        throw new DMException("Cannot write to an index of a client images list");
    }

    // An AI can have thousands of images. The usual search is slow, as it looks at every element to see if it's deleted.
    public override bool ContainsKey(DreamValue value) {
        return FindLastElementIndex(value) != -1;
    }

    public override void Add(DreamValue value) {
        if (!value.TryGetValueAsDreamObject<DreamObjectImage>(out var image) || image.Deleted)
            return;

        // What's already in the list stays where it is, as in BYOND. Most things aren't in any, so there's nothing to search.
        if (image.ClientCount > 0 && ContainsKey(value))
            return;

        image.ClientCount++;
        clientImagesSystem?.AddImageObject(connection, image);
        Elements.Add(value);
        value.IncRef(); // The list keeps the image alive, like any other list
    }

    public override void Remove(DreamValue value) {
        if (!value.TryGetValueAsDreamObject<DreamObjectImage>(out var image))
            return;

        var index = image.ClientCount > 0 ? FindLastElementIndex(value) : -1;
        if (index == -1)
            return;

        image.ClientCount--;
        clientImagesSystem?.RemoveImageObject(connection, image);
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
            if (removed[i].TryGetValueAsDreamObject<DreamObjectImage>(out var image)) {
                image.ClientCount--;
                clientImagesSystem?.RemoveImageObject(connection, image);
            }
        }

        ReleaseRented(removed, count); // Once they are out of the list, as in DreamList.Cut()
    }
}
