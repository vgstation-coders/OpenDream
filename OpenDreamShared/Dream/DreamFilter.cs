using Robust.Shared.Serialization;
using Robust.Shared.ViewVariables;
using System;
using System.Collections.Generic;
using System.Numerics;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager.Attributes;

namespace OpenDreamShared.Dream;

/// <summary>
/// An object describing type and vars so the client doesn't have to make a ShaderInstance for shaders with the same params
/// </summary>
[Serializable, NetSerializable, ImplicitDataDefinitionForInheritors]
public partial record DreamFilter {
    [ViewVariables(VVAccess.ReadOnly), DataField("type")]
    public string FilterType;

    [ViewVariables(VVAccess.ReadOnly), DataField("name")]
    public string? FilterName;

    private static readonly Dictionary<string, Type> FilterTypes = new() {
        ["alpha"] = typeof(DreamFilterAlpha),
        ["angular_blur"] = typeof(DreamFilterAngularBlur),
        ["bloom"] = typeof(DreamFilterBloom),
        ["blur"] = typeof(DreamFilterBlur),
        ["color"] = typeof(DreamFilterColor),
        ["displace"] = typeof(DreamFilterDisplace),
        ["drop_shadow"] = typeof(DreamFilterDropShadow),
        ["layer"] = typeof(DreamFilterLayer),
        ["motion_blur"] = typeof(DreamFilterMotionBlur),
        ["outline"] = typeof(DreamFilterOutline),
        ["radial_blur"] = typeof(DreamFilterRadialBlur),
        ["rays"] = typeof(DreamFilterRays),
        ["ripple"] = typeof(DreamFilterRipple),
        ["wave"] = typeof(DreamFilterWave),
        ["greyscale"] = typeof(DreamFilterGreyscale),
    };

    public static IEnumerable<Type> AllTypes => FilterTypes.Values;

    public static Type? GetType(string filterType) => FilterTypes.GetValueOrDefault(filterType);
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterAlpha : DreamFilter {
    [ViewVariables, DataField("x")] public float X;
    [ViewVariables, DataField("y")] public float Y;
    [ViewVariables, DataField("icon")] public int Icon; // Icon resource ID
    [ViewVariables, DataField("render_source")] public string RenderSource = ""; // String that gets special processing in the render loop
    [ViewVariables, DataField("flags")] public short Flags;
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterAngularBlur : DreamFilter {
    [ViewVariables, DataField("x")] public float X;
    [ViewVariables, DataField("y")] public float Y;
    [ViewVariables, DataField("size")] public float Size = 0.01f;
    [ViewVariables, DataField("offset")] public float Offset; // Unused
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterBloom : DreamFilter {
    [ViewVariables, DataField("threshold")] public Color Threshold;
    [ViewVariables, DataField("size")] public float Size;
    [ViewVariables, DataField("offset")] public float Offset;
    [ViewVariables, DataField("alpha")] public float Alpha; // That of the threshold, see DreamFilterHelpers
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterBlur : DreamFilter {
    [ViewVariables, DataField("size")] public float Size = 1f;
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterColor : DreamFilter {
    [ViewVariables, DataField("color", required: true)] public ColorMatrix Color;
    [ViewVariables, DataField("space")] public float Space; // Default is FILTER_COLOR_RGB = 0
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterDisplace : DreamFilter {
    [ViewVariables, DataField("x")] public float X;
    [ViewVariables, DataField("y")] public float Y;
    [ViewVariables, DataField("size")] public float Size;
    [ViewVariables, DataField("icon")] public int Icon; // Icon resource ID
    [ViewVariables, DataField("render_source")] public string RenderSource = ""; // String that will require special processing
    [ViewVariables, DataField("flags")] public float Flags;
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterDropShadow : DreamFilter {
    [ViewVariables, DataField("x")] public float X = 1f;
    [ViewVariables, DataField("y")] public float Y = -1f;
    [ViewVariables, DataField("size")] public float Size; // Less than 0 is an inset shadow
    [ViewVariables, DataField("offset")] public float Offset;
    [ViewVariables, DataField("color")] public Color Color = Color.Black.WithAlpha(128);
    [ViewVariables, DataField("alpha")] public float Alpha = 128f; // That of the color, see DreamFilterHelpers
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterLayer : DreamFilter {
    [ViewVariables, DataField("x")] public float X;
    [ViewVariables, DataField("y")] public float Y;
    [ViewVariables, DataField("icon")] public int Icon; // Icon resource ID
    [ViewVariables, DataField("render_source")] public string RenderSource = ""; // String that will require special processing
    [ViewVariables, DataField("flags")] public float Flags; // 0 is the same as FILTER_OVERLAY
    [ViewVariables, DataField("color")] public ColorMatrix Color = ColorMatrix.Identity;
    [ViewVariables, DataField("transform")] public Matrix3x2 Transform = Matrix3x2.Identity;
    [ViewVariables, DataField("blend_mode")] public float BlendMode;
    [ViewVariables, DataField("alpha")] public float Alpha = 1f; // Up to 1, not 255
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterMotionBlur : DreamFilter {
    [ViewVariables, DataField("x")] public float X;
    [ViewVariables, DataField("y")] public float Y;
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterOutline : DreamFilter {
    [ViewVariables, DataField("size")] public float Size = 1f;
    [ViewVariables, DataField("color")] public Color Color = Color.Black;
    [ViewVariables, DataField("flags")] public float Flags;
    [ViewVariables, DataField("alpha")] public float Alpha = 255f; // That of the color, see DreamFilterHelpers
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterRadialBlur : DreamFilter {
    [ViewVariables, DataField("x")] public float X;
    [ViewVariables, DataField("y")] public float Y;
    [ViewVariables, DataField("size")] public float Size = 1f;
    [ViewVariables, DataField("offset")] public float Offset; // Unused
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterRays : DreamFilter {
    [ViewVariables, DataField("x")] public float X;
    [ViewVariables, DataField("y")] public float Y;
    [ViewVariables, DataField("size")] public float Size = 16f; // Defaults to half tile width
    [ViewVariables, DataField("color")] public Color Color = Color.White;
    [ViewVariables, DataField("offset")] public float Offset;
    [ViewVariables, DataField("density")] public float Density = 20f;
    [ViewVariables, DataField("threshold")] public float Threshold = 0.5f;
    [ViewVariables, DataField("factor")] public float Factor = 0.5f;
    [ViewVariables, DataField("flags")] public float Flags = 3f; // Defaults to FILTER_OVERLAY | FILTER_UNDERLAY
    [ViewVariables, DataField("alpha")] public float Alpha = 1f; // Unused
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterRipple : DreamFilter {
    [ViewVariables, DataField("x")] public float X;
    [ViewVariables, DataField("y")] public float Y;
    [ViewVariables, DataField("size")] public float Size = 1f;
    [ViewVariables, DataField("repeat")] public float Repeat = 2f;
    [ViewVariables, DataField("radius")] public float Radius;
    [ViewVariables, DataField("falloff")] public float Falloff = 1f;
    [ViewVariables, DataField("flags")] public float Flags;
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterWave : DreamFilter {
    [ViewVariables, DataField("x")] public float X;
    [ViewVariables, DataField("y")] public float Y;
    [ViewVariables, DataField("size")] public float Size = 1f;
    [ViewVariables, DataField("offset")] public float Offset;
    [ViewVariables, DataField("flags")] public float Flags;
}

[Serializable, NetSerializable]
public sealed partial record DreamFilterGreyscale : DreamFilter;
