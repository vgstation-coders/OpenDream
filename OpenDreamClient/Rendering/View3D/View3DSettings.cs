using OpenDreamShared;
using Robust.Shared.Configuration;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// How the player wants the 3D view: the opendream.view3d cvars that are up to them
/// </summary>
internal sealed class View3DSettings {
    public bool Enabled { get; private set; }

    /// <summary>The heading the camera turns to, in quarter turns clockwise from north. It may be any number.</summary>
    public int Heading { get; private set; }

    public bool Follow { get; private set; }
    public float Tilt { get; private set; }
    public float Distance { get; private set; }
    public float Framing { get; private set; }
    public bool FullResolution { get; private set; }
    public bool Shadows { get; private set; }
    public bool Fog { get; private set; }
    public bool UnderFloor { get; private set; }
    public bool Water { get; private set; }

    /// <param name="cvars">Keeps the settings up to date</param>
    /// <param name="onViewChanged">The camera may see other tiles now</param>
    public View3DSettings(ConfigurationMultiSubscriptionBuilder cvars, Action onViewChanged) {
        cvars.OnValueChanged(OpenDreamCVars.View3D, value => {
            Enabled = value;
            onViewChanged();
        }, true);
        cvars.OnValueChanged(OpenDreamCVars.View3DTilt, value => {
            Tilt = value;
            onViewChanged();
        }, true);
        cvars.OnValueChanged(OpenDreamCVars.View3DDistance, value => {
            Distance = value;
            onViewChanged();
        }, true);
        cvars.OnValueChanged(OpenDreamCVars.View3DFraming, value => {
            Framing = value;
            onViewChanged();
        }, true);
        cvars.OnValueChanged(OpenDreamCVars.View3DHeading, value => Heading = value, true);
        cvars.OnValueChanged(OpenDreamCVars.View3DFollow, value => Follow = value, true);
        cvars.OnValueChanged(OpenDreamCVars.View3DFullResolution, value => FullResolution = value, true);
        cvars.OnValueChanged(OpenDreamCVars.View3DShadows, value => Shadows = value, true);
        cvars.OnValueChanged(OpenDreamCVars.View3DFog, value => Fog = value, true);
        cvars.OnValueChanged(OpenDreamCVars.View3DUnderFloor, value => UnderFloor = value, true);
        cvars.OnValueChanged(OpenDreamCVars.View3DWater, value => Water = value, true);
    }
}
