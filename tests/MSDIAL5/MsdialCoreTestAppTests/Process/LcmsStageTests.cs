using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.Parser;
using CompMs.Common.Lipidomics;
using CompMs.Common.MessagePack;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialIntegrate.Parser;
using CompMs.MsdialLcMsApi.DataObj;
using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// An LC-MS run in the three steps of --stage, on synthetic SWATH and DDA files: the files it writes are those of one full
/// run, a step can be repeated, and a step that cannot follow the finished ones is refused before it changes anything.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class LcmsStageTests
{
    private const string Recalibration = "Mass recalibration: True";

    private const string AutomaticRtCorrection =
        "Execute automatic RT correction for alignment: True\n"
        + "Automatic RT correction intensity quantile: 0\n"
        + "Automatic RT correction maximum peak width quantile: 1";

    private const string Lipidomics = "Target omics: Lipidomics\nCollision type: EAD\nLBM file path: lipids.lbm2";

    // Measured is the lipid whose EAD spectrum the files hold; Library is the less specific one the LBM library holds.
    private static readonly (string Measured, string Library, double Rt)[] Lipids =
    {
        ("PC 16:0/18:1(9Z)", "PC 16:0_18:1", 4d),
        ("PC 18:0/22:6(4Z,7Z,10Z,13Z,16Z,19Z)", "PC 18:0_22:6", 6d),
        ("PE 18:0/20:4(5Z,8Z,11Z,14Z)", "PE 18:0_20:4", 8d),
    };

    private static readonly (string Name, string Formula, double Rt, double Height)[] Compounds =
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

    private static readonly (double Lower, double Upper)[] Windows = { (100d, 300d), (300d, 500d), (500d, 700d), (700d, 900d) };

    [TestMethod]
    [DataRow("", -1f, DisplayName = "plain")]
    [DataRow(Recalibration + "\n" + AutomaticRtCorrection, -1f, DisplayName = "mass recalibration and automatic RT correction")]
    [DataRow("Execute RT correction: True\nCompounds library file path for RT correction: anchors.txt", -1f, DisplayName = "RT correction by anchors")]
    [DataRow("Alignment light mode: True", -1f, DisplayName = "alignment light mode")]
    [DataRow("", 355.1024f, DisplayName = "one target m/z")]
    [DataRow("", -1f, AcquisitionType.DDA, DisplayName = "DDA")]
    [DataRow(Lipidomics, -1f, AcquisitionType.DDA, DisplayName = "lipidomics, LBM and generated lipid library")]
    public void ThreeStagesWriteWhatOneRunWrites(string settings, float targetMz, AcquisitionType acquisitionType = AcquisitionType.SWATH)
    {
        using var run = new Fixture(settings, acquisitionType);

        run.Full(targetMz: targetMz);
        var expected = run.TakeFiles();
        run.Pick(targetMz: targetMz);
        Assert.AreEqual(0, Directory.GetFiles(run.Output, "*.mdpeak").Length, "the peaks have no names to export yet");
        run.Annotate();
        Assert.AreEqual(0, Directory.GetFiles(run.Output, "AlignResult*").Length);
        run.Align();

        AssertSameFiles(expected, run.TakeFiles());
        var peaks = Encoding.UTF8.GetString(expected["out/s1.mdpeak"]);
        if (settings == Lipidomics) {
            StringAssert.Contains(peaks, "PC 16:0/18:1(9)", "the control: the generated library names the double bond, which the LBM library does not");
            return;
        }
        StringAssert.Contains(peaks, "Chlorogenic acid", "the control: peaks are annotated");
        if (targetMz < 0) {
            StringAssert.Contains(peaks, "[M+Na]+", "the control: adducts are linked");
            StringAssert.Contains(peaks, "On an isotope", "the control: a peak picked as an isotope is annotated");
        }
    }

    [TestMethod]
    [DataRow("", DisplayName = "plain")]
    [DataRow(Recalibration + "\n" + AutomaticRtCorrection, DisplayName = "mass recalibration and automatic RT correction")]
    [DataRow("Execute RT correction: True\nCompounds library file path for RT correction: anchors.txt", DisplayName = "RT correction by anchors")]
    [DataRow(Lipidomics, DisplayName = "lipidomics, LBM and generated lipid library")]
    public void ThreeStagesSaveTheProjectThatOneRunSaves(string settings)
    {
        using var run = new Fixture(settings);
        run.Full(save: true);
        var expected = run.DescribeProject();
        run.TakeFiles();

        run.Pick();
        run.Annotate();
        run.Align(save: true);

        var actual = run.DescribeProject();
        foreach (var part in expected.Keys) {
            Assert.AreEqual(expected[part], actual[part], part);
        }
    }

    [TestMethod]
    public void AStageRepeatedAfterTheAlignmentGivesTheSameResult()
    {
        using var run = new Fixture();
        run.Pick();
        run.Annotate();
        run.Align(save: true);
        var expected = run.ReadFiles();

        run.Align(save: true);
        AssertSameFiles(expected, run.ReadFiles());

        // Annotated peaks are not where an annotation starts: with this library the peak "On an isotope" matched is no
        // longer an isotope once annotated, and the MSP library, which skips isotopes, would then be searched for it.
        run.Annotate();
        Assert.AreEqual(0, run.Load().AlignmentFiles.Count, "the alignment of the earlier annotation is no longer the project's");
        run.Align(save: true);
        AssertSameFiles(expected, run.ReadFiles());
        Assert.AreEqual(1, run.Load().AlignmentFiles.Count);
    }

    [TestMethod]
    public void AnnotatingAgainUsesTheLibraryOfTheMethodFile()
    {
        using var run = new Fixture();
        run.Pick();
        run.Annotate();
        StringAssert.Contains(File.ReadAllText(Path.Combine(run.Output, "s1.mdpeak")), "Caffeine");

        run.WriteLibrary(name => name.Replace("Caffeine", "Renamed"));
        // The alignment keeps to the library the peaks were annotated with...
        run.Align();
        StringAssert.Contains(run.AlignmentExport(), "Caffeine");
        Assert.IsFalse(run.AlignmentExport().Contains("Renamed"));

        // ...and a new annotation reads the changed one.
        run.Annotate();
        run.Align();
        StringAssert.Contains(run.AlignmentExport(), "Renamed");
        Assert.IsFalse(run.AlignmentExport().Contains("Caffeine"));
    }

    [TestMethod]
    public void AlignSavesItsResultInTheProjectOnlyWhenAsked()
    {
        using var run = new Fixture();
        run.Pick();
        // Only picking makes the deconvoluted spectra, so nothing later writes their files.
        var deconvolution = Directory.GetFiles(run.Input, "s1_*.dcl").Single();
        File.SetLastWriteTimeUtc(deconvolution, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        run.Annotate();
        Assert.AreEqual(2020, File.GetLastWriteTimeUtc(deconvolution).Year);
        var annotated = File.ReadAllBytes(run.Project);

        run.Align();
        CollectionAssert.AreEqual(annotated, File.ReadAllBytes(run.Project));
        Assert.AreEqual(0, run.Load().AlignmentFiles.Count);

        run.Align(save: true);
        var saved = run.Load();
        Assert.AreEqual(ProcessOption.All, saved.MsdialLcmsParameter.ProcessOption);
        Assert.IsTrue(File.Exists(saved.AlignmentFiles.Single().FilePath + "2"));
        CollectionAssert.AreEqual(new[] { Path.GetFileName(run.Project) }, Directory.GetFiles(run.Output, "Project-*").Select(Path.GetFileName).ToArray());
    }

    [TestMethod]
    public void TheProjectOfAFullRunIsAlignedAgainButNotAnnotatedAgain()
    {
        using var run = new Fixture();
        run.Full(save: true);
        var expected = run.ReadFiles();

        run.Align();
        AssertSameFiles(expected, run.ReadFiles());

        StringAssert.Contains(run.Refused(LcmsStage.Annotate), "a project made without --stage pick can be aligned again but not annotated again");
    }

    [TestMethod]
    public void AProjectThatWasMovedAndRenamedIsContinuedAndSavedWhereItIs()
    {
        using var run = new Fixture();
        run.Pick();
        var moved = Path.Combine(Directory.CreateDirectory(Path.Combine(run.Root, "moved")).FullName, "renamed.mdproject");
        File.Move(run.Project, moved);
        run.Project = moved;

        run.Annotate();
        run.Align();

        CollectionAssert.AreEqual(new[] { "renamed.mdproject" }, Directory.GetFiles(Path.GetDirectoryName(moved)!).Select(Path.GetFileName).ToArray());
        Assert.AreEqual(0, Directory.GetFiles(run.Output, "*.mdproject").Length);
    }

    [TestMethod]
    public void AnAnnotationThatFailsLeavesAProjectThatIsAnnotatedAgainButNotAligned()
    {
        using var run = new Fixture();
        run.Pick();
        run.Annotate();
        run.Align();
        var expected = run.ReadFiles();
        var raw = Path.Combine(run.Input, "s3.mzML");
        File.Move(raw, raw + ".away");
        File.WriteAllText(raw, "not an mzML file");

        Assert.ThrowsException<AggregateException>(() => run.Resume(LcmsStage.Annotate));
        StringAssert.Contains(run.Refused(LcmsStage.Align), "picked but not annotated");

        File.Delete(raw);
        File.Move(raw + ".away", raw);
        run.Annotate();
        run.Align();
        AssertSameFiles(expected, run.ReadFiles());
    }

    [TestMethod]
    [DataRow(LcmsStage.Annotate, "Minimum peak height: 2000", "PeakPickBaseParameter.MinimumAmplitude (was 1000, now 2000)", "--stage pick again")]
    [DataRow(LcmsStage.Annotate, "Sigma window value: 0.7", "ChromDecBaseParameter.SigmaWindowValue", "--stage pick again")]
    [DataRow(LcmsStage.Annotate, Recalibration, "MassRecalibrationParameter.IsEnabled (was False, now True)", "--stage pick again")]
    [DataRow(LcmsStage.Align, "Minimum peak height: 2000", "PeakPickBaseParameter.MinimumAmplitude (was 1000, now 2000)", "--stage pick again")]
    [DataRow(LcmsStage.Align, "Searched adduct ions: [M+H]+", "SearchedAdductIons (was [M+H]+,[M+Na]+, now [M+H]+)", "--stage annotate again")]
    [DataRow(LcmsStage.Align, "Target omics: Lipidomics", "TargetOmics (was Metabolomics, now Lipidomics)", "--stage annotate again")]
    [DataRow(LcmsStage.Align, "Together with alignment: False", "'Together with alignment: False'", "--stage align")]
    [DataRow(LcmsStage.Align, "MS2 mass accuracy preview only: True", "'preview only' key", "--stage align")]
    public void ASettingThatAFinishedStageUsedCannotBeChanged(LcmsStage stage, string setting, string reason, string remedy)
    {
        using var run = new Fixture();
        run.Pick();
        if (stage == LcmsStage.Align) {
            run.Annotate();
        }
        run.WriteMethod(setting);

        var refusal = run.Refused(stage);

        StringAssert.Contains(refusal, reason);
        StringAssert.Contains(refusal, remedy);
    }

    [TestMethod]
    public void ASettingOfTheStageItselfCanBeChanged()
    {
        using var run = new Fixture();
        run.Pick();
        run.WriteMethod("Searched adduct ions: [M+H]+");
        run.Annotate();
        Assert.IsFalse(File.ReadAllText(Path.Combine(run.Output, "s1.mdpeak")).Contains("[M+Na]+"), "the adducts are those of the method file, not of the project");

        run.WriteMethod("Searched adduct ions: [M+H]+\nRetention time tolerance for alignment: 0.07");
        run.Align(save: true);
        Assert.AreEqual(0.07f, run.Load().MsdialLcmsParameter.RetentionTimeAlignmentTolerance);
    }

    [TestMethod]
    public void AProjectThatIsNotReadyIsRefused()
    {
        using var run = new Fixture();
        run.Pick();
        StringAssert.Contains(run.Refused(LcmsStage.Align), "Run --stage annotate first");

        var project = File.ReadAllBytes(run.Project);
        File.WriteAllText(run.Project, "not a project");
        StringAssert.Contains(run.Refused(LcmsStage.Annotate), "could not be read");
        File.WriteAllBytes(run.Project, project);

        var peaks = Directory.GetFiles(run.Input, "s2_*_picked.pai2").Single();
        File.Move(peaks, peaks + ".away");
        StringAssert.Contains(run.Refused(LcmsStage.Annotate), Path.GetFileName(peaks));
        File.Move(peaks + ".away", peaks);

        var deconvolution = Directory.GetFiles(run.Input, "s2_*.dcl").Single();
        var spectra = File.ReadAllBytes(deconvolution);
        foreach (var length in new[] { 0, 5, 10, spectra.Length / 2 }) {
            File.WriteAllBytes(deconvolution, spectra.Take(length).ToArray());
            StringAssert.Contains(run.Refused(LcmsStage.Annotate), "are incomplete");
        }
        File.WriteAllBytes(deconvolution, spectra);

        var dataset = Directory.GetFiles(run.Input, "Project-*.mddata").Single();
        File.Move(dataset, dataset + ".away");
        StringAssert.Contains(run.Refused(LcmsStage.Annotate), "dataset of");
    }

    private static void AssertSameFiles(IReadOnlyDictionary<string, byte[]> expected, IReadOnlyDictionary<string, byte[]> actual)
    {
        CollectionAssert.AreEqual(expected.Keys.OrderBy(key => key).ToArray(), actual.Keys.OrderBy(key => key).ToArray());
        var different = expected.Keys.Where(key => !expected[key].SequenceEqual(actual[key])).OrderBy(key => key).ToArray();
        Assert.AreEqual(0, different.Length, $"these files differ: {string.Join(", ", different)}");
    }

    /// <summary>Three SWATH files with a mass error and shifted RTs, and the libraries and method file that annotate them.</summary>
    private sealed class Fixture : IDisposable
    {
        private readonly string _settings;
        private readonly AcquisitionType _acquisitionType;

        public Fixture(string settings = "", AcquisitionType acquisitionType = AcquisitionType.SWATH)
        {
            _settings = settings;
            _acquisitionType = acquisitionType;
            Root = Directory.CreateTempSubdirectory("msdial-lcms-stage-").FullName;
            Input = Path.Combine(Root, "raw");
            Output = Path.Combine(Root, "out");
            CreateFolders();
            WriteLibrary(name => name);
            var lipids = Lipids.Select(lipid => Lipid(lipid.Library, lipid.Rt)).OrderBy(lipid => lipid.PrecursorMz).ToList();
            for (var i = 0; i < lipids.Count; i++) {
                lipids[i].ScanID = i;
            }
            MoleculeMsRefMethods.SaveMspToFile(lipids, Path.Combine(Root, "lipids.lbm2"));
            // Adenosine's M+1, which is picked as an isotope: the text library matches it, and so would the MSP library
            // if it searched isotopes.
            var isotope = (Mz("C10H13N5O4", "[M+H]+") + SyntheticLcmsMzml.C13Spacing) * (1 + 5e-6);
            File.WriteAllText(Path.Combine(Root, "text.txt"), FormattableString.Invariant($"Name\tMZ\tRT\tAdduct\nOn an isotope\t{isotope:0.00000}\t2.4\t[M+H]+\n"));
            File.WriteAllText(Path.Combine(Root, "anchors.txt"),
                "Name\tRT\tRT tolerance\tm/z\tm/z tolerance\tMinimum height\tInclude\n"
                + string.Join("", Compounds.Where((_, i) => i % 3 == 0).Select(compound => FormattableString.Invariant($"{compound.Name}\t{compound.Rt}\t0.3\t{Mz(compound.Formula, "[M+H]+"):0.00000}\t0.02\t1000\ttrue\n"))));
            File.WriteAllText(Path.Combine(Root, "annotators.tsv"),
                "annotator_id\tmsp_file_path\tpriority\ttarget_omics\tlibrary_kind\tms1_tolerance\tms2_tolerance\nComputed\tlibrary.msp\t1\tMetabolomics\tpredicted\t0.01\t0.02\n");
            WriteMethod(string.Empty);
        }

        public string Root { get; }
        public string Input { get; }
        public string Output { get; }

        /// <summary>The project of the last pick, or of the last full run that saved one.</summary>
        public string Project { get; set; } = string.Empty;

        private string MethodFile => Path.Combine(Root, "method.txt");

        public void WriteMethod(string more)
        {
            // A later line of the same key is the one that counts.
            File.WriteAllText(MethodFile, string.Join("\n",
                "Ion mode: Positive",
                "Target omics: Metabolomics",
                "Number of threads: 4",
                $"MSP annotator settings file path: {Path.Combine(Root, "annotators.tsv")}",
                $"Text DB file path: {Path.Combine(Root, "text.txt")}",
                "Searched adduct ions: [M+H]+,[M+Na]+",
                "Export annotation candidates: True",
                "Export detailed alignment provenance: True",
                _settings.Replace("anchors.txt", Path.Combine(Root, "anchors.txt")).Replace("lipids.lbm2", Path.Combine(Root, "lipids.lbm2")),
                more,
                string.Empty));
        }

        public void WriteLibrary(Func<string, string> rename)
        {
            var text = new StringBuilder();
            void Record(string name, double mz, string formula) {
                text.Append(FormattableString.Invariant($"NAME: {rename(name)}\nPRECURSORMZ: {mz:0.00000}\nPRECURSORTYPE: [M+H]+\n{formula}IONMODE: Positive\nNum Peaks: 3\n"));
                foreach (var (fragment, relative) in Fragments(mz)) {
                    text.Append(FormattableString.Invariant($"{fragment:0.00000}\t{relative * 1000d:0}\n"));
                }
                text.Append('\n');
            }
            foreach (var compound in Compounds.Where((_, i) => i % 3 != 2)) {
                Record(compound.Name, Mz(compound.Formula, "[M+H]+"), $"FORMULA: {compound.Formula}\n");
            }
            Record("Skipped as an isotope", Mz("C10H13N5O4", "[M+H]+") + SyntheticLcmsMzml.C13Spacing, string.Empty);
            File.WriteAllText(Path.Combine(Root, "library.msp"), text.ToString());
        }

        public void Full(float targetMz = -1f, bool save = false)
        {
            Succeeds(() => new LcmsProcess().Run(Input, Output, MethodFile, save, targetMz, _acquisitionType));
            Project = Directory.GetFiles(Output, "*.mdproject").SingleOrDefault() ?? string.Empty;
        }

        public void Pick(float targetMz = -1f)
        {
            var output = Succeeds(() => new LcmsProcess().Run(Input, Output, MethodFile, isProjectSaved: false, targetMz, _acquisitionType, LcmsStage.Pick));
            Project = Directory.GetFiles(Output, "*.mdproject").Single();
            StringAssert.Contains(output, $"lcms --stage annotate --resume \"{Project}\"");
        }

        public void Annotate() => Succeeds(() => Resume(LcmsStage.Annotate));

        public void Align(bool save = false) => Succeeds(() => Resume(LcmsStage.Align, save));

        public int Resume(LcmsStage stage, bool save = false) => new LcmsProcess().Resume(Project, Output, MethodFile, save, stage);

        /// <summary>Runs a stage that must be refused, checks that it changed no file, and returns what it said.</summary>
        public string Refused(LcmsStage stage)
        {
            Dictionary<string, byte[]> Everything() => new[] { Input, Output }
                .SelectMany(folder => Directory.GetFiles(folder))
                .Where(file => !file.EndsWith(".mzML", StringComparison.Ordinal))
                .ToDictionary(file => file, File.ReadAllBytes);
            var before = Everything();
            var (result, output, error) = Capture(() => Resume(stage));
            Assert.AreEqual(-1, result, output);
            AssertSameFiles(before, Everything());
            return error;
        }

        public string AlignmentExport() => File.ReadAllText(Directory.GetFiles(Output, "*.mdalign").OrderBy(File.GetLastWriteTimeUtc).Last());

        public MsdialLcmsDataStorage Load()
        {
            using var stream = File.OpenRead(Project);
            using IStreamManager streamManager = ZipStreamManager.OpenGet(stream);
            var project = ProjectDataStorage.LoadAsync(streamManager, new MsdialIntegrateSerializer(), path => new DirectoryTreeStreamManager(path),
                Path.GetDirectoryName(Project)!, _ => Task.FromResult<string?>(null), parameter => Assert.Fail(parameter.ProjectFileName)).GetAwaiter().GetResult();
            return (MsdialLcmsDataStorage)project.Storages.Single();
        }

        /// <summary>What the saved project holds, without its dates and the run's stamp.</summary>
        public Dictionary<string, string> DescribeProject()
        {
            var dataset = Load();
            dataset.MsdialLcmsParameter.ProjectParam.ProjectStartDate = default;
            dataset.MsdialLcmsParameter.ProjectParam.FinalSavedDate = default;
            string Json<T>(T value) => Regex.Replace(WithoutStamp(MessagePackSerializer.ConvertToJson(MessagePackSerializer.Serialize(value))), @"Project-\d{10}", "Project-STAMP");
            return new Dictionary<string, string> {
                ["parameters"] = Json(dataset.MsdialLcmsParameter),
                ["analysis files"] = Json(dataset.AnalysisFiles),
                ["alignment files"] = Json(dataset.AlignmentFiles),
                ["libraries"] = string.Join("; ", dataset.DataBases.MetabolomicsDataBases.Select(db => $"{db.DataBaseID}: {db.DataBase.Database.Count}, {string.Join(",", db.Pairs.Select(pair => pair.AnnotatorID))}")
                    .Concat(dataset.DataBases.EadLipidomicsDatabases.Select(db => $"{db.DataBaseID}: {string.Join(",", db.Pairs.Select(pair => pair.AnnotatorID))}"))),
            };
        }

        /// <summary>
        /// Every file of a run but the raw data, the project and the picked peaks kept for a later annotation, by name without the run's stamp.
        /// </summary>
        /// <remarks>
        /// The peak and alignment files are read, as one value in them depends on the stages: the collision energy noted with a
        /// match. A file with one deconvolution for all energies does not say which, so it is unknown (-1) when the
        /// deconvolution is read from its file. Nothing uses it for such a file, and a GUI re-identification does the same.
        /// </remarks>
        public Dictionary<string, byte[]> ReadFiles()
        {
            return new[] { Input, Output }
                .SelectMany(folder => Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                .Where(file => !file.EndsWith(".mzML", StringComparison.Ordinal) && !file.EndsWith("_picked.pai2", StringComparison.Ordinal) && !Path.GetFileName(file).StartsWith("Project-", StringComparison.Ordinal))
                .GroupBy(file => WithoutStamp(Path.GetRelativePath(Root, file).Replace('\\', '/')))
                // An alignment repeated in a later minute stands beside the earlier one.
                .ToDictionary(group => group.Key, group => Content(group.OrderBy(File.GetLastWriteTimeUtc).Last()));
        }

        /// <summary><see cref="ReadFiles"/>, and the folders as they were before the run.</summary>
        public Dictionary<string, byte[]> TakeFiles()
        {
            var files = ReadFiles();
            Directory.Delete(Input, recursive: true);
            Directory.Delete(Output, recursive: true);
            CreateFolders();
            return files;
        }

        private void CreateFolders()
        {
            Directory.CreateDirectory(Input);
            Directory.CreateDirectory(Output);
            foreach (var (name, shift) in new[] { ("s1", 0d), ("s2", 0.05d), ("s3", -0.04d) }) {
                var compounds = Compounds.Select(compound => (Mz(compound.Formula, "[M+H]+"), compound.Rt + shift, compound.Height))
                    // Low enough that its M+1 is not picked: a peak with an isotope is not linked to an adduct.
                    .Concat(Compounds.Where((_, i) => i % 2 == 0).Select(compound => (Mz(compound.Formula, "[M+Na]+"), compound.Rt + shift, 2500d)))
                    .ToList();
                var fragments = compounds.Select(compound => (IReadOnlyList<(double, double)>)Fragments(compound.Item1)).ToList();
                if (_settings == Lipidomics) {
                    var lipids = Lipids.Select(lipid => Lipid(lipid.Measured, lipid.Rt + shift)).ToList();
                    compounds = lipids.Select(lipid => (lipid.PrecursorMz, lipid.ChromXs.RT.Value, 1000000d)).ToList();
                    fragments = lipids.Select(lipid => (IReadOnlyList<(double, double)>)lipid.Spectrum.Select(peak => (peak.Mass, peak.Intensity / 1000d)).ToList()).ToList();
                }
                // One narrow window for each precursor is what a DDA method that never misses one records.
                var windows = _acquisitionType == AcquisitionType.DDA ? compounds.Select(compound => (compound.Item1 - 0.5d, compound.Item1 + 0.5d)).ToArray() : Windows;
                SyntheticLcmsMzml.WriteSwath(Path.Combine(Input, name + ".mzML"), compounds, windows, ms2ShiftPpm: _settings == Lipidomics ? 0d : -10d, ms1ShiftPpm: _settings == Lipidomics ? 0d : 5d, fragments: fragments);
            }
        }

        private static MoleculeMsReference Lipid(string name, double rt)
        {
            var lipid = FacadeLipidParser.Default.Parse(name)!;
            var adduct = AdductIon.GetAdductIon("[M+H]+");
            var reference = new MoleculeMsReference {
                Name = lipid.Name,
                CompoundClass = name.Split(' ')[0],
                IonMode = IonMode.Positive,
                AdductType = adduct,
                PrecursorMz = adduct.ConvertToMz(lipid.Mass),
                ChromXs = new ChromXs(rt),
            };
            reference.Spectrum = lipid.GenerateSpectrum(FacadeLipidSpectrumGenerator.Default, adduct, reference).Spectrum.ToList();
            return reference;
        }

        private static byte[] Content(string file)
        {
            switch (Path.GetExtension(file)) {
                case ".pai2":
                    var peaks = MsdialPeakSerializer.LoadChromatogramPeakFeatures(file.Substring(0, file.Length - 1));
                    foreach (var peak in peaks) {
                        ForgetCollisionEnergy(peak.MatchResults);
                    }
                    return MessagePackSerializer.Serialize(peaks);
                case ".arf2":
                    var spots = AlignmentResultContainer.LoadLazy(new AlignmentFileBean { FilePath = file.Substring(0, file.Length - 1) }).AlignmentSpotProperties;
                    foreach (var spot in spots) {
                        ForgetCollisionEnergy(spot.MatchResults);
                        foreach (var peak in spot.AlignedPeakProperties) {
                            ForgetCollisionEnergy(peak.MatchResults);
                        }
                    }
                    return MessagePackSerializer.Serialize(spots.ToList()).Concat(spots.SelectMany(spot => MessagePackSerializer.Serialize(spot.AlignedPeakProperties))).ToArray();
                case ".arf":
                    // The aligned peaks, which the .arf2 beside it reads.
                    return Array.Empty<byte>();
                case ".dcl":
                case ".aef":
                    return File.ReadAllBytes(file);
                default:
                    return Encoding.UTF8.GetBytes(WithoutStamp(File.ReadAllText(file)));
            }
        }

        private static void ForgetCollisionEnergy(MsScanMatchResultContainer results)
        {
            foreach (var result in results.MatchResults) {
                result.CollisionEnergy = -1d;
            }
        }

        private static string WithoutStamp(string text) => Regex.Replace(text, @"(?<!\d)20\d{10}(?!\d)", "STAMP");

        private static string Succeeds(Func<int> run)
        {
            var (result, output, error) = Capture(run);
            Assert.AreEqual(0, result, error + output);
            return output;
        }

        private static (int Result, string Output, string Error) Capture(Func<int> run)
        {
            var (originalOut, originalError) = (Console.Out, Console.Error);
            var (output, error) = (new StringWriter(), new StringWriter());
            try {
                Console.SetOut(output);
                Console.SetError(error);
                return (run(), output.ToString(), error.ToString());
            }
            finally {
                Console.SetOut(originalOut);
                Console.SetError(originalError);
            }
        }

        private static double Mz(string formula, string adduct) {
            return AdductIon.GetAdductIon(adduct).ConvertToMz(FormulaStringParcer.OrganicElementsReader(formula).Mass);
        }

        private static List<(double Mz, double Relative)> Fragments(double precursorMz) {
            return new[] { (0.4d, 0.6d), (0.6d, 1.0d), (0.8d, 0.3d) }.Select(shape => (Math.Round(shape.Item1 * precursorMz, 5), shape.Item2)).ToList();
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
