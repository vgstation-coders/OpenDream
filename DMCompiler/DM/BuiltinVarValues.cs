using System.Text.RegularExpressions;
using DMCompiler.DM.Expressions;

namespace DMCompiler.DM;

/// <summary>
/// The values BYOND accepts when a type overrides one of its built-in vars, such as an alpha of 0 to 255.
/// Tools/BuiltinVarProbe recorded what BYOND accepts; these rules follow it.
/// </summary>
internal static partial class BuiltinVarValues {
    private enum Kind {
        Null,
        Num,
        Text,
        Resource,
        Path,
        List,
        Matrix, // matrix()
        Filter, // filter()
        Deferred, // A value made at runtime, like new /particles or icon('a.dmi'), which BYOND doesn't check
        Unknown // Anything else, which isn't checked
    }

    private readonly record struct Value(Kind Kind, float Num = 0, string Text = "", DMObject? Type = null, int Count = 0);

    private delegate string? Rule(Value value);

    /// <summary>The types whose built-in vars have their values checked</summary>
    private static readonly HashSet<DreamPath> CheckedTypes = [
        DreamPath.Atom, DreamPath.Area, DreamPath.Turf, DreamPath.Movable, DreamPath.Obj, DreamPath.Mob,
        DreamPath.Image, DreamPath.MutableAppearance, DreamPath.Client, DreamPath.World
    ];

    private static readonly HashSet<string> ColorNames = [
        "black", "silver", "gray", "grey", "white", "transparent", "maroon", "red", "purple", "fuchsia", "magenta",
        "green", "lime", "olive", "gold", "yellow", "navy", "blue", "teal", "aqua", "cyan"
    ];

    /// <summary>The lengths of list BYOND takes as a color matrix</summary>
    private static readonly HashSet<int> ColorMatrixLengths = [1, 3, 4, 5, 9, 10, 11, 12, 16, 17, 18, 19, 20];

    private static readonly Dictionary<string, Rule> Rules = new();

