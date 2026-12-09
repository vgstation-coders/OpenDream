using Robust.Shared.Input;

namespace OpenDreamClient.Interface;

[KeyFunctions]
public static class OpenDreamKeyFunctions {
    public static readonly BoundKeyFunction MouseMiddle = "MouseMiddle";

    /// <summary>Turns the 3D view's camera clockwise (opendream.view3d)</summary>
    public static readonly BoundKeyFunction View3DTurnClockwise = "View3DTurnClockwise";

    /// <summary>Turns the 3D view's camera counter-clockwise (opendream.view3d)</summary>
    public static readonly BoundKeyFunction View3DTurnCounterClockwise = "View3DTurnCounterClockwise";
}
