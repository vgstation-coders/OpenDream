using System;
using System.Linq;
using NUnit.Framework;
using OpenDreamClient.Rendering.Filters;

namespace Content.Tests;

[TestFixture]
public sealed class FilterPassesTests {
    /// <summary>
    /// The steps that give the same pixels as BYOND's outline and drop_shadow filters
    /// </summary>
    [TestCase(0f, false, new float[0])]
    [TestCase(-3f, false, new float[0])]
    [TestCase(float.NaN, false, new float[0])]
    [TestCase(0.5f, false, new[] { 0.5f })]
    [TestCase(1f, false, new[] { 1f })]
    [TestCase(2.5f, false, new[] { 1f, 1.5f })]
    [TestCase(4f, false, new[] { 1f, 1.75f, 1.25f })]
    [TestCase(6f, false, new[] { 1f, 1.75f, 1.625f, 1.625f })]
    [TestCase(9f, false, new[] { 1f, 1.75f, 3.0625f, 3.1875f })]
    [TestCase(2.5f, true, new[] { 1f, 1.5f })]
    [TestCase(7.5f, true, new[] { 1f, 2f, 4f, 0.5f })]
    public void WidensInSteps(float size, bool isSquare, float[] steps) {
        Assert.That(FilterPasses.GetWidening(size, isSquare), Is.EqualTo(steps).Within(0.001f));
    }

    [Test]
    public void HugeWideningEnds([Values] bool isSquare) {
        Assert.That(FilterPasses.GetWidening(float.PositiveInfinity, isSquare).Sum(), Is.EqualTo(100).Within(0.01f));
    }

    [Test]
    public void BlurKeepsBrightness([Values(0.1f, 1f, 2f, 6f, 7f, 12f, 1000f)] float size) {
        foreach (var kernel in BlurKernel.Split(size)) {
            Assert.That(kernel.Weights, Has.Length.LessThanOrEqualTo(BlurKernel.MaxWeights));
            Assert.That(kernel.Weights[0] + kernel.Weights.Skip(1).Sum() * 2, Is.EqualTo(1).Within(0.0001f));
        }
    }

    [TestCase(0f, 0)]
    [TestCase(float.NaN, 0)]
    [TestCase(1f, 1)]
    [TestCase(-1f, 1)]
    [TestCase(6f, 1)]
    [TestCase(7f, 2)]
    [TestCase(10f, 2)]
    [TestCase(float.PositiveInfinity, 6)]
    public void BigBlursTakeMorePasses(float size, int count) {
        Assert.That(BlurKernel.Split(size).Count(), Is.EqualTo(count));
    }
}
