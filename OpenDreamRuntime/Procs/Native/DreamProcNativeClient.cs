using System.Threading.Tasks;
using OpenDreamRuntime.Objects.Types;

namespace OpenDreamRuntime.Procs.Native;

internal static class DreamProcNativeClient {
    [DreamProc("MeasureText")]
    [DreamProcParameter("text", Type = DreamValue.DreamValueTypeFlag.String)]
    [DreamProcParameter("style", Type = DreamValue.DreamValueTypeFlag.String)]
    [DreamProcParameter("width", Type = DreamValue.DreamValueTypeFlag.Float, DefaultValue = 0)]
    public static async Task<DreamValue> NativeProc_MeasureText(AsyncNativeProc.AsyncNativeProcState state) {
        var client = (DreamObjectClient)state.Instance!;
        var text = state.GetArgument(0, "text").Stringify();
        // TODO: The style argument, a CSS style applied to the text
        state.GetArgument(2, "width").TryGetValueAsInteger(out var width);

        return await client.Connection.MeasureText(text, Math.Max(width, 0));
    }

    [DreamProc("SoundQuery")]
    public static async Task<DreamValue> NativeProc_SoundQuery(AsyncNativeProc.AsyncNativeProcState state) {
        var client = (DreamObjectClient)state.Instance!;
        return await client.Connection.SoundQuery();
    }
}
