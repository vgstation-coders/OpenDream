using NUnit.Framework;
using OpenDreamRuntime;

namespace Content.Tests;

/// <summary>
/// The server log used to show each world topic whole, so passwords and keys sent to /world/Topic() ended up in it.
/// </summary>
[TestFixture]
public sealed class TopicLogTests {
    [TestCase("ping", "ping")]
    [TestCase("status", "status")]
    [TestCase("notes:somekey", "notes:somekey")]
    [TestCase("announce=Hello&key=hunter2", "announce=…&key=…")]
    [TestCase("mind_control=token;and=more&x=", "mind_control=…&x=…")]
    [TestCase("a=1&&b", "a=…&&b")]
    [TestCase("", "")]
    public void ValuesAreLeftOut(string topic, string logged) {
        Assert.That(DreamManager.TopicForLog(topic), Is.EqualTo(logged));
    }
}
