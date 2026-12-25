using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenDreamRuntime;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;

namespace Content.Tests;

public sealed partial class DMTests {
    private sealed class UndeletableMovable(DreamObjectDefinition definition) : DreamObjectMovable(definition) {
        protected override void HandleDeletion() => throw new InvalidOperationException("Test");
    }

    /// <summary>
    /// If something in a container can't be deleted, what comes after it and the container still are, and the error is reported
    /// </summary>
    [Test]
    public void DelContentsGoesOnAfterError() {
        string initialDirectory = Directory.GetCurrentDirectory();
        string? compiledFile = Compile(new DMCompiler.DMCompiler(), Path.Join(initialDirectory, TestsDirectory, "Refcount", "del_clears_var.dm"));

        try {
            Assert.That(compiledFile is not null && _dreamMan.LoadJson(compiledFile), "Failed to load the world");
            _dreamMan.StartWorld();
            _dreamMan.LastDMException = null;

            var definition = _objectTree.Obj.ObjectDefinition;
            var box = new DreamObjectMovable(definition);
            box.InitSpawn(new());
            DreamObjectMovable[] contents = [new(definition), new UndeletableMovable(definition), new(definition)];
            foreach (var movable in contents)
                movable.InitSpawn(new(new DreamValue(box)));

            box.Delete();
            Assert.Multiple(() => {
                Assert.That(contents.Select(movable => movable.Deleted), Is.EqualTo(new[] { true, false, true }));
                Assert.That(contents[1].Loc, Is.Null);
                Assert.That(box.Deleted);
                Assert.That(_dreamMan.LastDMException, Is.InstanceOf<InvalidOperationException>());
            });
        } finally {
            _dreamMan.LastDMException = null;
            GC.Collect();
            _dreamMan.Update();
            Cleanup(compiledFile);
            Directory.SetCurrentDirectory(initialDirectory);
        }
    }
}
