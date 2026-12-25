using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.MessagePack;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

/// <summary>The ending of a library file tells its type, however it is written, and the file is then read as that type.</summary>
[TestClass]
public class LibraryFileEndingTests
{
    [DataTestMethod]
    [DataRow("msp", DataBaseSource.Msp)]
    [DataRow("msp2", DataBaseSource.Msp)]
    [DataRow("lbm", DataBaseSource.Lbm)]
    [DataRow("lbm2", DataBaseSource.Lbm)]
    [DataRow("txt", DataBaseSource.Text)]
    [DataRow("fasta", DataBaseSource.Fasta)]
    [DataRow("fa", DataBaseSource.Fasta)]
    public void TheEndingTellsTheTypeInSmallAndCapitalLetters(string ending, DataBaseSource expected) {
        foreach (var written in new[] { ending, ending.ToUpperInvariant(), char.ToUpperInvariant(ending[0]) + ending.Substring(1) }) {
            WithFile(written, path => {
                var model = new DataBaseSettingModel(new MsdialLcmsParameter());
                using var page = new DataBaseSettingViewModel(model, Observable.Never<DataBaseSettingModel>(), Observable.Never<DataBaseSettingModel>());
                Assert.IsTrue(page.ObserveHasErrors.Value, "No file is chosen yet.");
                page.DataBasePath.Value = path;
                Assert.AreEqual((expected, expected, false), (model.DBSource, page.DBSource.Value, page.ObserveHasErrors.Value), written);
            });
        }
    }

    /// <summary>The type stays as it is, for the user to choose.</summary>
    [TestMethod]
    public void AnotherEndingTellsNoType() => WithFile("CSV", path => {
        var model = new DataBaseSettingModel(new MsdialLcmsParameter());
        using var page = new DataBaseSettingViewModel(model, Observable.Never<DataBaseSettingModel>(), Observable.Never<DataBaseSettingModel>());
        page.DataBasePath.Value = path;
        Assert.AreEqual((DataBaseSource.None, true), (model.DBSource, page.ObserveHasErrors.Value));
        page.DBSource.Value = DataBaseSource.Text;
        Assert.AreEqual((DataBaseSource.Text, false), (model.DBSource, page.ObserveHasErrors.Value));
    });

    [DataTestMethod]
    [DataRow("MSP")]
    [DataRow("MSP2")]
    [DataRow("TXT")]
    public void AFileWithACapitalEndingIsReadAsTheSameFileWithASmallOne(string ending) {
        Assert.AreEqual("A 100, B 200", Read(ending));
        Assert.AreEqual(Read(ending.ToLowerInvariant()), Read(ending));

        static string Read(string ending) {
            var read = string.Empty;
            WithFile(ending, path => {
                Write(path);
                var model = new DataBaseSettingModel(new MsdialLcmsParameter());
                using var page = new DataBaseSettingViewModel(model, Observable.Never<DataBaseSettingModel>(), Observable.Never<DataBaseSettingModel>());
                page.DataBasePath.Value = path;
                read = string.Join(", ", model.CreateMoleculeDataBase()!.Database.Select(reference => $"{reference.Name} {reference.PrecursorMz}"));
            });
            return read;
        }

        static void Write(string path) {
            switch (Path.GetExtension(path).ToLowerInvariant()) {
                case ".msp":
                    File.WriteAllText(path, string.Concat(new[] { ("A", 100), ("B", 200) }
                        .Select(m => $"NAME: {m.Item1}\r\nPRECURSORMZ: {m.Item2}\r\nIONMODE: Positive\r\nNum Peaks: 1\r\n50.0\t100\r\n\r\n")));
                    break;
                case ".msp2":
                    MoleculeMsRefMethods.SaveMspToFile([
                        new MoleculeMsReference { Name = "A", PrecursorMz = 100d, },
                        new MoleculeMsReference { Name = "B", PrecursorMz = 200d, }], path);
                    break;
                default:
                    File.WriteAllText(path, "Name\tm/z\r\nA\t100\r\nB\t200\r\n");
                    break;
            }
        }
    }

    private static void WithFile(string ending, Action<string> check) {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.{ending}");
        File.WriteAllText(path, string.Empty);
        try {
            check(path);
        }
        finally {
            File.Delete(path);
        }
    }
}
