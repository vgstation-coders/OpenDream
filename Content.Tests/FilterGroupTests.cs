using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenDreamClient.Rendering.Filters;
using OpenDreamShared.Dream;

namespace Content.Tests;

[TestFixture]
public sealed class FilterGroupTests {
    private const int WaveSideways = 1, WaveBounded = 2;

    /// <summary>
    /// Which filters BYOND draws at once: how many there are in each group
    /// </summary>
    private static IEnumerable<TestCaseData> Groups => [
        new(new DreamFilter[] { new DreamFilterBlur(), new DreamFilterBlur() }, new[] { 1, 1 }),
        new(new DreamFilter[] { new DreamFilterWave(), new DreamFilterWave { Size = 3, Flags = WaveSideways } }, new[] { 2 }),
        new(new DreamFilter[] { new DreamFilterWave(), new DreamFilterWave { Flags = WaveBounded }, new DreamFilterWave { Flags = WaveBounded | WaveSideways } }, new[] { 1, 2 }),
        new(new DreamFilter[] { new DreamFilterWave(), new DreamFilterRipple(), new DreamFilterRipple { Repeat = 5, Falloff = 3 }, new DreamFilterWave() }, new[] { 1, 2, 1 }),
        new(Enumerable.Repeat<DreamFilter>(new DreamFilterWave(), 25).ToArray(), new[] { 10, 10, 5 })
    ];

    [TestCaseSource(nameof(Groups))]
    public void WavesAndRipplesAreDrawnTogether(DreamFilter[] filters, int[] expected) {
        var counts = new List<int>();
        for (var i = 0; i < filters.Length;) {
            var group = new FilterGroup(filters, i);

            Assert.That(group.Filters.ToArray(), Is.EqualTo(filters.Skip(i).Take(group.Count)));
            counts.Add(group.Count);
            i += group.Count;
        }

        Assert.That(counts, Is.EqualTo(expected));
    }

    /// <summary>
    /// The groups are the keys of the client's cache of filter shaders. Any other key would make every lookup miss.
    /// </summary>
    [Test]
    public void EqualGroupsFindTheirCachedShaders() {
        var cache = new Dictionary<FilterGroup, int> {
            [new FilterGroup([new DreamFilterBlur(), new DreamFilterWave { Size = 2 }, new DreamFilterWave { Size = 3 }], 1)] = 1
        };

        Assert.That(cache.ContainsKey(new FilterGroup([new DreamFilterWave { Size = 2 }, new DreamFilterWave { Size = 3 }])));
        Assert.That(cache.ContainsKey(new FilterGroup([new DreamFilterWave { Size = 2 }])), Is.False);
        Assert.That(cache.ContainsKey(new FilterGroup([new DreamFilterWave { Size = 3 }, new DreamFilterWave { Size = 2 }])), Is.False);
    }
}
