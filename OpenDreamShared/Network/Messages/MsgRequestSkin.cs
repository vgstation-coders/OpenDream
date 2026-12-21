using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace OpenDreamShared.Network.Messages;

/// <summary>
/// Sent client -> server, in place of <see cref="MsgAckLoadInterface"/>, when the player picked another of the game's skins
/// for this server. The server sends that one with <see cref="MsgLoadInterface"/>, or the game's own if it has no such skin.
/// </summary>
public sealed class MsgRequestSkin : NetMessage {
    public override MsgGroups MsgGroup => MsgGroups.Core;

    /// <summary>The skin's path, one of <see cref="MsgLoadInterface.Skins"/></summary>
    public string Skin = string.Empty;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer) {
        Skin = buffer.ReadString();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer) {
        buffer.Write(Skin);
    }
}
