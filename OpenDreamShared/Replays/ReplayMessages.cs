using System;
using System.Numerics;
using OpenDreamShared.Network.Messages;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace OpenDreamShared.Replays;

// What a server recording of a round holds beyond RobustToolbox's own game states and broadcast events.
// Things sent to one player's connection (chat, sounds, screen objects, images) aren't recorded by RobustToolbox,
// so the server records them as these messages, with who they went to.

/// <summary>
/// Where OpenDream keeps its own files inside a replay, and the keys it adds to the replay's metadata
/// </summary>
public static class OpenDreamReplay {
    /// <summary>
    /// The folder of OpenDream's files, inside the replay's <c>_replay</c> folder
    /// </summary>
    public static readonly ResPath Folder = new("opendream");

    /// <summary>
    /// Lists every resource in the replay: its ID, which pack holds it, where in the pack, and how long it is
    /// </summary>
    public static readonly ResPath ResourceIndexFile = Folder / "rsc_index.dat";

    /// <summary>
    /// The resources (icons and sounds) the recording used, packed together, see <see cref="ResourceIndexFile"/>
    /// </summary>
    public static ResPath ResourcePackFile(int pack) => Folder / $"rsc_{pack}.dat";

    /// <summary>
    /// Metadata key: the name of the world that was recorded, as it was when recording started and (in the final
    /// metadata) when it stopped
    /// </summary>
    public const string MetaKeyWorldName = "opendreamWorld";

    /// <summary>
    /// Final metadata key: how many resources the replay holds
    /// </summary>
    public const string MetaKeyResourceCount = "opendreamResources";
}

/// <summary>
/// Among a replay's initial messages: the world's defaults, which a free camera uses
/// </summary>
[Serializable, NetSerializable]
public sealed class ReplayWorldInfoMessage {
    public string WorldName = string.Empty;
    public int IconSize;
    public int ViewWidth;
    public int ViewHeight;
}

/// <summary>
/// Something that was sent to some players' connections only
/// </summary>
[Serializable, NetSerializable]
public abstract class ReplayPlayerMessage {
    /// <summary>
    /// The players it was sent to. A message sent to several players in the same tick is recorded once.
    /// </summary>
    public NetUserId[] Recipients = [];
}

/// <summary>
/// Text output, as <c>MsgOutput</c> carries it
/// </summary>
[Serializable, NetSerializable]
public sealed class ReplayOutputMessage : ReplayPlayerMessage {
    public string Value = string.Empty;

    /// <summary>
    /// The control it was sent to, and the browser function after a colon, or null for the default output
    /// </summary>
    public string? Control;
}

/// <summary>
/// A sound played or stopped, as <c>MsgSound</c> carries it
/// </summary>
[Serializable, NetSerializable]
public sealed class ReplaySoundMessage : ReplayPlayerMessage {
    /// <summary>
    /// The sound's resource, or null if this stops the channel
    /// </summary>
    public int? ResourceId;

    /// <summary>
    /// <c>MsgSound.FormatType</c>, if the sound has a file
    /// </summary>
    public byte? Format;

    public ushort Channel;
    public ushort Volume;
    public float Offset;
    public float Length;
    public byte Repeat;
    public string File = string.Empty;

    /// <summary>
    /// Where a 3D sound comes from, or null for music and interface sounds
    /// </summary>
    public ReplaySoundPosition? Position;
}

/// <summary>
/// <c>MsgSound</c>'s <see cref="SoundPosition"/>, in a form the replay can store
/// </summary>
[Serializable, NetSerializable]
public sealed class ReplaySoundPosition {
    public Vector3 Offset;
    public float Falloff;
    public NetEntity? AtomEntity;
    public bool AtomIsTurf;
    public int TurfX, TurfY, TurfZ;
    public Vector3 TransformX, TransformY, TransformOffset;

    public ReplaySoundPosition() { }

    public ReplaySoundPosition(SoundPosition position) {
        Offset = position.Offset;
        Falloff = position.Falloff;
        AtomEntity = position.AtomEntity;
        if (position.AtomTurf is { } turf) {
            AtomIsTurf = true;
            (TurfX, TurfY, TurfZ) = turf;
        }

        TransformX = position.TransformX;
        TransformY = position.TransformY;
        TransformOffset = position.TransformOffset;
    }

    public SoundPosition ToSoundPosition() {
        return new SoundPosition {
            Offset = Offset,
            Falloff = Falloff,
            AtomEntity = AtomEntity,
            AtomTurf = AtomIsTurf ? (TurfX, TurfY, TurfZ) : null,
            TransformX = TransformX,
            TransformY = TransformY,
            TransformOffset = TransformOffset
        };
    }
}

/// <summary>
/// An entity event sent to one player: a screen object or an image added or removed
/// </summary>
[Serializable, NetSerializable]
public sealed class ReplayClientEventMessage {
    public NetUserId User;
    public EntityEventArgs Event = default!;
}

/// <summary>
/// A player's client info, as <c>MsgUpdateClientInfo</c> carries it
/// </summary>
[Serializable, NetSerializable]
public sealed class ReplayClientInfoMessage {
    public NetUserId User;
    public int IconSize;
    public int ViewWidth;
    public int ViewHeight;
    public bool ShowPopupMenus;
    public int CursorResource;
}

/// <summary>
/// A player connected and got a new /client, whose screen and images start empty
/// </summary>
[Serializable, NetSerializable]
public sealed class ReplayClientResetMessage {
    public NetUserId User;
}
