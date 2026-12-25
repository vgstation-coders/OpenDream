using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Content.Tests;

[TestFixture]
public sealed partial class ShaderNamesTests {
    /// <summary>
    /// Words that can't be a name in GLSL ES 1.00, 3.00 or both. Compatibility mode uses those, and desktop OpenGL takes some of
    /// them, so a shader with one works until someone starts the client in that mode. Then it crashes right away.
    /// </summary>
    private static readonly string[] ReservedWords = [
        "active", "asm", "atomic_uint", "cast", "class", "coherent", "common", "default", "double", "enum", "extern", "external",
        "filter", "fixed", "goto", "half", "inline", "input", "interface", "long", "namespace", "noinline", "noperspective",
        "output", "packed", "partition", "patch", "public", "readonly", "resource", "restrict", "sample", "short", "sizeof",
        "static", "subroutine", "superp", "switch", "template", "this", "typedef", "union", "unsigned", "using", "volatile",
        "writeonly"
    ];

    [Test]
    public void ShadersHaveNoReservedWords() {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (!Directory.Exists(Path.Combine(directory.FullName, "Resources", "Shaders")))
            directory = directory.Parent!;

        var shaders = Directory.GetFiles(Path.Combine(directory.FullName, "Resources", "Shaders"), "*.swsl", SearchOption.AllDirectories);
        Assert.That(shaders, Is.Not.Empty);
        Assert.Multiple(() => {
            foreach (var shader in shaders) {
                var words = Word().Matches(NoCode().Replace(File.ReadAllText(shader), " ")).Select(word => word.Value);
                Assert.That(words.Intersect(ReservedWords), Is.Empty, Path.GetFileName(shader));
            }
        });
    }

    [GeneratedRegex(@"\w+")]
    private static partial Regex Word();

    /// <summary>Comments, and lines such as #include</summary>
    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/|#[^\n]*", RegexOptions.Singleline)]
    private static partial Regex NoCode();
}
