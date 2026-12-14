using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.MessagePack;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// The library files of one Console run are read at once (<see cref="LibraryFileReads"/>); the run must see exactly
/// what reading them one after another gives: the same libraries in the same order, with the same ids and kinds, the
/// same console lines in the same order, and the same exception.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class LibraryLoadConcurrencyTests
{
    [TestMethod]
    public void ReadAtOnce_MakesTheLibrariesOfReadingOneAfterAnother_EvenWhenTheFirstFileFinishesLast()
    {
        using var directory = new TemporaryDirectory();
        var first = directory.WriteMsp("first.msp", MspRecords("First", 3));
        var second = directory.WriteMsp("second.msp", MspRecords("Second", 2));
        var lbm = directory.WriteLbm2("lipids.lbm2");
        var text = directory.WriteTextDb("targets.txt");
        var msp = new[] {
            new MspAnnotatorSetting("first-a", first, 1, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
            new MspAnnotatorSetting("first-b", first, 2, new CompMs.Common.Parameter.MsRefSearchParameterBase(), dataBaseSource: DataBaseSource.PredictedMsp),
            new MspAnnotatorSetting("second", second, 3, new CompMs.Common.Parameter.MsRefSearchParameterBase(), dataBaseSource: DataBaseSource.PredictedMsp),
        };
        var textSettings = new[] { new TextAnnotatorSetting("targets", text, 4, new CompMs.Common.Parameter.MsRefSearchParameterBase()) };

        var expected = Load(Parameter(lbm), msp, textSettings, readAtOnce: false, new RecordingReader());
        var adversarial = new RecordingReader(holdUntilOthersFinish: first, others: 3);
        var actual = Load(Parameter(lbm), msp, textSettings, readAtOnce: true, adversarial);

        Assert.IsNull(expected.Failure);
        Assert.IsNull(actual.Failure);
        Assert.AreEqual(first, adversarial.Completed.Last(), "The first file was held until every other file had been read.");
        AssertSameLibraries(expected, actual);
        StringAssert.Contains(expected.Console, "disagree about library_kind");
        StringAssert.Contains(expected.Console, "reading first.msp");
        Assert.AreEqual(expected.Console, actual.Console);
        Assert.AreEqual(2, actual.MspDBs.Count);
        Assert.IsTrue(actual.MspDBs.All(db => db.DataBase.Database.Count > 0));
        Assert.IsTrue(actual.LbmDB!.Database.Count > 0);
        Assert.IsTrue(actual.TextDBs.Single().DataBase.Database.Count > 0);
    }

    [TestMethod]
    public void ReadAtOnce_WithTheLibraryReaderItself_MakesTheSameLibraries()
    {
        using var directory = new TemporaryDirectory();
        var first = directory.WriteMsp("first.msp", MspRecords("First", 4));
        var second = directory.WriteMsp("second.msp", MspRecords("Second", 3));
        var lbm = directory.WriteLbm2("lipids.lbm2");
        var msp = new[] {
            new MspAnnotatorSetting("first", first, 1, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
            new MspAnnotatorSetting("second", second, 2, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
        };

        var expected = Load(Parameter(lbm), msp, Array.Empty<TextAnnotatorSetting>(), readAtOnce: false, LibraryHandler.ReadMsLibrary);
        var actual = Load(Parameter(lbm), msp, Array.Empty<TextAnnotatorSetting>(), readAtOnce: true, LibraryHandler.ReadMsLibrary);

        AssertSameLibraries(expected, actual);
        Assert.AreEqual(expected.Console, actual.Console);
    }

    [TestMethod]
    public void AMissingFileInTheMiddle_IsReportedAtItsPlace()
    {
        using var directory = new TemporaryDirectory();
        var first = directory.WriteMsp("first.msp", MspRecords("First", 2));
        var missing = Path.Combine(directory.Path, "missing.msp");
        var third = directory.WriteMsp("third.msp", MspRecords("Third", 2));
        var msp = new[] {
            new MspAnnotatorSetting("first", first, 1, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
            new MspAnnotatorSetting("missing", missing, 2, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
            new MspAnnotatorSetting("third", third, 3, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
        };

        var expected = Load(Parameter(null), msp, Array.Empty<TextAnnotatorSetting>(), readAtOnce: false, new RecordingReader());
        var actual = Load(Parameter(null), msp, Array.Empty<TextAnnotatorSetting>(), readAtOnce: true, new RecordingReader(holdUntilOthersFinish: first, others: 1));

        AssertSameLibraries(expected, actual);
        Assert.AreEqual(expected.Console, actual.Console);
        var lines = actual.Console.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
        CollectionAssert.AreEqual(
            new[] { "reading first.msp", "read first.msp", $"MSP file was not found: {missing}", "reading third.msp", "read third.msp" },
            lines);
        Assert.IsTrue(actual.MspDBs[1].DataBase.Id.StartsWith("MspDB_3_", StringComparison.Ordinal), "The id keeps the file's place among the settings.");
    }

    [TestMethod]
    public void AFailingRead_ThrowsItsOwnException_AfterTheLinesBeforeIt_AndOnlyWhenNoReadIsRunning()
    {
        using var directory = new TemporaryDirectory();
        var first = directory.WriteMsp("first.msp", MspRecords("First", 2));
        // A field line without ':' throws in MspFileParser.ReadMspField.
        var broken = directory.WriteText("broken.msp", "NAME: Broken\nPRECURSORMZ: 100.0\nthis line has no colon\nNum Peaks: 1\n50\t100\n\n");
        var third = directory.WriteMsp("third.msp", MspRecords("Third", 2));
        var msp = new[] {
            new MspAnnotatorSetting("first-a", first, 1, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
            new MspAnnotatorSetting("first-b", first, 2, new CompMs.Common.Parameter.MsRefSearchParameterBase(), dataBaseSource: DataBaseSource.PredictedMsp),
            new MspAnnotatorSetting("broken", broken, 3, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
            new MspAnnotatorSetting("third", third, 4, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
        };

        var unobserved = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) => Interlocked.Increment(ref unobserved);
        TaskScheduler.UnobservedTaskException += handler;
        try {
            var expected = Load(Parameter(null), msp, Array.Empty<TextAnnotatorSetting>(), readAtOnce: false, new RecordingReader());
            var slowThird = new RecordingReader(delayFor: third, delay: TimeSpan.FromMilliseconds(500));
            var actual = Load(Parameter(null), msp, Array.Empty<TextAnnotatorSetting>(), readAtOnce: true, slowThird);

            Assert.IsNotNull(expected.Failure);
            Assert.IsNotNull(actual.Failure);
            Assert.AreEqual(expected.Failure!.GetType(), actual.Failure!.GetType());
            Assert.IsInstanceOfType(actual.Failure, typeof(ArgumentOutOfRangeException));
            Assert.AreEqual(expected.Failure.Message, actual.Failure.Message);
            Assert.AreEqual(expected.Console, actual.Console);
            StringAssert.Contains(actual.Console, "disagree about library_kind");
            Assert.IsFalse(actual.Console.Contains("third.msp"), "Nothing of a file after the failing one is written.");
            CollectionAssert.AreEquivalent(slowThird.Started.ToArray(), slowThird.Finished.ToArray(), "No read was still running when the exception left.");
            CollectionAssert.Contains(slowThird.Finished.ToArray(), third);
        }
        finally {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            TaskScheduler.UnobservedTaskException -= handler;
        }
        Assert.AreEqual(0, unobserved);
    }

    [TestMethod]
    public void TwoAnnotatorsOverOneFile_ReadItOnce()
    {
        using var directory = new TemporaryDirectory();
        var first = directory.WriteMsp("first.msp", MspRecords("First", 2));
        var second = directory.WriteMsp("second.msp", MspRecords("Second", 2));
        var msp = new[] {
            new MspAnnotatorSetting("first-a", first, 1, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
            new MspAnnotatorSetting("second", second, 2, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
            new MspAnnotatorSetting("first-b", first.ToUpperInvariant(), 3, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
        };

        var reader = new RecordingReader();
        var actual = Load(Parameter(null), msp, Array.Empty<TextAnnotatorSetting>(), readAtOnce: true, reader);

        Assert.IsNull(actual.Failure);
        Assert.AreEqual(2, reader.Started.Count);
        Assert.AreEqual(1, reader.Started.Count(path => string.Equals(path, first, StringComparison.OrdinalIgnoreCase)));
        CollectionAssert.AreEqual(new[] { "first-a", "first-b" }, actual.MspDBs[0].AnnotatorSettings.Select(setting => setting.AnnotatorId).ToArray());
    }

    [TestMethod]
    public void Lbm2Files_AreReadOneAfterAnother_InTodaysOrder()
    {
        // An LBM2 read writes the adduct intensities its file stores into the shared adducts, so two of them must not
        // overlap and the later one must be the later one today.
        using var directory = new TemporaryDirectory();
        var inMspTable = directory.WriteLbm2("first.lbm2");
        var second = directory.WriteMsp("second.msp", MspRecords("Second", 2));
        var lbm = directory.WriteLbm2("lipids.lbm2");
        var msp = new[] {
            new MspAnnotatorSetting("first", inMspTable, 1, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
            new MspAnnotatorSetting("second", second, 2, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
        };

        var reader = new RecordingReader(delayFor: inMspTable, delay: TimeSpan.FromMilliseconds(300));
        var actual = Load(Parameter(lbm), msp, Array.Empty<TextAnnotatorSetting>(), readAtOnce: true, reader);

        Assert.IsNull(actual.Failure);
        var events = reader.Events.ToArray();
        Assert.IsTrue(Array.IndexOf(events, "end " + inMspTable) < Array.IndexOf(events, "start " + lbm));
        Assert.IsTrue(Array.IndexOf(events, "start " + second) < Array.IndexOf(events, "end " + inMspTable), "The MSP is read beside the first LBM2.");
    }

    [TestMethod]
    public void TheConsoleIsGivenBack()
    {
        using var directory = new TemporaryDirectory();
        var first = directory.WriteMsp("first.msp", MspRecords("First", 2));
        var second = directory.WriteMsp("second.msp", MspRecords("Second", 2));
        var msp = new[] {
            new MspAnnotatorSetting("first", first, 1, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
            new MspAnnotatorSetting("second", second, 2, new CompMs.Common.Parameter.MsRefSearchParameterBase()),
        };
        var original = Console.Out;
        using var text = new StringWriter();
        Console.SetOut(text);
        try {
            var before = Console.Out;
            CommonProcess.ParseLibraries(Parameter(null), -1, msp, Array.Empty<TextAnnotatorSetting>(), readAtOnce: true, new RecordingReader().Read,
                out _, out _, out _, out _, out _, out _);
            Assert.AreSame(before, Console.Out);
            Console.WriteLine("after");
            StringAssert.EndsWith(text.ToString(), "after" + Environment.NewLine);
        }
        finally {
            Console.SetOut(original);
        }
    }

    [TestMethod]
    public void TheEnvironmentVariableAsksForOneAfterAnother()
    {
        var previous = Environment.GetEnvironmentVariable("MSDIAL_LIBRARY_LOAD_SEQUENTIAL");
        try {
            Environment.SetEnvironmentVariable("MSDIAL_LIBRARY_LOAD_SEQUENTIAL", "1");
            Assert.IsTrue(LibraryFileReads.SequentialRequested());
            Environment.SetEnvironmentVariable("MSDIAL_LIBRARY_LOAD_SEQUENTIAL", null);
            Assert.IsFalse(LibraryFileReads.SequentialRequested());
            Environment.SetEnvironmentVariable("MSDIAL_LIBRARY_LOAD_SEQUENTIAL", "0");
            Assert.IsFalse(LibraryFileReads.SequentialRequested());
        }
        finally {
            Environment.SetEnvironmentVariable("MSDIAL_LIBRARY_LOAD_SEQUENTIAL", previous);
        }
    }

    [TestMethod]
    public void OneFile_IsReadOnTheCallingThread()
    {
        var reads = LibraryFileReads.Start(new[] { "only.msp" }, Parameter(null), (string path, ParameterBase param, out string error) => {
            error = string.Empty;
            return new List<MoleculeMsReference>();
        }, atOnce: true);
        using (reads) {
            Assert.IsFalse(reads.AtOnce);
        }
    }

    private static MsdialLcmsParameter Parameter(string? lbmPath)
    {
        var parameter = new MsdialLcmsParameter();
        parameter.IonMode = IonMode.Positive;
        parameter.LbmFilePath = lbmPath ?? string.Empty;
        parameter.LipidQueryContainer.LbmQueries = new List<LbmQuery> {
            new LbmQuery { LbmClass = LbmClass.PC, AdductType = AdductIon.GetAdductIon("[M+H]+"), IonMode = IonMode.Positive, IsSelected = true },
        };
        return parameter;
    }

    private static LoadResult Load(ParameterBase parameter, IReadOnlyList<MspAnnotatorSetting> msp, IReadOnlyList<TextAnnotatorSetting> text, bool readAtOnce, LibraryFileReader read)
    {
        var original = Console.Out;
        using var console = new StringWriter();
        Console.SetOut(console);
        try {
            CommonProcess.ParseLibraries(parameter, -1, msp, text, readAtOnce, read,
                out _, out var mspDBs, out var textDBs, out _, out _, out var lbmDB);
            return new LoadResult(mspDBs, textDBs, lbmDB, console.ToString(), null);
        }
        catch (Exception ex) {
            return new LoadResult(new List<MspDataBaseAnnotatorSetting>(), new List<TextDataBaseAnnotatorSetting>(), null, console.ToString(), ex);
        }
        finally {
            Console.SetOut(original);
        }
    }

    private static LoadResult Load(ParameterBase parameter, IReadOnlyList<MspAnnotatorSetting> msp, IReadOnlyList<TextAnnotatorSetting> text, bool readAtOnce, RecordingReader reader)
        => Load(parameter, msp, text, readAtOnce, reader.Read);

    private static void AssertSameLibraries(LoadResult expected, LoadResult actual)
    {
        Assert.AreEqual(expected.MspDBs.Count, actual.MspDBs.Count);
        for (var i = 0; i < expected.MspDBs.Count; i++) {
            AssertSameDataBase(expected.MspDBs[i].DataBase, actual.MspDBs[i].DataBase);
            CollectionAssert.AreEqual(
                expected.MspDBs[i].AnnotatorSettings.Select(setting => setting.AnnotatorId).ToArray(),
                actual.MspDBs[i].AnnotatorSettings.Select(setting => setting.AnnotatorId).ToArray());
        }
        Assert.AreEqual(expected.TextDBs.Count, actual.TextDBs.Count);
        for (var i = 0; i < expected.TextDBs.Count; i++) {
            AssertSameDataBase(expected.TextDBs[i].DataBase, actual.TextDBs[i].DataBase);
            CollectionAssert.AreEqual(
                expected.TextDBs[i].AnnotatorSettings.Select(setting => setting.AnnotatorId).ToArray(),
                actual.TextDBs[i].AnnotatorSettings.Select(setting => setting.AnnotatorId).ToArray());
        }
        Assert.AreEqual(expected.LbmDB is null, actual.LbmDB is null);
        if (expected.LbmDB is not null) {
            AssertSameDataBase(expected.LbmDB, actual.LbmDB!);
        }
    }

    private static void AssertSameDataBase(MoleculeDataBase expected, MoleculeDataBase actual)
    {
        Assert.AreEqual(expected.Id, actual.Id);
        Assert.AreEqual(expected.DataBaseSource, actual.DataBaseSource);
        Assert.AreEqual(expected.SourceType, actual.SourceType);
        Assert.AreEqual(expected.DataBaseSourceFilePath, actual.DataBaseSourceFilePath);
        Assert.AreEqual(expected.Database.Count, actual.Database.Count);
        CollectionAssert.AreEqual(Bytes(expected), Bytes(actual), $"The records of {expected.Id} differ.");
    }

    private static byte[] Bytes(MoleculeDataBase dataBase)
    {
        using var stream = new MemoryStream();
        dataBase.Save(stream, forceSerialize: true);
        return stream.ToArray();
    }

    private static string MspRecords(string prefix, int count)
    {
        var formulas = new[] { "C6H12O6", "C5H9NO4", "C10H16N5O13P3", "C3H7NO2S", "C27H46O" };
        var lines = new List<string>();
        for (var i = 0; i < count; i++) {
            lines.Add($"NAME: {prefix} {i}");
            lines.Add(FormattableString.Invariant($"PRECURSORMZ: {100.5 + i * 10.25}"));
            lines.Add(i % 2 == 0 ? "PRECURSORTYPE: [M+H]+" : "PRECURSORTYPE: [M+Na]+");
            lines.Add($"FORMULA: {formulas[i % formulas.Length]}");
            lines.Add($"ONTOLOGY: Class {i}");
            lines.Add("RETENTIONTIME: 1.5");
            lines.Add("COMMENT: fixture");
            lines.Add("Num Peaks: 3");
            // Whole numbers pack into the compact form; fractions keep doubles.
            lines.Add(i % 2 == 0 ? "50\t100\n60\t200\n70\t300" : "50.25\t100.5\n60.125\t200\n70\t300.75");
            lines.Add(string.Empty);
        }
        return string.Join("\n", lines) + "\n";
    }

    private sealed record LoadResult(
        List<MspDataBaseAnnotatorSetting> MspDBs,
        List<TextDataBaseAnnotatorSetting> TextDBs,
        MoleculeDataBase? LbmDB,
        string Console,
        Exception? Failure);

    /// <summary>
    /// Reads with the library reader, writing a line to the console before and after, and records what it does. It can
    /// hold one file until a number of others have been read, or delay one file.
    /// </summary>
    private sealed class RecordingReader
    {
        private readonly string? _hold;
        private readonly CountdownEvent? _others;
        private readonly string? _delayFor;
        private readonly TimeSpan _delay;
        private int _running;
        private int _maxConcurrent;

        public RecordingReader(string? holdUntilOthersFinish = null, int others = 0, string? delayFor = null, TimeSpan delay = default)
        {
            _hold = holdUntilOthersFinish;
            _others = holdUntilOthersFinish is null ? null : new CountdownEvent(others);
            _delayFor = delayFor;
            _delay = delay;
        }

        public ConcurrentQueue<string> Started { get; } = new ConcurrentQueue<string>();
        public ConcurrentQueue<string> Finished { get; } = new ConcurrentQueue<string>();
        public ConcurrentQueue<string> Completed => Finished;
        public ConcurrentQueue<string> Events { get; } = new ConcurrentQueue<string>();
        public int MaxConcurrent => _maxConcurrent;

        public List<MoleculeMsReference>? Read(string path, ParameterBase param, out string error)
        {
            Started.Enqueue(path);
            Events.Enqueue("start " + path);
            var running = Interlocked.Increment(ref _running);
            InterlockedMax(ref _maxConcurrent, running);
            try {
                if (path == _hold) {
                    Assert.IsTrue(_others!.Wait(TimeSpan.FromSeconds(60)), "The other files were not read while the first was held.");
                }
                if (path == _delayFor) {
                    Thread.Sleep(_delay);
                }
                Console.WriteLine("reading " + System.IO.Path.GetFileName(path));
                var records = LibraryHandler.ReadMsLibrary(path, param, out error);
                Console.WriteLine("read " + System.IO.Path.GetFileName(path));
                return records;
            }
            finally {
                Interlocked.Decrement(ref _running);
                Events.Enqueue("end " + path);
                Finished.Enqueue(path);
                if (_others is not null && path != _hold && _others.CurrentCount > 0) {
                    _others.Signal();
                }
            }
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int current;
            while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current) {
            }
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MsdialCoreTestAppTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string WriteText(string name, string content)
        {
            var path = System.IO.Path.Combine(Path, name);
            File.WriteAllText(path, content);
            return path;
        }

        public string WriteMsp(string name, string content) => WriteText(name, content);

        public string WriteTextDb(string name)
        {
            return WriteText(name,
                "Name\tMZ\tRT\tAdduct\tInChIKey\tFormula\tSMILES\tOntology\n"
                + "Glucose\t181.0707\t1.5\t[M+H]+\tWQZGKKKJIJFFOK-GASJEMHNSA-N\tC6H12O6\tOCC1OC(O)C(O)C(O)C1O\tHexoses\n"
                + "Glutamate\t148.0604\t2.5\t[M+H]+\tWHUUTDBJXJRKMK-VKHMYHEASA-N\tC5H9NO4\tNC(CCC(O)=O)C(O)=O\tAmino acids\n");
        }

        public string WriteLbm2(string name)
        {
            var path = System.IO.Path.Combine(Path, name);
            var records = Enumerable.Range(0, 3).Select(i => new MoleculeMsReference {
                ScanID = i,
                Name = $"Lipid {i}",
                PrecursorMz = 700 + i,
                AdductType = AdductIon.GetAdductIon("[M+H]+"),
                IonMode = IonMode.Positive,
                CompoundClass = "Others",
                Spectrum = new List<SpectrumPeak> { new SpectrumPeak(184.07, 999), new SpectrumPeak(500 + i, 100) },
            }).ToList();
            MoleculeMsRefMethods.SaveMspToFile(records, path);
            return path;
        }

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
