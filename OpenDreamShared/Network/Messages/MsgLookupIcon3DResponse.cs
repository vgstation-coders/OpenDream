using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace OpenDreamShared.Network.Messages;

/// <summary>
/// The answer to <see cref="MsgLookupIcon3D"/>
/// </summary>
public sealed class MsgLookupIcon3DResponse : NetMessage {
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.ReliableUnordered;

    /// <summary>The icon's resource ID</summary>
    public int ResourceId;

    /// <summary>The resource ID of its 3D textures, or 0 if it has none</summary>
    public int Icon3DId;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer) {
        ResourceId = buffer.ReadInt32();
        Icon3DId = buffer.ReadInt32();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer) {
        buffer.Write(ResourceId);
        buffer.Write(Icon3DId);
    }
}
