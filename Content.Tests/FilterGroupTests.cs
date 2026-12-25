using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenDreamClient.Rendering.Filters;
using OpenDreamShared.Dream;

namespace Content.Tests;

[TestFixture]
public sealed class FilterGroupTests {
    private const int WaveSideways = 1, WaveBounded = 2;

    private static DreamFilter Nothing => new DreamFilterWave { Y = 9, Size = 0, Flags = WaveBounded };

    /// <summary>
    /// Which filters BYOND draws at once: how many there are in each group
    /// </summary>
    private static IEnumerable<TestCaseData> Groups => [
        new(new DreamFilter[] { new DreamFilterBlur(), new DreamFilterBlur() }, new[] { 1, 1 }),
        new(new DreamFilter[] { new DreamFilterWave { Y = 9 }, new DreamFilterWave { Y = 9, Size = 3, Flags = WaveSideways } }, new[] { 2 }),
        new(new DreamFilter[] { new DreamFilterWave { Y = 9 }, new DreamFilterWave { Y = 9, Flags = WaveBounded }, new DreamFilterWave { Y = 9, Flags = WaveBounded | WaveSideways } }, new[] { 1, 2 }),
        new(new DreamFilter[] { new DreamFilterWave { Y = 9 }, new DreamFilterRipple(), new DreamFilterRipple { Repeat = 5, Falloff = 3 }, new DreamFilterWave { Y = 9 } }, new[] { 1, 2, 1 }),
        new(Enumerable.Repeat<DreamFilter>(new DreamFilterWave { Y = 9 }, 25).ToArray(), new[] { 10, 10, 5 }),
        new(new[] { new DreamFilterWave { Y = 9 }, Nothing, new DreamFilterWave { Y = 9 }, Nothing }, new[] { 4 }),
        new(Enumerable.Repeat<DreamFilter>(new DreamFilterWave { Y = 9 }, 9).Append(Nothing).Append(new DreamFilterWave { Y = 9 }).ToArray(), new[] { 11 }),
        new(new DreamFilter[] { new DreamFilterWave { Y = 9 }, new DreamFilterWave { Size = 5 } }, new[] { 2 }), // No x or y
        new(new[] { new DreamFilterRipple(), Nothing, new DreamFilterRipple() }, new[] { 1, 1, 1 })
    ];

    [TestCaseSource(nameof(Groups))]
    public void WavesAndRipplesAreDrawnTogether(DreamFilter[] filters, int[] expected) {
        var counts = new List<int>();
        for (var i = 0; i < filters.Length;) {
            var group = new FilterGroup(filters, i);

            Assert.That(group.Filters, Is.EqualTo(filters.Skip(i).Take(group.Count).Where((filter, j) => j == 0 || filter is not (DreamFilterWave { Size: 0 } or DreamFilterWave { Y: 0 }))));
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
            [new FilterGroup([new DreamFilterBlur(), new DreamFilterWave { Y = 9, Size = 2 }, new DreamFilterWave { Y = 9, Size = 3 }], 1)] = 1
        };

        Assert.That(cache.ContainsKey(new FilterGroup([new DreamFilterWave { Y = 9, Size = 2 }, new DreamFilterWave { Y = 9, Size = 3 }])));
        Assert.That(cache.ContainsKey(new FilterGroup([new DreamFilterWave { Y = 9, Size = 2 }])), Is.False);
        Assert.That(cache.ContainsKey(new FilterGroup([new DreamFilterWave { Y = 9, Size = 3 }, new DreamFilterWave { Y = 9, Size = 2 }])), Is.False);
    }
}
