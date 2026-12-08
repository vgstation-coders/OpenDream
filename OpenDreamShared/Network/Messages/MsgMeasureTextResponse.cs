using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace OpenDreamShared.Network.Messages;

/// <summary>
/// The size in pixels of the maptext a <see cref="MsgMeasureText"/> asked about
/// </summary>
public sealed class MsgMeasureTextResponse : NetMessage {
    public override MsgGroups MsgGroup => MsgGroups.EntityEvent;

    public int PromptId;
    public int Width, Height;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer) {
        PromptId = buffer.ReadVariableInt32();
        Width = buffer.ReadVariableInt32();
        Height = buffer.ReadVariableInt32();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer) {
        buffer.WriteVariableInt32(PromptId);
        buffer.WriteVariableInt32(Width);
        buffer.WriteVariableInt32(Height);
    }
}
