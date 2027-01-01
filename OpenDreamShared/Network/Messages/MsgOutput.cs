using System;
using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace OpenDreamShared.Network.Messages {
    public sealed class MsgOutput : NetMessage {
        public override MsgGroups MsgGroup => MsgGroups.EntityEvent;

        public string? Control;
        /// <summary>Null clears the control</summary>
        public string? Value = String.Empty;

        public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer) {
            Value = buffer.ReadBoolean() ? buffer.ReadString() : null;
            Control = buffer.ReadString();
            if (Control == string.Empty)
                Control = null;
        }

        public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer) {
            buffer.Write(Value != null);
            if (Value != null)
                buffer.Write(Value);
            buffer.Write(Control ?? string.Empty);
        }
    }
}
