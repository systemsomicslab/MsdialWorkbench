using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.App.Msdial.Model.Setting.Tests;

/// <summary>
/// Applying the GC-MS identification settings reads each file's RI dictionary again from its path. A project opened
/// where its RI file is not, such as one moved without it or made on another machine, still carries the dictionary
/// read when the file was set: that is kept rather than replaced by the empty one a missing file gives.
/// </summary>
[TestClass]
public class RiDictionaryModelTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Setup() {
        _folder = Path.Combine(Path.GetTempPath(), "MsdialGuiAppTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    [TestCleanup]
    public void Cleanup() {
        Directory.Delete(_folder, recursive: true);
    }

    [TestMethod]
    public void AMissingFileKeepsTheDictionaryTheProjectCarries() {
        var missing = Path.Combine(_folder, "alkanes.txt");
        var info = new RiDictionaryInfo { DictionaryFilePath = missing, RiDictionary = new Dictionary<int, float> { [10] = 4.024f, [11] = 5.164f } };
        var model = new RiDictionaryModel("sample.abf", info);

        model.Commit();

        Assert.AreEqual(missing, info.DictionaryFilePath);
        Assert.AreEqual(2, info.RiDictionary!.Count);
        Assert.AreEqual(5.164f, info.RiDictionary[11]);
    }

    [TestMethod]
    public void AFileThatIsThereIsReadAgain() {
        var path = WriteAlkanes("alkanes.txt", "10\t4.5", "11\t5.5", "12\t6.5");
        var info = new RiDictionaryInfo { DictionaryFilePath = path, RiDictionary = new Dictionary<int, float> { [10] = 4.024f, [11] = 5.164f } };
        var model = new RiDictionaryModel("sample.abf", info);

        model.Commit();

        Assert.AreEqual(3, info.RiDictionary!.Count);
        Assert.AreEqual(5.5f, info.RiDictionary[11]);
    }

    [TestMethod]
    public void AnotherFileChosenIsRead() {
        var chosen = WriteAlkanes("other.txt", "10\t4.5", "11\t5.5", "12\t6.5");
        var info = new RiDictionaryInfo { DictionaryFilePath = Path.Combine(_folder, "alkanes.txt"), RiDictionary = new Dictionary<int, float> { [10] = 4.024f, [11] = 5.164f } };
        var model = new RiDictionaryModel("sample.abf", info) { DictionaryPath = chosen };

        model.Commit();

        Assert.AreEqual(chosen, info.DictionaryFilePath);
        Assert.AreEqual(3, info.RiDictionary!.Count);
    }

    private string WriteAlkanes(string name, params string[] rows) {
        var path = Path.Combine(_folder, name);
        File.WriteAllLines(path, new[] { "Num\tRT(min)" }.Concat(rows));
        return path;
    }
}
