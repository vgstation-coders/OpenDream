using System.Linq;
using NUnit.Framework;
using OpenDreamClient.Resources;

namespace Content.Tests;

/// <summary>
/// The names that the game's pages and their files have in the client's cache. RT refuses to write files that could run
/// when opened from the player's file browser, and names that Windows can take for another file's.
/// </summary>
[TestFixture, TestOf(typeof(DreamResourceManager))]
public sealed class CacheFileNamesTests {
    [TestCase("browse_playersetup_614050627.html", "browse_playersetup_614050627.html.dat")]
    [TestCase("browserOutput.js", "browserOutput.js.dat")]
    [TestCase("no_extension", "no_extension.dat")]
    [TestCase("icons/a.png", "icons/a.png.dat")] // Only the name is changed, not the folder
    [TestCase("a~1.png", "a%7E1.png.dat")]
    [TestCase("a.png:b", "a.png%3Ab.dat")]
    [TestCase("ends with a dot.", "ends with a dot..dat")]
    public void AreAllowedByRobustToolbox(string filename, string cacheName) {
        Assert.That(DreamResourceManager.GetSafeName(filename), Is.EqualTo(cacheName));
    }

    [Test]
    public void DifferentFilesKeepDifferentNames() {
        string[] names = ["a~1.js", "a%7E1.js", "a%257E1.js", "a:1.js", "a%3A1.js", "a1.js", "a1.js.dat"];

        Assert.That(names.Select(DreamResourceManager.GetSafeName), Is.Unique);
    }
}