    static BuiltinVarValues() {
        void Add(Rule rule, params string[] names) {
            foreach (var name in names)
                Rules.Add(name, rule);
        }

        Add(Bool, "density", "opacity", "mouse_drop_zone", "override", "see_infrared", "authenticate", "show_map",
            "show_popup_menus", "show_verb_panel", "loop_checks", "sleep_offline", "visibility");
        Add(TextValue, "name", "desc", "suffix", "text", "icon_state", "maptext", "render_source", "render_target",
            "screen_loc", "key", "channel", "command_text", "default_verb_category", "edge_limit", "executor",
            "hub_password", "status");
        Add(NumRange(float.NegativeInfinity, float.PositiveInfinity), "layer", "pixel_x", "pixel_y", "pixel_z",
            "pixel_w", "icon_w", "icon_z", "step_x", "step_y", "cache_lifespan", "version");
        Add(NumRange(float.NegativeInfinity, float.PositiveInfinity, integer: true), "plane", "maptext_x", "maptext_y",
            "bound_x", "bound_y");
        Add(NumRange(1, 65535, integer: true), "maptext_width", "maptext_height", "bound_width", "bound_height");
        Add(NumRange(0, 65535, integer: true), "vis_flags");
        Add(AppearanceFlags, "appearance_flags");
        Add(NumRange(0, float.PositiveInfinity), "dir", "luminosity", "infra_luminosity", "glide_size",
            "pixel_step_size", "see_in_dark", "sight", "tick_lag", "maxx", "maxy", "maxz");
        Add(NumRange(0, 255), "alpha");
        Add(NumRange(0, 101), "invisibility", "see_invisible");
        Add(NumRange(0, 100), "fps");
        Add(NumRange(0, 5), "blend_mode");
        Add(NumRange(0, 2), "mouse_opacity", "movement_mode");
        Add(NumRange(0, 3), "perspective");
        Add(NumRange(0, 7), "control_freak");
        Add(v => v is { Kind: Kind.Num, Num: > 0 } ? null : "bad size", "step_size");
        Add(v => v.Kind is Kind.Null or Kind.Num or Kind.Text ? null : "expected null, num, or text",
            "animate_movement", "bounds");
        Add(v => v.Kind is Kind.Num or Kind.Text ? null : "bad text", "hub");
        Add(v => v.Kind is Kind.Text || v is { Kind: Kind.Num, Num: >= 0 and <= 2 } ? null : "expected 0, 1, or 2",
            "preload_rsc");
        Add(v => v.Kind is Kind.Text or Kind.Resource ? null : "invalid script", "script");
        Add(v => v.Kind is Kind.Null or Kind.Resource || v is { Kind: Kind.Num, Num: 0 } or { Kind: Kind.Text, Text: "" }
            ? null : "bad file", "icon");
        Add(v => v.Kind is Kind.Null or Kind.Text or Kind.Resource || v is { Kind: Kind.Num, Num: >= 0 } ||
                 (v.Kind == Kind.Path && v.Type!.IsSubtypeOf(DreamPath.Atom))
            ? null : "bad cursor", "mouse_over_pointer", "mouse_drag_pointer", "mouse_drop_pointer", "mouse_pointer_icon");
        Add(Color, "color");
        Add(v => v.Kind is Kind.List or Kind.Matrix or Kind.Filter or Kind.Deferred ? null : "expected newlist",
            "contents", "screen");
        Add(v => v.Kind is Kind.Null or Kind.List or Kind.Matrix or Kind.Filter or Kind.Deferred ? null : "expected list",
            "overlays", "underlays", "vis_contents");
        Add(v => v.Kind is Kind.Null or Kind.Filter || v is { Kind: Kind.List, Count: > 0 }
            ? null : "expected filter, list, or null", "filters");
        Add(v => v is { Kind: Kind.Text, Text: "male" or "female" or "neuter" or "plural" } ? null : "invalid gender",
            "gender");
        Add(v => v.Kind is Kind.Null or Kind.Deferred ? null : "expected object or null", "particles");
        Add(v => v.Kind is Kind.Null or Kind.Matrix ? null : "expected matrix or null", "transform");
        Add(TypeOf(DreamPath.Mob, "bad mob"), "mob");
        Add(TypeOf(DreamPath.Area, "bad area"), "area");
        Add(TypeOf(DreamPath.Turf, "bad turf"), "turf");
        Add(v => v is { Kind: Kind.Num, Num: >= -1 and <= 35 } || IsViewSize(v) ? null : "invalid view dimensions",
            "view", "lazy_eye");
        Add(v => v is { Kind: Kind.Num, Num: <= 256 } || IsViewSize(v) ? null : "icon width or height cannot exceed 256",
            "icon_size");
        Add(v => v is { Kind: Kind.Num, Num: (>= 0 and <= 2) or (>= 32768 and < 32770) }
            ? null : "expected TOPDOWN_MAP, ISOMETRIC_MAP, SIDE_MAP, or TILED_ICON_MAP", "map_format");
    }

    /// <summary>
    /// Checks a value that a type gives one of its built-in vars
    /// </summary>
    /// <returns>Why BYOND rejects the value, or null if it doesn't</returns>
    public static string? Check(DMCompiler compiler, DMObject type, string varName, DMExpression value) {
        if (!Rules.TryGetValue(varName, out var rule))
            return null;

        // Only a built-in var: user code may give its own types a var of the same name
        DMObject? declaringType = type;
        while (declaringType != null && !declaringType.Variables.ContainsKey(varName))
            declaringType = declaringType.Parent;
        if (declaringType == null || !CheckedTypes.Contains(declaringType.Path))
            return null;

        var classified = Classify(compiler, type, value);
        return classified.Kind == Kind.Unknown ? null : rule(classified);
    }

    /// <summary>
    /// Whether this is a constant transform or color matrix for an atom or image.<br/>
    /// BYOND puts those in the type's appearance, unlike other lists and objects, which are made for each instance.
    /// </summary>
    public static bool IsConstantMatrix(DMCompiler compiler, DMObject type, string varName, DMExpression value) {
        if (!type.IsSubtypeOf(DreamPath.Atom) && !type.IsSubtypeOf(DreamPath.Image))
            return false;

        return varName switch {
            // Qualified like Expressions.String below
            // ReSharper disable once RedundantNameQualifier
            "color" => value is Expressions.List list && list.IsConstant(compiler),
            "transform" => value is ProcCall call && call.TryAsConstantMatrix(compiler, out _),
            _ => false
        };
    }

