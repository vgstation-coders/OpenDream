using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Resources;
using Robust.Shared.ContentPack;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// A player gets the .ttf and .otf files that are compiled into the game, by file name alone, though it never sends
    /// them with browse_rsc(). Of two with the same name, they get the later one.
    /// </summary>
    [Test]
    public async Task ClientHasCompiledInFonts() {
        await RunTicksSync(_client, _server, 10);

        var serverResources = _server.ResolveDependency<OpenDreamRuntime.Resources.DreamResourceManager>();
        await _client.WaitAssertion(() => {
            var resources = _client.ResolveDependency<IDreamResourceManager>();
            var userData = _client.ResolveDependency<IResourceManager>().UserData;

            void AssertHas(string filename, string resourcePath) {
                var path = resources.GetCacheFilePath(filename);

                Assert.That(userData.Exists(path), $"The client doesn't have {filename}");
                Assert.That(userData.ReadAllText(path), Is.EqualTo(serverResources.LoadResource(resourcePath).ReadAsString()));
            }

            Assert.Multiple(() => {
                AssertHas("font.ttf", "Tests/fonts/other/font.ttf");
                AssertHas("UPPER.OTF", "Tests/fonts/UPPER.OTF");
                Assert.That(userData.Exists(resources.GetCacheFilePath("web.woff")), Is.False);
            });
        });
    }
}
