using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace OpenDreamShared.Network.Messages;

/// <summary>
/// Sent server -> client to tell the client to load the interface after connecting, before going in-game.
/// </summary>
public sealed class MsgLoadInterface : NetMessage {
    public override MsgGroups MsgGroup => MsgGroups.Core;

    /// <summary>
    /// The DMF source for the interface. Null if none exists.
    /// </summary>
    public string? InterfaceText;

    /// <summary>
    /// Which skin this is: its path in the game's folder, or empty if the game has none
    /// </summary>
    public string Skin = string.Empty;

    /// <summary>
    /// Every skin the client can ask for with <see cref="MsgRequestSkin"/>, the game's own first.
    /// Games have more than one only if they include more than one .dmf, which isn't BYOND behaviour.
    /// </summary>
    public string[] Skins = [];

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer) {
        bool hasInterface = buffer.ReadBoolean();

        if (hasInterface)
            InterfaceText = buffer.ReadString();

        Skin = buffer.ReadString();
        Skins = new string[buffer.ReadVariableInt32()];
        for (var i = 0; i < Skins.Length; i++)
            Skins[i] = buffer.ReadString();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer) {
        buffer.Write(InterfaceText != null);

        if (InterfaceText != null)
            buffer.Write(InterfaceText);

        buffer.Write(Skin);
        buffer.WriteVariableInt32(Skins.Length);
        foreach (var skin in Skins)
            buffer.Write(skin);
    }
}
