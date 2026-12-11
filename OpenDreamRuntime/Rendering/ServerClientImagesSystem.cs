using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Rendering;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Replays;
using Robust.Server.GameStates;

namespace OpenDreamRuntime.Rendering;

public sealed partial class ServerClientImagesSystem : SharedClientImagesSystem {
    [Dependency] private PvsOverrideSystem _pvsOverrideSystem = default!;
    [Dependency] private ServerAppearanceSystem _appearanceSystem = default!;
    [Dependency] private DreamReplayRecorder _replayRecorder = default!;

    public void AddImageObject(DreamConnection connection, DreamObjectImage imageObject) {
        if (connection.Session == null || !TryGetImageTarget(imageObject, out var ent, out var turfCoords))
            return;

        EntityUid imageObjectEntity = imageObject.Entity;
        NetEntity imageObjectNetEntity = GetNetEntity(imageObjectEntity);
        if (imageObjectEntity != EntityUid.Invalid) {
            _pvsOverrideSystem.AddSessionOverride(imageObjectEntity, connection.Session);
            _appearanceSystem.AddOverrideViewer(imageObjectEntity, connection.Session);
        }

        var ev = new AddClientImageEvent(ent, turfCoords, imageObjectNetEntity);
        _replayRecorder.RecordClientEvent(connection.Session, ev);
        RaiseNetworkEvent(ev, connection.Session.Channel);
    }

    public void RemoveImageObject(DreamConnection connection, DreamObjectImage imageObject) {
        if (connection.Session == null || !TryGetImageTarget(imageObject, out var ent, out var turfCoords))
            return;

        EntityUid imageObjectEntity = imageObject.Entity;
        if (imageObjectEntity != EntityUid.Invalid) {
            _pvsOverrideSystem.RemoveSessionOverride(imageObjectEntity, connection.Session);
            _appearanceSystem.RemoveOverrideViewer(imageObjectEntity, connection.Session);
        }
        NetEntity imageObjectNetEntity = GetNetEntity(imageObject.Entity);
        var ev = new RemoveClientImageEvent(ent, turfCoords, imageObjectNetEntity);
        _replayRecorder.RecordClientEvent(connection.Session, ev);
        RaiseNetworkEvent(ev, connection.Session.Channel);
    }

    /// <summary>
    /// The event that adds something in client.images, for a replay recording that starts after it was added
    /// </summary>
    public AddClientImageEvent? MakeAddEvent(DreamValue imageValue) {
        if (!imageValue.TryGetValueAsDreamObject<DreamObjectImage>(out var imageObject) ||
            !TryGetImageTarget(imageObject, out var ent, out var turfCoords))
            return null;

        return new AddClientImageEvent(ent, turfCoords, GetNetEntity(imageObject.Entity));
    }

    /// <summary>
    /// What an image is attached to: a movable's entity, or a turf's coordinates with no entity
    /// </summary>
    private bool TryGetImageTarget(DreamObjectImage imageObject, out NetEntity ent, out Vector3 turfCoords) {
        ent = NetEntity.Invalid;
        turfCoords = Vector3.Zero;
        if (imageObject.GetAttachedLoc() is not { } loc)
            return false;

        EntityUid locEntity = EntityUid.Invalid;
        if (loc is DreamObjectMovable movable)
            locEntity = movable.Entity;
        else if (loc is DreamObjectTurf turf)
            turfCoords = new Vector3(turf.X, turf.Y, turf.Z);

        ent = GetNetEntity(locEntity);
        return true;
    }
}
