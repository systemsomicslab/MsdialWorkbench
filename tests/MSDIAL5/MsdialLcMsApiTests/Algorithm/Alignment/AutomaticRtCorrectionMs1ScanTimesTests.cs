using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests;

/// <summary>
/// The MS1 scan times the per-file processing keeps for the automatic alignment RT correction in
/// Automatic mode: the reading made from them is the one <see cref="AutomaticAlignmentRtCorrectionWorkflow.ReadRawFile"/>
/// makes, the correction built from them is the one built by reading every file, and a correction
/// that fails on a file's raw data fails the same way, with the same audit.
/// </summary>
[TestClass]
public sealed class AutomaticRtCorrectionMs1ScanTimesTests
{
    private static readonly IReadOnlyList<MoleculeMsReference> NoAnchors = Array.Empty<MoleculeMsReference>();
    private static readonly double[] PeakRts = { 1.5d, 3d, 4.5d, 6d, 7.5d, 9d, 10.5d };

    private string _scratch = null!;

    [TestInitialize]
    public void Initialize() {
        _scratch = Path.Combine(Path.GetTempPath(), "msdial-rt-scan-times-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_scratch);
    }

    [TestCleanup]
    public void Cleanup() {
        if (Directory.Exists(_scratch)) {
            Directory.Delete(_scratch, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(IonMode.Positive)]
    [DataRow(IonMode.Negative)]
    public void TheReadingFromTheKeptTimesIsTheReadingOfTheRawData(IonMode ionMode) {
        var parameter = Parameter(ionMode);
        var file = NewFile(0, "s1", AnalysisFileType.Sample, 1);
        var times = new AutomaticRtCorrectionMs1ScanTimes();

        // Each provider gets spectra of its own: a provider normalizes the spectra it is given.
        times.Capture(file, new StandardDataProvider(Spectra(0.021d)), ionMode);
        var kept = times.TryRead(file, parameter, NoAnchors);
        var read = AutomaticAlignmentRtCorrectionWorkflow.ReadRawFile(file, new StandardDataProvider(Spectra(0.021d)), parameter, NoAnchors);

        Assert.IsNotNull(kept);
        Assert.AreEqual(1, times.Count);
        AssertSameReading(read, kept);
        // The spectra hold MS2 scans, scans of the other polarity, a scan without an MS level
        // (MS1 once normalized), a NaN time and two scans out of time order: none of it is lost.
        Assert.IsTrue(read.CycleProfile.ScanCount > 40, read.CycleProfile.ScanCount.ToString());
        Assert.IsTrue(read.CycleProfile.CycleTime > 0d);
    }

    [TestMethod]
    public void TheFileIsReadWhenTheKeptTimesCannotStandForItsRawData() {
        var parameter = Parameter(IonMode.Positive);
        var file = NewFile(0, "s1", AnalysisFileType.Sample, 1);
        var times = new AutomaticRtCorrectionMs1ScanTimes();
        Assert.IsNull(times.TryRead(file, parameter, NoAnchors), "nothing kept");

        times.Capture(file, new StandardDataProvider(Spectra(0.021d)), IonMode.Positive);
        Assert.IsNotNull(times.TryRead(file, parameter, NoAnchors));

        var anchor = new MoleculeMsReference { Name = "IS1", PrecursorMz = 200d, ChromXs = new ChromXs(5d), IsTargetMolecule = true };
        Assert.IsNull(times.TryRead(file, parameter, new[] { anchor }), "user anchors are detected on the raw data");

        var sameId = NewFile(0, "s1", AnalysisFileType.Sample, 1);
        Assert.IsNull(times.TryRead(sameId, parameter, NoAnchors), "another file object with the same ID");

        var negative = Parameter(IonMode.Negative);
        Assert.IsNull(times.TryRead(file, negative, NoAnchors), "the times of the other polarity");

        var path = file.AnalysisFilePath;
        file.AnalysisFilePath = path + ".moved";
        File.Move(path, file.AnalysisFilePath);
        Assert.IsNull(times.TryRead(file, parameter, NoAnchors), "the file has another path");
        File.Move(file.AnalysisFilePath, path);
        file.AnalysisFilePath = path;
        Assert.IsNotNull(times.TryRead(file, parameter, NoAnchors));

        File.Delete(path);
        Assert.IsNull(times.TryRead(file, parameter, NoAnchors), "the raw data is gone");

        // A raw data folder (Agilent .d, Waters .raw) is raw data too.
        var folder = NewFile(1, "s2", AnalysisFileType.Sample, 2);
        File.Delete(folder.AnalysisFilePath);
        folder.AnalysisFilePath = Path.Combine(_scratch, "s2.d");
        Directory.CreateDirectory(folder.AnalysisFilePath);
        times.Capture(folder, new StandardDataProvider(Spectra(0.021d)), IonMode.Positive);
        Assert.IsNotNull(times.TryRead(folder, parameter, NoAnchors));
    }

    [TestMethod]
    public void TheCorrectionFromTheKeptTimesIsTheCorrectionFromReadingEveryFile() {
        var (files, peaks, parameter) = Batch();
        var times = Capture(files, parameter);

        var baseReads = new List<int>();
        var headReads = new List<int>();
        var expected = RunWorkflow(files, peaks, parameter, Reader(parameter, baseReads), "base");
        var actual = RunWorkflow(files, peaks, parameter, HeadReader(times, parameter, Reader(parameter, headReads)), "head");

        Assert.IsNotNull(expected.Result, string.Join("\n", expected.Lines));
        Assert.IsNotNull(actual.Result);
        CollectionAssert.AreEqual(files.Select(file => file.AnalysisFileId).ToArray(), baseReads.ToArray());
        Assert.AreEqual(0, headReads.Count, "no file is read again");
        CollectionAssert.AreEqual(expected.Lines, actual.Lines);
        AssertSameAudit(expected.Audit, actual.Audit);
        Assert.AreEqual(expected.Result!.Correction.ReferenceFileId, actual.Result!.Correction.ReferenceFileId);
        foreach (var file in files) {
            foreach (var rt in new[] { 0.5d, 2d, 5.25d, 8d, 11d }) {
                Assert.AreEqual(expected.Result.Correction.Correct(file.AnalysisFileId, rt), actual.Result.Correction.Correct(file.AnalysisFileId, rt));
            }
        }
        // The summary carries each file's own scan interval, read from the kept times.
        var summary = File.ReadAllLines(Path.Combine(actual.Audit, AutomaticAlignmentRetentionTimeCorrectionResult.SummaryFileName));
        var column = Array.IndexOf(summary[0].Split('\t'), "Estimated scan interval (min)");
        var intervals = summary.Skip(1).Where(line => line.Length > 0)
            .Select(line => double.Parse(line.Split('\t')[column], System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
        Assert.AreEqual(files.Count, intervals.Length);
        Assert.AreEqual(files.Count, intervals.Select(interval => Math.Round(interval, 6)).Distinct().Count(), string.Join(", ", intervals));
        Assert.IsTrue(intervals.All(interval => interval > 0.0205d && interval < 0.0245d), string.Join(", ", intervals));
    }

    // A raw file gone between the per-file processing and the correction, at each position: the
    // correction reads it as it read it before and fails on it as before, having read the files
    // before it, with the same message and the same (empty) audit folder.
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void ARawFileGoneAtPositionJFailsTheCorrectionAsReadingEveryFileDoes(int j) {
        var (files, peaks, parameter) = Batch();
        var times = Capture(files, parameter);
        File.Delete(files[j].AnalysisFilePath);

        var baseReads = new List<int>();
        var headReads = new List<int>();
        var expected = RunWorkflow(files, peaks, parameter, Reader(parameter, baseReads), "base");
        var actual = RunWorkflow(files, peaks, parameter, HeadReader(times, parameter, Reader(parameter, headReads)), "head");

        Assert.IsNull(expected.Result);
        Assert.IsNull(actual.Result);
        CollectionAssert.AreEqual(files.Take(j + 1).Select(file => file.AnalysisFileId).ToArray(), baseReads.ToArray());
        CollectionAssert.AreEqual(new[] { files[j].AnalysisFileId }, headReads.ToArray(), "only the file that is gone is read");
        CollectionAssert.AreEqual(expected.Lines, actual.Lines);
        StringAssert.Contains(expected.Lines.Single(line => line.IsError).Line, $"Loading {files[j].AnalysisFilePath} failed.");
        AssertSameAudit(expected.Audit, actual.Audit);

        // Below the workflow: the same exception, of the same type.
        var baseError = Assert.ThrowsException<AggregateException>(() => BuildCorrection(files, peaks, parameter, Reader(parameter, new List<int>())));
        var headError = Assert.ThrowsException<AggregateException>(() => BuildCorrection(files, peaks, parameter, HeadReader(times, parameter, Reader(parameter, new List<int>()))));
        Assert.AreEqual(baseError.Message, headError.Message);
        Assert.IsInstanceOfType(baseError.GetBaseException(), typeof(FileLoadException));
        Assert.IsInstanceOfType(headError.GetBaseException(), typeof(FileLoadException));
    }

    // A file the correction reads nothing from, at each position: the partial audit holds what
    // was read before it, the scan intervals of the files whose times were kept included, as the
    // audit of reading every file holds it.
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void AFileReadAsNothingAtPositionJWritesThePartialAuditOfReadingEveryFile(int j) {
        var (files, peaks, parameter) = Batch();
        var times = Capture(files.Where((_, index) => index != j).ToList(), parameter);
        Func<AnalysisFileBean, IReadOnlyList<MoleculeMsReference>, AutomaticRtCorrectionRawFileReading> NothingAtJ(List<int> reads) {
            var reader = Reader(parameter, reads);
            return (file, anchors) => file.AnalysisFileId == files[j].AnalysisFileId ? null! : reader(file, anchors);
        }

        var baseReads = new List<int>();
        var headReads = new List<int>();
        var expected = RunWorkflow(files, peaks, parameter, NothingAtJ(baseReads), "base");
        var actual = RunWorkflow(files, peaks, parameter, HeadReader(times, parameter, NothingAtJ(headReads)), "head");

        Assert.IsNull(expected.Result);
        Assert.IsNull(actual.Result);
        Assert.AreEqual(j, baseReads.Count);
        Assert.AreEqual(0, headReads.Count);
        CollectionAssert.AreEqual(expected.Lines, actual.Lines);
        StringAssert.Contains(expected.Lines.First(line => line.IsError).Line, $"read nothing from the raw data of {files[j].AnalysisFileName}");
        Assert.IsTrue(File.Exists(Path.Combine(expected.Audit, AutomaticAlignmentRetentionTimeCorrectionResult.SummaryFileName)), "the partial audit is written");
        AssertSameAudit(expected.Audit, actual.Audit);

        var baseError = Assert.ThrowsException<AutomaticRtCorrectionFailedException>(() => BuildCorrection(files, peaks, parameter, NothingAtJ(new List<int>())));
        var headError = Assert.ThrowsException<AutomaticRtCorrectionFailedException>(() => BuildCorrection(files, peaks, parameter, HeadReader(times, parameter, NothingAtJ(new List<int>()))));
        Assert.AreEqual(baseError.Message, headError.Message);
        Assert.AreEqual(baseError.InnerException!.GetType(), headError.InnerException!.GetType());
        CollectionAssert.AreEqual(
            baseError.PartialAudit.Files.Select(file => file.EstimatedScanInterval).ToArray(),
            headError.PartialAudit.Files.Select(file => file.EstimatedScanInterval).ToArray());
    }

    private (List<AnalysisFileBean> Files, Dictionary<int, List<ChromatogramPeakFeature>> Peaks, MsdialLcmsParameter Parameter) Batch() {
        var files = new List<AnalysisFileBean> {
            NewFile(0, "early", AnalysisFileType.Sample, 1),
            NewFile(1, "middle", AnalysisFileType.QC, 2),
            NewFile(3, "blank", AnalysisFileType.Blank, 3),
            NewFile(2, "late", AnalysisFileType.Sample, 4),
        };
        var peaks = new Dictionary<int, List<ChromatogramPeakFeature>> {
            [0] = Peaks(-0.2d),
            [1] = Peaks(0d),
            [2] = Peaks(0.2d),
            [3] = new List<ChromatogramPeakFeature>(),
        };
        return (files, peaks, Parameter(IonMode.Positive));
    }

    private static AutomaticRtCorrectionMs1ScanTimes Capture(IEnumerable<AnalysisFileBean> files, MsdialLcmsParameter parameter) {
        var times = new AutomaticRtCorrectionMs1ScanTimes();
        foreach (var file in files) {
            times.Capture(file, new StandardDataProvider(Spectra(CycleOf(file))), parameter.IonMode);
        }
        return times;
    }

    // Each file's own MS1 cycle, so that each file's scan interval in the audit is its own.
    private static double CycleOf(AnalysisFileBean file) => 0.021d + 0.001d * file.AnalysisFileId;

    // Reads a file's raw data as the Console does, through a fresh provider each time; a file whose
    // raw data is gone fails as StandardDataProvider fails on it, inside the provider's task.
    private static Func<AnalysisFileBean, IReadOnlyList<MoleculeMsReference>, AutomaticRtCorrectionRawFileReading> Reader(MsdialLcmsParameter parameter, List<int> reads) {
        return (file, anchors) => {
            reads.Add(file.AnalysisFileId);
            IDataProvider provider = File.Exists(file.AnalysisFilePath)
                ? new StandardDataProvider(Spectra(CycleOf(file)))
                : new UnreadableProvider(file.AnalysisFilePath);
            return AutomaticAlignmentRtCorrectionWorkflow.ReadRawFile(file, provider, parameter, anchors);
        };
    }

    // The Console's reader: the kept times when they stand for the file, otherwise the read.
    private static Func<AnalysisFileBean, IReadOnlyList<MoleculeMsReference>, AutomaticRtCorrectionRawFileReading> HeadReader(
        AutomaticRtCorrectionMs1ScanTimes times,
        MsdialLcmsParameter parameter,
        Func<AnalysisFileBean, IReadOnlyList<MoleculeMsReference>, AutomaticRtCorrectionRawFileReading> read) {
        return (file, anchors) => times.TryRead(file, parameter, anchors) ?? read(file, anchors);
    }

    private (AutomaticAlignmentRetentionTimeCorrectionResult? Result, List<(bool IsError, string Line)> Lines, string Audit) RunWorkflow(
        IReadOnlyList<AnalysisFileBean> files,
        Dictionary<int, List<ChromatogramPeakFeature>> peaks,
        MsdialLcmsParameter parameter,
        Func<AnalysisFileBean, IReadOnlyList<MoleculeMsReference>, AutomaticRtCorrectionRawFileReading> reader,
        string name) {
        var audit = Path.Combine(_scratch, "audit-" + name);
        Directory.CreateDirectory(audit);
        var reporter = new CollectingAutomaticRtCorrectionReporter();
        var result = AutomaticAlignmentRtCorrectionWorkflow.Build(
            files, parameter, AutomaticRtCorrectionInputs.None, audit, file => peaks[file.AnalysisFileId], reader, "Run", reporter);
        return (result, reporter.Lines.ToList(), audit);
    }

    private static AutomaticAlignmentRetentionTimeCorrectionResult BuildCorrection(
        IReadOnlyList<AnalysisFileBean> files,
        Dictionary<int, List<ChromatogramPeakFeature>> peaks,
        MsdialLcmsParameter parameter,
        Func<AnalysisFileBean, IReadOnlyList<MoleculeMsReference>, AutomaticRtCorrectionRawFileReading> reader) {
        return AutomaticAlignmentRetentionTimeCorrection.Build(
            files, parameter.AlignmentBaseParam.AutomaticRtCorrection, parameter.Ms1AlignmentTolerance, file => peaks[file.AnalysisFileId], NoAnchors, reader);
    }

    private static void AssertSameAudit(string expectedFolder, string actualFolder) {
        var expected = Directory.GetFiles(expectedFolder).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        var actual = Directory.GetFiles(actualFolder).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(expected, actual);
        foreach (var name in expected) {
            CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(expectedFolder, name!)), File.ReadAllBytes(Path.Combine(actualFolder, name!)), name);
        }
    }

    private static void AssertSameReading(AutomaticRtCorrectionRawFileReading expected, AutomaticRtCorrectionRawFileReading? actual) {
        Assert.IsNotNull(actual);
        CollectionAssert.AreEqual(Bits(expected.CycleProfile), Bits(actual!.CycleProfile));
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.CycleProfile.CycleTime), BitConverter.DoubleToInt64Bits(actual.CycleProfile.CycleTime));
        Assert.AreEqual(expected.UserAnchorObservations.Count, actual.UserAnchorObservations.Count);
        Assert.AreEqual(expected.UserAnchorDetectionNotes?.Count, actual.UserAnchorDetectionNotes?.Count);
    }

    // The profile's sorted scan times, bit for bit.
    private static long[] Bits(Ms1CycleProfile profile) {
        var field = typeof(Ms1CycleProfile).GetField("_times", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Ms1CycleProfile._times not found");
        return ((double[])field.GetValue(profile)!).Select(BitConverter.DoubleToInt64Bits).ToArray();
    }

    private static MsdialLcmsParameter Parameter(IonMode ionMode) {
        var parameter = new MsdialLcmsParameter { IonMode = ionMode };
        var correction = parameter.AlignmentBaseParam.AutomaticRtCorrection;
        correction.Execute = true;
        correction.AnchorMode = AutomaticRtCorrectionAnchorMode.Automatic;
        correction.RtBinWidth = 0.5f;
        correction.MatchRtTolerance = 0.5f;
        correction.MinimumAnchorCount = 3;
        correction.MaximumAnchorCount = 10;
        correction.MinimumSampleCoverage = 0.66f;
        correction.IntensityQuantile = 0f;
        correction.MaximumPeakWidthQuantile = 1f;
        correction.MinimumSignalToNoise = 3f;
        correction.ReferenceCentralityWeight = 0.9f;
        correction.InterpolateBlankByAnalyticalOrder = true;
        return parameter;
    }

    private AnalysisFileBean NewFile(int id, string name, AnalysisFileType type, int order) {
        var path = Path.Combine(_scratch, name + ".mzML");
        File.WriteAllText(path, string.Empty);
        return new AnalysisFileBean {
            AnalysisFileId = id,
            AnalysisFileName = name,
            AnalysisFilePath = path,
            AnalysisFileType = type,
            AnalysisFileAnalyticalOrder = order,
            AnalysisBatch = 1,
        };
    }

    // A DDA run: MS1 scans 0.005 min apart and nothing else for the first minute, then an MS1 scan
    // every `cycle` with five MS2 scans after it, to 12 min. A negative-polarity MS1 scan every
    // tenth cycle, one scan with no MS level (MS1, once the provider normalizes it), one MS1 scan
    // with a NaN time and two MS1 scans out of time order.
    private static List<RawSpectrum> Spectra(double cycle) {
        var spectra = new List<RawSpectrum>();
        void Add(int msLevel, ScanPolarity polarity, double rt) {
            spectra.Add(new RawSpectrum { Index = spectra.Count, ScanNumber = spectra.Count, MsLevel = msLevel, ScanPolarity = polarity, ScanStartTime = rt });
        }
        for (var scan = 0; scan * 0.005d < 1d; scan++) {
            Add(1, ScanPolarity.Positive, scan * 0.005d);
        }
        var cycles = 0;
        for (var rt = 1d; rt <= 12d; rt += cycle, cycles++) {
            Add(1, ScanPolarity.Positive, rt);
            for (var ms2 = 1; ms2 <= 5; ms2++) {
                Add(2, ScanPolarity.Positive, rt + ms2 * cycle / 6d);
            }
            if (cycles % 10 == 0) {
                Add(1, ScanPolarity.Negative, rt + cycle / 12d);
            }
        }
        Add(0, ScanPolarity.Positive, 12.5d);
        Add(1, ScanPolarity.Positive, double.NaN);
        var ms1 = spectra.Where(spectrum => spectrum.MsLevel == 1 && spectrum.ScanPolarity == ScanPolarity.Positive && spectrum.ScanStartTime > 5d).ToList();
        (ms1[3].ScanStartTime, ms1[7].ScanStartTime) = (ms1[7].ScanStartTime, ms1[3].ScanStartTime);
        return spectra;
    }

    private static List<ChromatogramPeakFeature> Peaks(double shift) {
        return PeakRts.Select((rt, index) => Peak(index, 100d + 50d * index, rt + shift, 10000d + 1000d * index)).ToList();
    }

    private static ChromatogramPeakFeature Peak(int id, double mz, double rt, double height) {
        return new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
            ChromXsLeft = new ChromXs(rt - 0.05d, ChromXType.RT, ChromXUnit.Min),
            ChromXsTop = new ChromXs(rt, ChromXType.RT, ChromXUnit.Min),
            ChromXsRight = new ChromXs(rt + 0.05d, ChromXType.RT, ChromXUnit.Min),
            PeakHeightLeft = height * 0.1d,
            PeakHeightTop = height,
            PeakHeightRight = height * 0.1d,
            Mass = mz,
        }) {
            PeakID = id,
            MasterPeakID = id,
            PeakShape = new ChromatogramPeakShape {
                SignalToNoise = 20f,
                GaussianSimilarityValue = 0.95f,
                IdealSlopeValue = 0.95f,
                SymmetryValue = 0.95f,
            },
        };
    }

    // What StandardDataProvider gives for a file it cannot load: LoadMsSpectrums, called while the
    // decode still retries, ends in the FileLoadException LoadMeasurementAsync throws once its
    // retries are spent, wrapped by Task.Result.
    private sealed class UnreadableProvider : BaseDataProvider
    {
        private readonly string _path;

        public UnreadableProvider(string path) : base(Array.Empty<RawSpectrum>()) {
            _path = path;
        }

        public override ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() {
            throw new AggregateException(new FileLoadException($"Loading {_path} failed."));
        }
    }
}