    private static Value Classify(DMCompiler compiler, DMObject type, DMExpression value) {
        if (value.TryAsConstant(compiler, out var constant))
            value = constant;

        switch (value) {
            case Null:
                return new(Kind.Null);
            case Number number:
                return new(Kind.Num, Num: number.Value);
            case Expressions.String text:
                return new(Kind.Text, Text: text.Value);
            case Resource:
                return new(Kind.Resource);
            case ConstantTypeReference typeReference:
                return new(Kind.Path, Type: typeReference.Value);
            // Qualified like Expressions.String above
            // ReSharper disable once RedundantNameQualifier
            case Expressions.List list:
                return new(Kind.List, Count: list.Count);
            case AList list:
                return new(Kind.List, Count: list.Count);
            case NewList:
                return new(Kind.List);
            case NewPath or New:
                return new(Kind.Deferred);
            case ProcCall call:
                return call.GetTargetProc(compiler, type).Proc?.Name switch {
                    "matrix" => new(Kind.Matrix),
                    "filter" => new(Kind.Filter),
                    "icon" or "file" or "sound" or "generator" => new(Kind.Deferred),
                    _ => new(Kind.Unknown)
                };
            default:
                return new(Kind.Unknown);
        }
    }

    private static string? Bool(Value value) {
        return value is { Kind: Kind.Num, Num: 0 or 1 } ? null : "expected 1 or 0";
    }

    private static string? TextValue(Value value) {
        return value.Kind is Kind.Null or Kind.Text || value is { Kind: Kind.Num, Num: 0 } ? null : "bad text";
    }

    private static Rule NumRange(float min, float max, bool integer = false) {
        return value => {
            if (value.Kind != Kind.Num)
                return "bad number";
            // Exact on purpose: whether it's a whole number
            // ReSharper disable once CompareOfFloatsByEqualityOperator
            if (integer && value.Num != MathF.Floor(value.Num))
                return "not an integer";
            if (value.Num < min || value.Num > max)
                return $"expected range is {min} to {max}";
            return null;
        };
    }

    /// <summary>OpenDream's own appearance flags, which BYOND doesn't have, see OPENDREAM_LIGHTMAP and OPENDREAM_GLOW</summary>
    private const int OpenDreamAppearanceFlags = (1 << 20) | (1 << 21);

    private static string? AppearanceFlags(Value value) {
        if (value.Kind != Kind.Num)
            return "bad number";
        // Exact on purpose: whether it's a whole number
        // ReSharper disable once CompareOfFloatsByEqualityOperator
        if (value.Num != MathF.Floor(value.Num))
            return "not an integer";
        if (value.Num < 0 || ((int)value.Num & ~(0xFFFF | OpenDreamAppearanceFlags)) != 0)
            return "expected range is 0 to 65535";
        return null;
    }

    private static string? Color(Value value) {
        return value.Kind switch {
            Kind.Null => null,
            Kind.Text when ColorNames.Contains(value.Text.ToLowerInvariant()) || HexColor().IsMatch(value.Text) => null,
            Kind.List when ColorMatrixLengths.Contains(value.Count) => null,
            Kind.List => "bad color matrix",
            _ => "expected color, list, or null"
        };
    }

    private static Rule TypeOf(DreamPath baseType, string error) {
        return value => value.Kind == Kind.Null || value is { Kind: Kind.Num, Num: 0 } or { Kind: Kind.Text, Text: "" } ||
                        (value.Kind == Kind.Path && value.Type!.IsSubtypeOf(baseType))
            ? null
            : error;
    }

    private static bool IsViewSize(Value value) {
        return value.Kind == Kind.Text && ViewSize().IsMatch(value.Text);
    }

    [GeneratedRegex("^#([0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"^\d+x\d+$")]
    private static partial Regex ViewSize();
}
