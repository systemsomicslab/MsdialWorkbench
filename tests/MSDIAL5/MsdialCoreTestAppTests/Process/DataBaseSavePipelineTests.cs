using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.MessagePack;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialGcMsApi.DataObj;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// The Console writes a project's libraries with the pipelined writer when the memory for it is available
/// (<see cref="DataBaseSavePipelineGuard"/>); the files must be the ones the serial save writes.
/// </summary>
[TestClass]
[DoNotParallelize] // OffsetCutoff is a static the save test sets
public sealed class DataBaseSavePipelineTests
{
    private const long GiB = 1024L * 1024 * 1024;

    [TestMethod]
    public void TheGuardPipelinesOnlyWithEnoughMemoryAndWithoutTheSerialSwitch() {
        var required = DataBaseSavePipelineGuard.RequiredAvailableBytes(DataBaseSaveOptions.DefaultPipelineQueueBytes);
        Assert.AreEqual(DataBaseSaveOptions.DefaultPipelineQueueBytes + 2L * LargeListMessagePack.OffsetCutoff + 4 * GiB, required);

        var chosen = DataBaseSavePipelineGuard.Choose(null, required);
        Assert.IsTrue(chosen.IsPipelined);
        Assert.AreEqual(DataBaseSaveOptions.DefaultPipelineQueueBytes, chosen.PipelineQueueBytes);
        Assert.IsTrue(DataBaseSavePipelineGuard.Choose("0", 200 * GiB).IsPipelined);
        Assert.IsTrue(DataBaseSavePipelineGuard.Choose("", 200 * GiB).IsPipelined);

        Assert.IsFalse(DataBaseSavePipelineGuard.Choose(null, required - 1).IsPipelined);
        Assert.IsFalse(DataBaseSavePipelineGuard.Choose(null, null).IsPipelined, "unknown memory: serial");
        Assert.IsFalse(DataBaseSavePipelineGuard.Choose("1", 200 * GiB).IsPipelined);
        Assert.IsFalse(DataBaseSavePipelineGuard.Choose(" 1 ", 200 * GiB).IsPipelined);
    }

    [TestMethod]
    public void MemAvailableIsReadFromProcMeminfo() {
        Assert.AreEqual(16_303_620L * 1024, AvailablePhysicalMemory.ParseMemAvailable(new[] {
            "MemTotal:       32654012 kB",
            "MemFree:         1210356 kB",
            "MemAvailable:   16303620 kB",
            "Buffers:          514572 kB",
        }));
        Assert.IsNull(AvailablePhysicalMemory.ParseMemAvailable(new[] { "MemTotal:       32654012 kB" }));
        Assert.IsNull(AvailablePhysicalMemory.ParseMemAvailable(new[] { "MemAvailable:   lots kB" }));
        Assert.IsNull(AvailablePhysicalMemory.ParseMemAvailable(new[] { "MemAvailable:   1234 MB" }));
        Assert.IsNull(AvailablePhysicalMemory.ParseMemAvailable(new string[0]));
    }

