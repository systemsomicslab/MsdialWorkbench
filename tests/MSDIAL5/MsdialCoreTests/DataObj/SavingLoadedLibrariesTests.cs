using CompMs.Common.Components;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace CompMs.MsdialCoreTests.DataObj;

[TestClass]
public sealed class SavingLoadedLibrariesTests
{
    private const string Title = "Dataset.mddata";

    [TestMethod]
    public async Task LibrariesThatDidNotChangeAreNotWrittenAgain() {
        await InFolder(async folder => {
            var storage = NewStorage();
            await Save(storage, folder);
            var written = await WrittenTimes(folder);

            await Save(storage, folder);

            Assert.AreEqual(written[DataBasesFile(folder)], File.GetLastWriteTimeUtc(DataBasesFile(folder)));
            Assert.AreEqual(written[MspFile(folder)], File.GetLastWriteTimeUtc(MspFile(folder)));
            Assert.AreNotEqual(written[Path.Combine(folder, Title)], File.GetLastWriteTimeUtc(Path.Combine(folder, Title)), "The dataset file itself is always written.");
        });
    }

    [TestMethod]
    public async Task LibrariesOfALoadedDatasetAreNotWrittenAgain() {
        await InFolder(async folder => {
            await Save(NewStorage(), folder);
            var written = await WrittenTimes(folder);
            IMsdialDataStorage<ParameterBase> loaded;
            using (var manager = new DirectoryTreeStreamManager(folder)) {
                loaded = await MsdialDataStorage.Serializer.LoadAsync(manager, Title, folder, string.Empty);
            }

            await Save(loaded, folder);

            Assert.AreEqual(written[DataBasesFile(folder)], File.GetLastWriteTimeUtc(DataBasesFile(folder)));
        });
    }

    [TestMethod]
    public async Task LibrariesChosenAgainAreWritten() {
        await InFolder(async folder => {
            var storage = NewStorage();
            await Save(storage, folder);
            var written = await WrittenTimes(folder);

            storage.DataBases = DataBaseStorage.CreateEmpty();
            await Save(storage, folder);

            Assert.AreNotEqual(written[DataBasesFile(folder)], File.GetLastWriteTimeUtc(DataBasesFile(folder)));
        });
    }

    [TestMethod]
    public async Task LibrariesWhoseSaveDidNotCompleteAreWrittenNextTime() {
        await InFolder(async folder => {
            var storage = NewStorage();
            await Save(storage, folder);
            var written = await WrittenTimes(folder);
            storage.DataBases = DataBaseStorage.CreateEmpty();
            using (var manager = new DirectoryTreeStreamManager(folder)) {
                await storage.SaveAsync(manager, Title, string.Empty);
                // Never completed: the files written stay in the temporary folder.
            }

            await Save(storage, folder);

            Assert.AreNotEqual(written[DataBasesFile(folder)], File.GetLastWriteTimeUtc(DataBasesFile(folder)));
        });
    }

    [TestMethod]
    public async Task LibrariesSavedToAnotherFolderAreWrittenThere() {
        await InFolder(async folder => {
            var storage = NewStorage();
            await Save(storage, folder);
            var other = Path.Combine(folder, "other");
            Directory.CreateDirectory(other);

            await Save(storage, other);

            Assert.IsTrue(File.Exists(DataBasesFile(other)));
            Assert.IsTrue(File.Exists(MspFile(other)));
        });
    }

    private static MsdialDataStorage NewStorage() {
        return new MsdialDataStorage
        {
            AnalysisFiles = new List<AnalysisFileBean>(),
            AlignmentFiles = new List<AlignmentFileBean>(),
            MspDB = new List<MoleculeMsReference> { new MoleculeMsReference { Name = "A", PrecursorMz = 100d, } },
            ParameterBase = new ParameterBase { ProjectFileName = Title, },
            DataBases = DataBaseStorage.CreateEmpty(),
        };
    }

    private static async Task Save(IMsdialDataStorage<ParameterBase> storage, string folder) {
        using IStreamManager manager = new DirectoryTreeStreamManager(folder);
        await storage.SaveAsync(manager, Title, string.Empty);
        manager.Complete();
    }

    private static string MspFile(string folder) => Path.Combine(folder, "Dataset_Loaded.msp2");
    private static string DataBasesFile(string folder) => Path.Combine(folder, "Dataset_Loaded.msp2.dbs");

    // The times the files were written, taken a moment before anything is written again.
    private static async Task<Dictionary<string, DateTime>> WrittenTimes(string folder) {
        var result = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder)) {
            result[file] = File.GetLastWriteTimeUtc(file);
        }
        await Task.Delay(50);
        return result;
    }

    private static async Task InFolder(Func<string, Task> test) {
        var folder = Path.Combine(Path.GetTempPath(), "msdial-libraries-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            await test(folder);
        }
        finally {
            Directory.Delete(folder, recursive: true);
        }
    }
}
