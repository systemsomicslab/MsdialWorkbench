using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.Parser;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.Algorithm.Alignment;
using CompMs.MsdialLcMsApi.DataObj;
using CompMs.MsdialLcMsApi.Process;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// The MS1 scan times the per-file processing keeps for the automatic alignment RT correction in
/// Automatic mode, on mzML files read by the raw data reader: what <see cref="FileProcess"/> keeps
/// is what a fresh read of the file gives, the correction made from it is the one made by reading
/// every file, a raw file gone before the correction fails it as before, and a Console run that
/// recalibrates its files writes the scan intervals a fresh read gives.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class AutomaticRtCorrectionMs1ScanTimesTests
{
    private static readonly IReadOnlyList<MoleculeMsReference> NoAnchors = Array.Empty<MoleculeMsReference>();

    private static readonly (double Mz, double Rt, double Height)[] Compounds =
    {
        (150.1, 1.5, 100000d), (205.15, 2.6, 80000d), (250.2, 3d, 100000d), (305.15, 5.25, 100000d), (350.3, 4.5, 100000d),
        (450.4, 6d, 100000d), (520.45, 6.9, 90000d), (550.5, 7.5, 100000d), (650.6, 9d, 100000d),
    };

    private static readonly (double Lower, double Upper)[] Windows = { (100d, 300d), (300d, 500d), (500d, 700d) };

    [TestMethod]
    public async Task FileProcessKeepsTheTimesOfAFreshRead_TheCorrectionFromThemIsTheCorrectionFromReadingEveryFile()
    {
        using var directory = new ScratchDirectory();
        var (files, storage) = Prepare(directory);
        var parameter = storage.MsdialLcmsParameter;
        var times = await ProcessAsync(files, storage);

        var factory = new StandardDataProviderFactory(1, false);
        foreach (var file in files) {
            var kept = times.TryRead(file, parameter, NoAnchors);
            var read = AutomaticAlignmentRtCorrectionWorkflow.ReadRawFile(file, factory.Create(file), parameter, NoAnchors);
            Assert.IsNotNull(kept, file.AnalysisFileName);
            CollectionAssert.AreEqual(Bits(read.CycleProfile), Bits(kept!.CycleProfile), file.AnalysisFileName);
            Assert.AreEqual(read.CycleProfile.ScanCount, kept.CycleProfile.ScanCount);
            Assert.IsTrue(read.CycleProfile.ScanCount > 400, $"{file.AnalysisFileName}: the MS1 scans only, {read.CycleProfile.ScanCount}");
        }

        var baseReads = new List<int>();
        var headReads = new List<int>();
        var expected = RunWorkflow(directory, files, parameter, Reader(parameter, baseReads), "base");
        var actual = RunWorkflow(directory, files, parameter, HeadReader(times, parameter, Reader(parameter, headReads)), "head");

        Assert.IsNotNull(expected.Result, string.Join("\n", expected.Lines));
        Assert.IsNotNull(actual.Result);
        Assert.AreEqual(files.Count, baseReads.Count);
        Assert.AreEqual(0, headReads.Count, "no file is read again");
        CollectionAssert.AreEqual(expected.Lines, actual.Lines);
        AssertSameAudit(expected.Audit, actual.Audit);
    }

    // The mzML file at position j removed after the per-file processing: the correction reads it
    // through the raw data reader as before, and fails on it as before, with the same report and
    // no audit.
    [TestMethod]
    public async Task ARawFileGoneBeforeTheCorrectionFailsItAsReadingEveryFileDoes()
    {
        const int j = 2;
        using var directory = new ScratchDirectory();
        var (files, storage) = Prepare(directory);
        var parameter = storage.MsdialLcmsParameter;
        var times = await ProcessAsync(files, storage);
        File.Delete(files[j].AnalysisFilePath);

        var baseReads = new List<int>();
        var headReads = new List<int>();
        var expected = RunWorkflow(directory, files, parameter, Reader(parameter, baseReads), "base");
        var actual = RunWorkflow(directory, files, parameter, HeadReader(times, parameter, Reader(parameter, headReads)), "head");

        Assert.IsNull(expected.Result);
        Assert.IsNull(actual.Result);
        CollectionAssert.AreEqual(files.Take(j + 1).Select(file => file.AnalysisFileId).ToArray(), baseReads.ToArray());
        CollectionAssert.AreEqual(new[] { files[j].AnalysisFileId }, headReads.ToArray(), "only the file that is gone is read");
        CollectionAssert.AreEqual(expected.Lines, actual.Lines);
        StringAssert.Contains(expected.Lines.Single(line => line.IsError).Line, $"Loading {files[j].AnalysisFilePath} failed.");
        AssertSameAudit(expected.Audit, actual.Audit);
    }

    // The Console in Automatic mode with the mass recalibration on: each file is read again
    // recalibrated, and the scan times are kept from that reading. The audit's scan intervals,
    // and each anchor's MS1 cycle, are those of a fresh read of the file.
    [TestMethod]
    public void ConsoleRunWithRecalibration_WritesTheScanIntervalsOfAFreshRead()
    {
        using var directory = new ScratchDirectory();
        var input = directory.Folder("raw");
        var output = directory.Folder("output");
        var compounds = RecalibrationCompounds.Select(compound => (ProtonatedMz(compound.Formula), compound.Rt, compound.Height)).ToList();
        var fragments = compounds.Select(compound => (IReadOnlyList<(double, double)>)Fragments(compound.Item1)).ToList();
        foreach (var (name, shift, cycle) in new[] { ("s1", 0d, 0.02d), ("s2", 0.1d, 0.021d), ("s3", -0.1d, 0.019d) }) {
            SyntheticLcmsMzml.WriteSwath(
                Path.Combine(input, name + ".mzML"),
                compounds.Select(compound => (compound.Item1, compound.Rt + shift, compound.Height)).ToList(),
                RecalibrationWindows, -25d, cycle: cycle, ms1ShiftPpm: 8d, fragments: fragments);
        }
        var library = directory.File("computed.msp", Library());
        var annotators = directory.File("msp_annotators.tsv",
            "annotator_id\tmsp_file_path\tlibrary_kind\tms1_tolerance\tms2_tolerance\n"
            + $"Computed\t{library}\tpredicted\t0.001\t0.002\n");
        var methodFile = directory.File(
            "method.txt",
            $"""
            Ion mode: Positive
            MSP annotator settings file path: {annotators}
            Number of threads: 2
            Mass recalibration: True
            Execute automatic RT correction for alignment: True
            Together with alignment: True
            Automatic RT correction intensity quantile: 0
            Automatic RT correction maximum peak width quantile: 1

            """);

        var (result, stdout, stderr) = RunLcms(input, output, methodFile);

        Assert.AreEqual(0, result, stderr + stdout);
        StringAssert.Contains(stdout, "Mass recalibration: 3 of 3 file(s) recalibrated");
        var profiles = new[] { "s1", "s2", "s3" }.ToDictionary(
            name => name,
            name => Ms1CycleProfile.FromSpectra(
                new StandardDataProviderFactory(5, false).Create(new AnalysisFileBean { AnalysisFilePath = Path.Combine(input, name + ".mzML") }).LoadMsSpectrums(),
                IonMode.Positive));
        var summary = ReadTsv(Path.Combine(output, AutomaticAlignmentRetentionTimeCorrectionResult.SummaryFileName));
        Assert.AreEqual(3, summary.Count);
        foreach (var row in summary) {
            Assert.AreEqual(profiles[row["File name"]].CycleTime.ToString("G17", CultureInfo.InvariantCulture), row["Estimated scan interval (min)"], row["File name"]);
        }
        var anchors = ReadTsv(Path.Combine(output, AutomaticAlignmentRetentionTimeCorrectionResult.AnchorsFileName))
            .Where(row => row["MS1 cycle at anchor (min)"].Length > 0 && row["Original RT (min)"].Length > 0)
            .ToList();
        Assert.IsTrue(anchors.Count >= 9, $"{anchors.Count} anchors with an MS1 cycle");
        var fileNames = summary.ToDictionary(row => row["File ID"], row => row["File name"]);
        foreach (var anchor in anchors) {
            var profile = profiles[fileNames[anchor["File ID"]]];
            var rt = double.Parse(anchor["Original RT (min)"], CultureInfo.InvariantCulture);
            Assert.AreEqual(profile.CycleTimeAt(rt).ToString("G17", CultureInfo.InvariantCulture), anchor["MS1 cycle at anchor (min)"]);
        }
    }

    private static (List<AnalysisFileBean> Files, MsdialLcmsDataStorage Storage) Prepare(ScratchDirectory directory)
    {
        var input = directory.Folder("raw");
        var files = new List<AnalysisFileBean>();
        foreach (var (name, shift, cycle) in new[] { ("s1", 0d, 0.02d), ("s2", 0.08d, 0.021d), ("s3", -0.06d, 0.019d), ("s4", 0.04d, 0.0205d) }) {
            var path = Path.Combine(input, name + ".mzML");
            SyntheticLcmsMzml.WriteSwath(path, Compounds.Select(compound => (compound.Mz, compound.Rt + shift, compound.Height)).ToList(), Windows, 0d, cycle: cycle, end: 12d);
            files.Add(new AnalysisFileBean {
                AnalysisFileId = files.Count,
                AnalysisFileName = name,
                AnalysisFilePath = path,
                AnalysisFileType = AnalysisFileType.Sample,
                AnalysisFileAnalyticalOrder = files.Count + 1,
                AnalysisBatch = 1,
                AcquisitionType = AcquisitionType.DDA,
                PeakAreaBeanInformationFilePath = Path.Combine(input, name + ".pai2"),
                DeconvolutionFilePath = Path.Combine(input, name + ".dcl"),
            });
        }
        var parameter = new MsdialLcmsParameter { IonMode = IonMode.Positive, MachineCategory = MachineCategory.LCMS, MinimumAmplitude = 1000d, };
        var correction = parameter.AlignmentBaseParam.AutomaticRtCorrection;
        correction.Execute = true;
        correction.AnchorMode = AutomaticRtCorrectionAnchorMode.Automatic;
        correction.IntensityQuantile = 0f;
        correction.MaximumPeakWidthQuantile = 1f;
        var storage = new MsdialLcmsDataStorage { MsdialLcmsParameter = parameter, DataBases = DataBaseStorage.CreateEmpty(), AnalysisFiles = files, };
        return (files, storage);
    }

    private static async Task<AutomaticRtCorrectionMs1ScanTimes> ProcessAsync(IReadOnlyList<AnalysisFileBean> files, MsdialLcmsDataStorage storage)
    {
        var times = new AutomaticRtCorrectionMs1ScanTimes();
        var process = new FileProcess(new StandardDataProviderFactory(5, false), storage, new NoAnnotation(), FacadeMatchResultEvaluator.FromDataBases(storage.DataBases)) {
            Ms1ScanTimes = times,
        };
        foreach (var file in files) {
            await process.RunAsync(file, ProcessOption.All, null);
        }
        Assert.AreEqual(files.Count, times.Count);
        return times;
    }

    // Reads a file as the Console did before the times were kept: a fresh provider each time.
    private static Func<AnalysisFileBean, IReadOnlyList<MoleculeMsReference>, AutomaticRtCorrectionRawFileReading> Reader(MsdialLcmsParameter parameter, List<int> reads)
    {
        var factory = new StandardDataProviderFactory(1, false);
        return (file, anchors) => {
            reads.Add(file.AnalysisFileId);
            return AutomaticAlignmentRtCorrectionWorkflow.ReadRawFile(file, factory.Create(file), parameter, anchors);
        };
    }

    // The Console's reader: the kept times when they stand for the file, otherwise the read.
    private static Func<AnalysisFileBean, IReadOnlyList<MoleculeMsReference>, AutomaticRtCorrectionRawFileReading> HeadReader(
        AutomaticRtCorrectionMs1ScanTimes times,
        MsdialLcmsParameter parameter,
        Func<AnalysisFileBean, IReadOnlyList<MoleculeMsReference>, AutomaticRtCorrectionRawFileReading> read)
    {
        return (file, anchors) => times.TryRead(file, parameter, anchors) ?? read(file, anchors);
    }

    private static (AutomaticAlignmentRetentionTimeCorrectionResult? Result, List<(bool IsError, string Line)> Lines, string Audit) RunWorkflow(
        ScratchDirectory directory,
        IReadOnlyList<AnalysisFileBean> files,
        MsdialLcmsParameter parameter,
        Func<AnalysisFileBean, IReadOnlyList<MoleculeMsReference>, AutomaticRtCorrectionRawFileReading> reader,
        string name)
    {
        var audit = directory.Folder("audit-" + name);
        var reporter = new CollectingAutomaticRtCorrectionReporter();
        var result = AutomaticAlignmentRtCorrectionWorkflow.Build(
            files,
            parameter,
            AutomaticRtCorrectionInputs.None,
            audit,
            file => MsdialPeakSerializer.LoadChromatogramPeakFeatures(file.PeakAreaBeanInformationFilePath),
            reader,
            "Run",
            reporter);
        return (result, reporter.Lines.ToList(), audit);
    }

    private static void AssertSameAudit(string expectedFolder, string actualFolder)
    {
        var expected = Directory.GetFiles(expectedFolder).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        var actual = Directory.GetFiles(actualFolder).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(expected, actual);
        foreach (var name in expected) {
            CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(expectedFolder, name!)), File.ReadAllBytes(Path.Combine(actualFolder, name!)), name);
        }
    }

    // The profile's sorted scan times, bit for bit.
    private static long[] Bits(Ms1CycleProfile profile)
    {
        var field = typeof(Ms1CycleProfile).GetField("_times", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Ms1CycleProfile._times not found");
        return ((double[])field.GetValue(profile)!).Select(BitConverter.DoubleToInt64Bits).ToArray();
    }

    // As MassRecalibrationTests: compounds whose [M+H]+ and fragments a computed library records,
    // searched with windows narrower than the error the files are written with.
    private static readonly (string Name, string Formula, double Rt, double Height)[] RecalibrationCompounds =
    {
        ("Phenylalanine", "C9H11NO2", 1.0d, 200000d),
        ("Caffeine", "C8H10N4O2", 1.7d, 160000d),
        ("Adenosine", "C10H13N5O4", 2.4d, 150000d),
        ("Chlorogenic acid", "C16H18O9", 3.1d, 300000d),
        ("Cholic acid", "C24H40O5", 3.8d, 140000d),
        ("Kaempferol 3-glucoside", "C21H20O11", 4.5d, 120000d),
        ("Compound 565", "C26H28O14", 5.2d, 250000d),
        ("Rutin", "C27H30O16", 5.9d, 170000d),
        ("Compound 625", "C28H32O16", 6.6d, 180000d),
        ("PE 36:2", "C41H78NO8P", 7.3d, 400000d),
        ("PC 34:1", "C42H82NO8P", 8.0d, 260000d),
        ("PC 36:2", "C44H84NO8P", 8.7d, 220000d),
    };

    private static readonly (double Fraction, double Relative)[] FragmentShape = { (0.4d, 0.6d), (0.6d, 1.0d), (0.8d, 0.3d) };

    private static readonly (double Lower, double Upper)[] RecalibrationWindows = { (100d, 300d), (300d, 500d), (500d, 700d), (700d, 900d) };

    private static double ProtonatedMz(string formula)
    {
        return AdductIon.GetAdductIon("[M+H]+").ConvertToMz(FormulaStringParcer.OrganicElementsReader(formula).Mass);
    }

    private static List<(double Mz, double Relative)> Fragments(double precursorMz)
    {
        return FragmentShape.Select(shape => (Math.Round(shape.Fraction * precursorMz, 5), shape.Relative)).ToList();
    }

    private static string Library()
    {
        var text = new StringBuilder();
        foreach (var compound in RecalibrationCompounds) {
            var mz = ProtonatedMz(compound.Formula);
            text.Append("NAME: ").AppendLine(compound.Name);
            text.Append("PRECURSORMZ: ").AppendLine(mz.ToString("0.00000", CultureInfo.InvariantCulture));
            text.AppendLine("PRECURSORTYPE: [M+H]+");
            text.Append("FORMULA: ").AppendLine(compound.Formula);
            text.AppendLine("IONMODE: Positive");
            text.AppendLine($"Num Peaks: {FragmentShape.Length}");
            foreach (var (fragment, relative) in Fragments(mz)) {
                text.AppendLine($"{fragment.ToString("0.00000", CultureInfo.InvariantCulture)}\t{(relative * 1000d).ToString("0", CultureInfo.InvariantCulture)}");
            }
            text.AppendLine();
        }
        return text.ToString();
    }

    private static (int Result, string Output, string Error) RunLcms(string input, string output, string methodFile)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        try {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            var result = new LcmsProcess().Run(input, output, methodFile, isProjectSaved: false, targetMz: -1f, acquisitionType: AcquisitionType.SWATH);
            return (result, stdout.ToString(), stderr.ToString());
        }
        finally {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    private static List<Dictionary<string, string>> ReadTsv(string path)
    {
        var lines = File.ReadAllLines(path);
        var header = lines[0].Split('\t');
        return lines.Skip(1)
            .Where(line => line.Length > 0)
            .Select(line => line.Split('\t'))
            .Select(cells => header.Select((name, index) => (name, value: index < cells.Length ? cells[index] : string.Empty)).GroupBy(pair => pair.name).ToDictionary(group => group.Key, group => group.First().value))
            .ToList();
    }

    private sealed class NoAnnotation : IAnnotationProcess
    {
        public Task RunAnnotationAsync(IReadOnlyList<ChromatogramPeakFeature> chromPeakFeatures, MSDecResultCollection msdecResult, IDataProvider provider, int numThread = 1, Action<double>? reportAction = null, CancellationToken token = default)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class ScratchDirectory : IDisposable
    {
        public ScratchDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "msdial-rt-scan-times-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string Folder(string name)
        {
            var path = System.IO.Path.Combine(Path, name);
            Directory.CreateDirectory(path);
            return path;
        }

        public string File(string name, string content)
        {
            var path = System.IO.Path.Combine(Path, name);
            System.IO.File.WriteAllText(path, content);
            return path;
        }

        public void Dispose()
        {
            if (Directory.Exists(Path)) {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
