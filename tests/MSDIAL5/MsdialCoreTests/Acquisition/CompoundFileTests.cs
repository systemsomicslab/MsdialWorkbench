using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.MsdialCore.Acquisition.Tests;

[TestClass]
public class CompoundFileTests
{
    [TestMethod]
    public void TryReadStream_ReadsSmallAndLargeStreamsByPath() {
        var small = Encoding.ASCII.GetBytes("small stream in the mini stream");
        var large = Enumerable.Range(0, 10000).Select(i => (byte)(i % 251)).ToArray();
        var bytes = new CompoundFileBuilder()
            .Add("Top", small)
            .Add("Storage/Inner/Large", large)
            .Add("Storage/Other", new byte[] { 1, 2, 3 })
            .Build();

        using var file = CompoundFile.Open(new MemoryStream(bytes));

        Assert.IsTrue(file.TryReadStream("Top", out var top));
        CollectionAssert.AreEqual(small, top);
        Assert.IsTrue(file.TryReadStream("storage/inner/large", out var read));
        CollectionAssert.AreEqual(large, read);
        Assert.IsTrue(file.TryReadStream("Storage/Other", out var other));
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, other);
    }

    [TestMethod]
    public void TryReadStream_ReturnsFalseForMissingPathsAndStorages() {
        var bytes = new CompoundFileBuilder().Add("Storage/Stream", new byte[] { 7 }).Build();

        using var file = CompoundFile.Open(new MemoryStream(bytes));

        Assert.IsFalse(file.TryReadStream("Storage/Missing", out _));
        Assert.IsFalse(file.TryReadStream("Storage", out _));
    }

    [TestMethod]
    public void StreamPaths_ListsEveryStream() {
        var bytes = new CompoundFileBuilder()
            .Add("A", new byte[] { 1 })
            .Add("S/B", new byte[] { 2 })
            .Add("S/T/C", new byte[] { 3 })
            .Build();

        using var file = CompoundFile.Open(new MemoryStream(bytes));

        CollectionAssert.AreEquivalent(new[] { "A", "S/B", "S/T/C" }, file.StreamPaths().ToArray());
    }

    [TestMethod]
    public void Open_RejectsFilesThatAreNotCompoundFiles() {
        Assert.ThrowsException<InvalidDataException>(() => CompoundFile.Open(new MemoryStream(new byte[1024])));
    }
}