    [TestMethod]
    public void AvailableMemoryIsReadOnThisMachine() {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && !RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) {
            Assert.IsNull(AvailablePhysicalMemory.TryRead());
            return;
        }
        var available = AvailablePhysicalMemory.TryRead();
        Assert.IsNotNull(available);
        Assert.IsTrue(available > 0);
    }

    [TestMethod]
    public async Task APipelinedProjectSaveWritesTheFilesOfASerialSave() {
        var scratch = Path.Combine(Path.GetTempPath(), $"msdial-dbs-pipeline-{Guid.NewGuid():N}");
        Directory.CreateDirectory(scratch);
        var cutoff = LargeListMessagePack.OffsetCutoff;
        try {
            // Small chunks, so that the libraries are several chunks each, as production libraries are.
            LargeListMessagePack.OffsetCutoff = 2048;
            var project = Project(scratch);

            Assert.IsTrue(await CommonProcess.SaveProjectAsync(project, DataBaseSaveOptions.Serial));
            var serial = ReadAll(scratch);
            foreach (var file in Directory.GetFiles(scratch)) {
                File.Delete(file);
            }
            Assert.IsTrue(await CommonProcess.SaveProjectAsync(project, DataBaseSaveOptions.Pipelined(1)));
            var pipelined = ReadAll(scratch);

            CollectionAssert.AreEquivalent(new[] { "project.mdproject", "saved.mddata", "saved_Loaded.msp2", "saved_Loaded.msp2.dbs" }, serial.Keys.ToArray());
            CollectionAssert.AreEquivalent(serial.Keys.ToArray(), pipelined.Keys.ToArray());
            // The dataset files are the same bytes (the libraries' zip but for its entry times); the project file
            // records when it was saved, so only its entries are compared.
            CollectionAssert.AreEqual(MaskZipTimes(serial["saved_Loaded.msp2.dbs"]), MaskZipTimes(pipelined["saved_Loaded.msp2.dbs"]));
            CollectionAssert.AreEqual(serial["saved_Loaded.msp2"], pipelined["saved_Loaded.msp2"]);
            CollectionAssert.AreEqual(serial["saved.mddata"], pipelined["saved.mddata"]);
            CollectionAssert.AreEqual(EntryNames(serial["project.mdproject"]), EntryNames(pipelined["project.mdproject"]));
            Assert.IsTrue(serial["saved_Loaded.msp2.dbs"].Length > 20000, "the libraries were written");
        }
        finally {
            LargeListMessagePack.OffsetCutoff = cutoff;
            Directory.Delete(scratch, recursive: true);
        }
    }

    private static ProjectDataStorage Project(string folder) {
        var storage = new MsdialGcmsDataStorage {
            MsdialGcmsParameter = new MsdialGcmsParameter { ProjectFolderPath = folder, ProjectFileName = "saved.mddata", },
            DataBases = DataBaseStorage.CreateEmpty(),
            DataBaseMapper = new DataBaseMapper(),
        };
        for (var k = 0; k < 3; k++) {
            var records = Enumerable.Range(0, 200 + 50 * k).Select(i => {
                var reference = new MoleculeMsReference {
                    ScanID = i,
                    PrecursorMz = 100 + i * 0.37 + k,
                    Name = $"library {k} record {i}",
                    Spectrum = Enumerable.Range(0, 4 + i % 9).Select(p => new SpectrumPeak(40 + p * 11 + k, 10 + (i * 7 + p) % 990)).ToList(),
                };
                reference.TryCompactSpectrum();
                return reference;
            }).ToList();
            storage.DataBases.AddMoleculeDataBase(new MoleculeDataBase(records, $"MspDB_{k}", DataBaseSource.Msp, SourceType.MspDB, $"library{k}.msp"), new List<IAnnotatorParameterPair<MoleculeDataBase>>());
        }
        var project = new ProjectDataStorage(new ProjectParameter(new DateTime(2026, 12, 16, 9, 0, 0), folder, "project.mdproject"));
        project.AddStorage(storage);
        return project;
    }

    private static string[] EntryNames(byte[] zip) {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        return archive.Entries.Select(entry => entry.FullName).ToArray();
    }

    private static Dictionary<string, byte[]> ReadAll(string folder) {
        return Directory.GetFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(Path.GetFileName, File.ReadAllBytes);
    }

    /// <summary>The zip with the modification times of its local and central headers zeroed.</summary>
    private static byte[] MaskZipTimes(byte[] zip) {
        var bytes = (byte[])zip.Clone();
        var eocd = -1;
        for (var i = bytes.Length - 22; i >= 0; i--) {
            if (BitConverter.ToUInt32(bytes, i) == 0x06054b50) {
                eocd = i;
                break;
            }
        }
        Assert.IsTrue(eocd >= 0, "no end of central directory");
        int entries = BitConverter.ToUInt16(bytes, eocd + 10);
        var position = (int)BitConverter.ToUInt32(bytes, eocd + 16);
        for (var n = 0; n < entries; n++) {
            Assert.AreEqual(0x02014b50u, BitConverter.ToUInt32(bytes, position));
            Array.Clear(bytes, position + 12, 4);
            var local = (int)BitConverter.ToUInt32(bytes, position + 42);
            Assert.AreEqual(0x04034b50u, BitConverter.ToUInt32(bytes, local));
            Array.Clear(bytes, local + 10, 4);
            position += 46 + BitConverter.ToUInt16(bytes, position + 28) + BitConverter.ToUInt16(bytes, position + 30) + BitConverter.ToUInt16(bytes, position + 32);
        }
        return bytes;
    }
}
