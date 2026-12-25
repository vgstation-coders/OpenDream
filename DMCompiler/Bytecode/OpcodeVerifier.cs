using System.Security.Cryptography;
using System.Text;

namespace DMCompiler.Bytecode;

// Dummy class-as-namespace because C# just kinda be like this
public static class OpcodeVerifier {
    /// <summary>
    /// Calculates a hash of all the <c>DreamProcOpcode</c>s, and of the format codes in strings, for warning on incompatibilities.
    /// </summary>
    /// <returns>A MD5 hash string</returns>
    public static string GetOpcodesHash() {
        Array allOpcodes = Enum.GetValues(typeof(DreamProcOpcode));
        List<byte> opcodesBytes = new List<byte>();

        foreach (var value in allOpcodes) {
            byte[] nameBytes = Encoding.ASCII.GetBytes(value.ToString()!);
            opcodesBytes.AddRange(nameBytes);
            opcodesBytes.Add((byte)value);
        }

        foreach (var suffix in Enum.GetValues<StringFormatEncoder.FormatSuffix>()) {
            opcodesBytes.AddRange(Encoding.ASCII.GetBytes(suffix.ToString()));
            opcodesBytes.Add((byte)suffix); // They all fit, see FormatSuffix
        }

        byte[] hashBytes = MD5.HashData(opcodesBytes.ToArray());
        return BitConverter.ToString(hashBytes).Replace("-", "");
    }
}
