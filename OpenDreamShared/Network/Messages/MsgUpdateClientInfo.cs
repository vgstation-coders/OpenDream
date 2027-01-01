using Lidgren.Network;
using OpenDreamShared.Dream;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace OpenDreamShared.Network.Messages;

/// <summary>
/// A NetMessage intended for information the client needs, is small, and infrequently changes
/// </summary>
public sealed class MsgUpdateClientInfo : NetMessage {
    public override MsgGroups MsgGroup => MsgGroups.EntityEvent;

    public int IconSize;
    public ViewRange View;
    public int CursorResource;

    public bool ShowPopupMenus;

    /// <summary>world.name, which the main window has as its title</summary>
    public string WorldName = string.Empty;

    /// <summary>world.hub, which tells the player's macros for this game from those for others. Empty if it has none.</summary>
    public string Hub = string.Empty;

    /// <summary>Whether client.control_freak lets the player use macros of their own</summary>
    public bool AllowsPlayerMacros = true;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer) {
        IconSize = buffer.ReadInt32();
        View = new(buffer.ReadInt32(), buffer.ReadInt32());
        ShowPopupMenus = buffer.ReadBoolean();
        CursorResource = buffer.ReadInt32();
        WorldName = buffer.ReadString();
        Hub = buffer.ReadString();
        AllowsPlayerMacros = buffer.ReadBoolean();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer) {
        buffer.Write(IconSize);
        buffer.Write(View.Width);
        buffer.Write(View.Height);
        buffer.Write(ShowPopupMenus);
        buffer.Write(CursorResource);
        buffer.Write(WorldName);
        buffer.Write(Hub);
        buffer.Write(AllowsPlayerMacros);
    }
}
