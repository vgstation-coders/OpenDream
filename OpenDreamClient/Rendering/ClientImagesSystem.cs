using System.Diagnostics.CodeAnalysis;
using OpenDreamShared.Rendering;

namespace OpenDreamClient.Rendering;

internal sealed partial class ClientImagesSystem : SharedClientImagesSystem {
    private readonly Dictionary<Vector3, List<NetEntity>> _turfClientImages = new();
    private readonly Dictionary<NetEntity, List<NetEntity>> _amClientImages = new(); // The client may not have been sent the entity yet
    private readonly Dictionary<EntityUid, List<NetEntity>> _shownAmClientImages = new(); // The same lists, for the entities it has this frame

    public override void Initialize() {
        SubscribeNetworkEvent<AddClientImageEvent>(AddClientImage);
        SubscribeNetworkEvent<RemoveClientImageEvent>(RemoveClientImage);
    }

    public override void Shutdown() {
        ClearClientImages();
    }

    /// <summary>
    /// Forgets every image, as when a replay switches to another player's
    /// </summary>
    public void ClearClientImages() {
        _turfClientImages.Clear();
        _amClientImages.Clear();
        _shownAmClientImages.Clear();
    }

    /// <summary>
    /// Finds the entities that images are on. Drawing asks for the images of everything it draws,
    /// and looking up each one's NetEntity then would take far longer.
    /// </summary>
    public override void FrameUpdate(float frameTime) {
        _shownAmClientImages.Clear();
        foreach (var (attachedTo, images) in _amClientImages) {
            if (TryGetEntity(attachedTo, out var entity))
                _shownAmClientImages[entity.Value] = images;
        }
    }

    public bool TryGetClientImages(EntityUid entity, Vector3? tileCoords, [NotNullWhen(true)] out List<NetEntity>? result) {
        if(entity == EntityUid.Invalid && tileCoords is not null) {
            if (!_turfClientImages.TryGetValue(tileCoords.Value, out result))
                return false;
        } else {
            if (!_shownAmClientImages.TryGetValue(entity, out result))
                return false;
        }

        return result.Count > 0;
    }

    public void AddClientImage(AddClientImageEvent e) {
        if (e.AttachedEntity == NetEntity.Invalid) {
            if (!_turfClientImages.TryGetValue(e.TurfCoords, out var iconList))
                iconList = new List<NetEntity>();
            iconList.Add(e.ImageEntity);
            _turfClientImages[e.TurfCoords] = iconList;
        } else {
            if (!_amClientImages.TryGetValue(e.AttachedEntity, out var iconList))
                iconList = new List<NetEntity>();
            iconList.Add(e.ImageEntity);
            _amClientImages[e.AttachedEntity] = iconList;
        }
    }

    public void RemoveClientImage(RemoveClientImageEvent e) {
        if (e.AttachedEntity == NetEntity.Invalid) {
            if (!_turfClientImages.TryGetValue(e.TurfCoords, out var iconList))
                return;
            iconList.Remove(e.ImageEntity);
            if (iconList.Count == 0)
                _turfClientImages.Remove(e.TurfCoords);
        } else {
            if (!_amClientImages.TryGetValue(e.AttachedEntity, out var iconList))
                return;
            iconList.Remove(e.ImageEntity);
            if (iconList.Count == 0)
                _amClientImages.Remove(e.AttachedEntity);
        }
    }
}
