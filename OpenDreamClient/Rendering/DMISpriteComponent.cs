using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Shared.Timing;

namespace OpenDreamClient.Rendering;

[RegisterComponent]
internal sealed partial class DMISpriteComponent : SharedDMISpriteComponent {
    [ViewVariables] public DreamIcon Icon { get; set; }
    [ViewVariables] public ScreenLocation? ScreenLocation { get; set; }

    /// <summary>The server tick of this atom's last glided move, for automatic gliding (see <see cref="AtomGlideSystem"/>)</summary>
    [ViewVariables] public GameTick LastMoveTick { get; set; }

    /// <summary>The glide speed used while glide_size is 0, in pixels per server tick</summary>
    [ViewVariables] public float AutoGlideSize { get; set; } = AtomGlideSystem.MinAutoGlideSize;
}
