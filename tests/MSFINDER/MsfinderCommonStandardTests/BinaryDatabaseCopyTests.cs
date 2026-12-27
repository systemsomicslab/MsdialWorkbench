using System;
using System.IO;
using System.Linq;
using CompMs.Common.MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Riken.Metabolomics.MsfinderCommon.Tests;

/// <summary>The binary copy (_bin) of a database file is used only for the file it was made from.</summary>
[TestClass]
public class BinaryDatabaseCopyTests
{
    private static readonly string[] Data = { "first", "second" };
    private static readonly DateTime Time = new DateTime(2026, 12, 1, 10, 0, 0);

    private string _folder = string.Empty;
    private string _text = string.Empty;
    private string _copy = string.Empty;

    [TestInitialize]
    public void Initialize() {
        _folder = Path.Combine(Path.GetTempPath(), "BinaryDatabaseCopyTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        _text = Path.Combine(_folder, "database.esd");
        _copy = Path.Combine(_folder, "database_bin.esd");
        WriteText("one", Time);
        MessagePackMsFinderHandler.SaveToFile(Data, _text);
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_folder, recursive: true);

    [TestMethod]
    public void Copy_IsReadForItsFile() {
        CollectionAssert.AreEqual(Data, Load());
        CollectionAssert.AreEquivalent(new[] { _text, _copy }, Directory.GetFiles(_folder));
    }

    /// <summary>Unpacking an archive rounds the time, and copying can set a new one; the file is still the same.</summary>
    [TestMethod]
    public void Copy_IsReadWhenOnlyTheTimeOfTheFileDiffers() {
        File.SetLastWriteTime(_text, Time.AddSeconds(-1));
        CollectionAssert.AreEqual(Data, Load());
        File.SetLastWriteTime(_text, Time.AddDays(20));
        CollectionAssert.AreEqual(Data, Load());
    }

    [TestMethod]
    [DataRow("two", DisplayName = "same length")]
    [DataRow("three", DisplayName = "other length")]
    public void Copy_IsNotReadForAnotherFileOfTheSameName(string content) {
        WriteText(content, Time.AddDays(1));
        Assert.IsNull(Load());

        MessagePackMsFinderHandler.SaveToFile(new[] { content }, _text);
        CollectionAssert.AreEqual(new[] { content }, Load());
        CollectionAssert.AreEquivalent(new[] { _text, _copy }, Directory.GetFiles(_folder));
    }

    [TestMethod]
    public void Copy_IsNotReadWithoutItsFile() {
        File.Delete(_text);
        Assert.IsNull(Load());
    }

    /// <summary>The copies earlier versions wrote do not tell what they were made from.</summary>
    [TestMethod]
    public void CopyOfAnEarlierVersion_IsMadeAgain() {
        MessagePackDefaultHandler.SaveToFile(Data, _copy);
        Assert.IsNull(Load());
        File.WriteAllBytes(_copy, new byte[3]);
        Assert.IsNull(Load());
    }

    /// <summary>The data come first, so an earlier version reads the copy too.</summary>
    [TestMethod]
    public void Copy_IsReadWithoutKnowingOfTheRecord()
        => CollectionAssert.AreEqual(Data, MessagePackDefaultHandler.LoadFromFile<string[]>(_copy));

    /// <summary>A folder the user cannot write to must not stop the program: the text has been read already.</summary>
    [TestMethod]
    public void CopyThatCannotBeWritten_IsLeftOut() {
        File.Delete(_copy);
        Directory.CreateDirectory(_copy);

        MessagePackMsFinderHandler.SaveToFile(Data, _text);

        Assert.IsNull(Load());
        Assert.AreEqual(_text, Directory.GetFiles(_folder).Single());
    }

    /// <summary>MessagePack reports a full disk with an exception of its own, as it does for an object it cannot write.</summary>
    [TestMethod]
    public void CopyThatFailsWhileItIsWritten_LeavesTheOldOne() {
        MessagePackMsFinderHandler.SaveToFile(new NotSerializable(), _text);

        CollectionAssert.AreEqual(Data, Load());
        CollectionAssert.AreEquivalent(new[] { _text, _copy }, Directory.GetFiles(_folder));
    }

    private sealed class NotSerializable { }

    [TestMethod]
    public void HalfACopy_OfAProgramThatWasStoppedDoesNotStay() {
        File.WriteAllText(_copy + ".tmp", "the first half");

        MessagePackMsFinderHandler.SaveToFile(Data, _text);

        CollectionAssert.AreEqual(Data, Load());
        CollectionAssert.AreEquivalent(new[] { _text, _copy }, Directory.GetFiles(_folder));
    }

    private string[] Load() => MessagePackMsFinderHandler.LoadFromFile<string[]>(_text);

    private void WriteText(string content, DateTime time) {
        File.WriteAllText(_text, content);
        File.SetLastWriteTime(_text, time);
    }
}
