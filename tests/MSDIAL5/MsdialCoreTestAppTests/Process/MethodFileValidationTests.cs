using CompMs.App.MsdialConsole;
using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm.MassCalibration;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// The validate command reads a method file with the processing command's own reader, applies the
/// processing command's own refusals as far as the method file and the existence of the files it
/// names decide them, and ends with 0 (would start), 1 (would start, with keys that had no effect or
/// missing files) or 2 (would be refused). It writes nothing beside the method file.
/// </summary>
[TestClass]
public sealed class MethodFileValidationTests
{
    private string _scratch = null!;

    [TestInitialize]
    public void Initialize() {
        _scratch = Path.Combine(Path.GetTempPath(), $"msdial-validate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_scratch);
    }

    [TestCleanup]
    public void Cleanup() {
        if (Directory.Exists(_scratch)) {
            Directory.Delete(_scratch, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(MethodFileMode.Gcms)]
    [DataRow(MethodFileMode.Lcms)]
    [DataRow(MethodFileMode.Dims)]
    [DataRow(MethodFileMode.Imms)]
    [DataRow(MethodFileMode.Lcimms)]
    public void TheTemplateOfEachModeWouldStartAndNothingIsWrittenBesideIt(MethodFileMode mode) {
        var method = Write("method.txt", MethodFileTemplate.Create(mode));

        var (exitCode, output) = Validate(MethodFileTemplate.CommandName(mode), method);

        Assert.AreEqual(MethodFileValidation.WouldStart, exitCode, output);
        StringAssert.Contains(output, "would start");
        CollectionAssert.AreEqual(new[] { "method.txt" }, Directory.GetFileSystemEntries(_scratch).Select(Path.GetFileName).ToArray());
    }

    /// <summary>
    /// A run leaves its key record beside the method file, and in a reanalysis that record is kept
    /// as the run's provenance; validating the file afterwards leaves it as it was.
    /// </summary>
    [TestMethod]
    public void ARunsKeyRecordBesideTheMethodFileIsLeftAsItWas() {
        var method = Write("method.txt", "Ion mode: Negative\nSmoothing level: abc\n");
        var runRecord = Write("method.keys.json", "{\"schema\": \"msdial-method-file-keys.v1\", \"read_at\": \"the run's\"}");
        var before = File.ReadAllBytes(runRecord);

        var (exitCode, output) = Validate("lcms", method);

        Assert.AreEqual(MethodFileValidation.WouldStartWithWarnings, exitCode, output);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(runRecord), "the run's record is not replaced");
        StringAssert.Contains(output, "Key record: not written");
        Assert.IsFalse(output.Contains("NOT written"), "not writing a record nobody asked for is no warning: " + output);
    }

    [TestMethod]
    public void AnUnrecognisedKeyOrAnUnusableValueGivesOne() {
        var method = Write("method.txt", "Adduct list: [M+H]+\nSmoothing level: abc\nIon mode: Negative\n");
        var target = Path.Combine(_scratch, "method.validate.keys.json");

        var (exitCode, output) = Validate("lcms", method, target);

        Assert.AreEqual(MethodFileValidation.WouldStartWithWarnings, exitCode, output);
        StringAssert.Contains(output, "Adduct list");
        StringAssert.Contains(output, "Smoothing level: abc");
        var record = JObject.Parse(File.ReadAllText(target));
        CollectionAssert.AreEqual(new[] { "Adduct list" }, record["unrecognised"]!.Select(key => (string)key!).ToArray());
        CollectionAssert.AreEqual(new[] { "Smoothing level: abc" }, record["unusable"]!.Select(key => (string)key!).ToArray());
    }

    [TestMethod]
    public void AKeyThatDoesNotApplyToTheModeGivesOne() {
        var method = Write("method.txt", "Execute automatic RT correction for alignment: True\n");

        var (exitCode, output) = Validate("dims", method);

        Assert.AreEqual(MethodFileValidation.WouldStartWithWarnings, exitCode, output);
        StringAssert.Contains(output, "Not applicable, NO EFFECT");
    }

    [TestMethod]
    public void ANamedFileThatDoesNotExistGivesOne() {
        var method = Write("method.txt", "MSP file path: library.msp\n");

        var (exitCode, output) = Validate("lcms", method);

        Assert.AreEqual(MethodFileValidation.WouldStartWithWarnings, exitCode, output);
        StringAssert.Contains(output, "MSP file path: " + Path.Combine(_scratch, "library.msp"));

        File.WriteAllText(Path.Combine(_scratch, "library.msp"), string.Empty);
        Assert.AreEqual(MethodFileValidation.WouldStart, Validate("lcms", method).ExitCode, "only existence is checked; the library is not read");
    }

    [TestMethod]
    public void TheKeyRecordGoesToOutputWhenOneIsGiven() {
        var method = Write("method.txt", MethodFileTemplate.Create(MethodFileMode.Lcms));
        var target = Path.Combine(_scratch, "records", "lcms.keys.json");

        var (exitCode, output) = Validate("lcms", method, target);

        Assert.AreEqual(MethodFileValidation.WouldStart, exitCode, output);
        Assert.IsTrue(File.Exists(target), "the folder is created for the record");
        Assert.IsFalse(File.Exists(Path.Combine(_scratch, "method.keys.json")));
        var record = JObject.Parse(File.ReadAllText(target));
        Assert.AreEqual("msdial-method-file-keys.v1", (string?)record["schema"]);
        Assert.AreEqual("method.txt", (string?)record["method_file"]);
        Assert.AreEqual(0, ((JArray)record["unrecognised"]!).Count);
        Assert.AreEqual(0, ((JArray)record["unusable"]!).Count);
        StringAssert.Contains(output, "Key record: " + target);
    }

    [TestMethod]
    public void AKeyRecordThatCannotBeWrittenToOutputGivesOne() {
        var method = Write("method.txt", MethodFileTemplate.Create(MethodFileMode.Lcms));
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, "a folder")).FullName;

        var (exitCode, output) = Validate("lcms", method, folder);

        Assert.AreEqual(MethodFileValidation.WouldStartWithWarnings, exitCode, output);
        StringAssert.Contains(output, "NOT written to --output");
    }

    /// <summary>
    /// Each refusal is the run's own: LcmsProcess.Run refuses the same file, before reading any raw
    /// data, with the same reason, and validate ends with 2.
    /// </summary>
    [TestMethod]
    [DataRow("Execute automatic RT correction for alignment: True\nTogether with alignment: False\n", "requires Together with alignment: True", DisplayName = "automatic RT correction without alignment")]
    [DataRow("Execute automatic RT correction for alignment: True\nExecute RT correction: True\n", "cannot be enabled together", DisplayName = "automatic and user-defined RT correction")]
    [DataRow("Execute automatic RT correction for alignment: yes\n", "could not be read", DisplayName = "unreadable automatic RT correction switch")]
    [DataRow("Automatic RT correction preview only: True\n", "requires Execute automatic RT correction", DisplayName = "preview without the correction")]
    [DataRow("Execute automatic RT correction for alignment: True\nAutomatic RT correction preview only: True\nMS2 mass accuracy preview only: True\n", "run them one at a time", DisplayName = "two previews")]
    [DataRow("Mass recalibration: True\nMass recalibration search window (ppm): 0\n", "not a positive number", DisplayName = "recalibration window")]
    [DataRow("Mass recalibration: sometimes\n", "neither True nor False", DisplayName = "recalibration switch")]
    public void AnLcmsCrossKeyRefusalIsTheRunsOwn(string lines, string reason) {
        var method = Write("method.txt", lines);

        var (exitCode, output) = Validate("lcms", method);
        var (runResult, runError) = RunLcms(method);

        Assert.AreEqual(MethodFileValidation.WouldBeRefused, exitCode, output);
        StringAssert.Contains(output, reason);
        Assert.AreEqual(-1, runResult);
        StringAssert.Contains(runError, reason);
        var refusal = output.Split('\n').Single(line => line.StartsWith("Result:", StringComparison.Ordinal));
        var runReason = runError.Trim().Split('\n').Last().Trim();
        StringAssert.Contains(refusal, runReason, "validate states the reason the run gives");
    }

    [TestMethod]
    public void MassRecalibrationValuesAreOnlyRefusedWhenItIsOn() {
        // Off, the unusable window is a warning, as the run's own key record has it, not a refusal.
        var method = Write("method.txt", "Mass recalibration: False\nMass recalibration search window (ppm): 0\n");

        var (exitCode, output) = Validate("lcms", method);

        Assert.AreEqual(MethodFileValidation.WouldStartWithWarnings, exitCode, output);
        StringAssert.Contains(output, "Mass recalibration search window (ppm): 0");
        Assert.IsFalse(output.Contains("REFUSED"), output);
    }

    [TestMethod]
    [DataRow("lcms")]
    [DataRow("gcms")]
    [DataRow("dims")]
    public void ContradictingBlankFilteringLinesAreRefusedAndTheRecordIsStillWritten(string mode) {
        var method = Write("method.txt", "Sample max / blank average: 5\nSample average / blank average: 5\n");
        var target = Path.Combine(_scratch, "method.validate.keys.json");

        var (exitCode, output) = Validate(mode, method, target);

        Assert.AreEqual(MethodFileValidation.WouldBeRefused, exitCode, output);
        StringAssert.Contains(output, "choose different blank filtering comparisons");
        StringAssert.Contains(output, "Keys: 2 applied");
        Assert.IsTrue(File.Exists(target));
    }

    [TestMethod]
    public void APreviewOutsideLcmsIsRefused() {
        var method = Write("method.txt", "Automatic RT correction preview only: True\n");

        var (exitCode, output) = Validate("imms", method);

        Assert.AreEqual(MethodFileValidation.WouldBeRefused, exitCode, output);
        StringAssert.Contains(output, "only LC-MS runs have");
    }

    /// <summary>Whatever the reference IDs are: a run of these modes does not read them.</summary>
    [TestMethod]
    [DataRow("gcms")]
    [DataRow("dims")]
    [DataRow("imms")]
    [DataRow("lcimms")]
    public void IsotopeLabelTrackingOutsideLcmsIsReportedAsNotUsed(string mode) {
        var method = Write("method.txt", "Tracking isotope label: True\nNon labeled reference ID: 99\nIsotope tracking dictionary ID: 1\n");

        var (exitCode, output) = Validate(mode, method);

        Assert.AreNotEqual(MethodFileValidation.WouldBeRefused, exitCode, output);
        foreach (var line in new[] { "Tracking isotope label: True", "Non labeled reference ID: 99", "Isotope tracking dictionary ID: 1" }) {
            StringAssert.Contains(output, $"'{line}' is not used: only LC-MS alignment tracks isotope labels");
        }
    }

    [TestMethod]
    public void AnMspAnnotatorSettingsValueTheRunRefusesIsRefused() {
        Write("annotators.tsv", "msp_file_path\tsuggestions\nlibrary.msp\tflase\n");
        var method = Write("method.txt", "MSP annotator settings file path: annotators.tsv\n");

        var (exitCode, output) = Validate("lcms", method);

        Assert.AreEqual(MethodFileValidation.WouldBeRefused, exitCode, output);
        StringAssert.Contains(output, "is neither true nor false");
    }

    [TestMethod]
    public void AGcmsMethodNamingAMissingMspIsRefused() {
        var method = Write("method.txt", "MSP file path: library.msp\n");

        var (exitCode, output) = Validate("gcms", method);

        Assert.AreEqual(MethodFileValidation.WouldBeRefused, exitCode, output);
        StringAssert.Contains(output, "The GC-MS MSP reference library was not found");
    }

    /// <summary>
    /// The LC-MS run makes these checks only after it has listed the analysis files (the last one
    /// after it has read every raw file for the RT correction anchors), so they need a raw file to
    /// reach them. Validate refuses the same files, with the reason the run gives.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DataRow("Mass recalibration: True\n", MassRecalibrationProcess.NoLibraryRefusal, DisplayName = "recalibration, no library named")]
    [DataRow("Mass recalibration: True\nMSP file path: absent.msp\nLBM file path: absent.lbm2\n", MassRecalibrationProcess.NoLibraryRefusal, DisplayName = "recalibration, named libraries missing")]
    [DataRow("Mass recalibration: True\nMSP file path: present.msp\nMSP annotator settings file path: annotators.tsv\n", MassRecalibrationProcess.NoLibraryRefusal, DisplayName = "recalibration, the table's library missing and MSP file path replaced")]
    [DataRow("Annotation mass accuracy preview only: True\n", LcmsProcess.AnnotationPreviewNeedsALibrary, DisplayName = "annotation preview, no library named")]
    [DataRow("Execute RT correction: True\nCompounds library file path for RT correction: anchors.txt\nRT correction peak selection file path: selections.tsv\n", RetentionTimeCorrectionProcess.PeakSelectionFileNotFound, DisplayName = "RT correction peak selection file missing")]
    public void AnLcmsRefusalAfterTheAnalysisFilesIsTheRunsOwn(string lines, string reason) {
        var raw = Directory.CreateDirectory(Path.Combine(_scratch, "raw")).FullName;
        SyntheticLcmsMzml.Write(Path.Combine(raw, "s1.mzML"), new[] { (300.1d, 3d, 100000d), (400.2d, 4d, 100000d) }, end: 6);
        Write("present.msp", string.Empty);
        Write("annotators.tsv", "annotator_id\tmsp_file_path\nlibrary\tabsent.msp\n");
        Write("anchors.txt", TwoAnchors);
        var method = Write("method.txt", lines);

        var (exitCode, output) = Validate("lcms", method);
        var (runResult, runError) = RunLcms(method);

        Assert.AreEqual(MethodFileValidation.WouldBeRefused, exitCode, output);
        StringAssert.Contains(output.Split('\n').Single(line => line.StartsWith("Result:", StringComparison.Ordinal)), reason);
        Assert.AreEqual(-1, runResult, runError);
        StringAssert.Contains(runError, reason);
    }

    [TestMethod]
    public void OnlyTheExistenceOfTheLibrariesIsChecked() {
        // The run refuses an LBM without MS/MS spectra as well; that is in its content, which validate does not read.
        Write("library.lbm2", string.Empty);
        var method = Write("method.txt", "Mass recalibration: True\nLBM file path: library.lbm2\n");

        var (exitCode, output) = Validate("lcms", method);

        Assert.AreEqual(MethodFileValidation.WouldStart, exitCode, output);
    }

    [TestMethod]
    public void APreviewThatReadsNoLibraryNeedsNone() {
        // The MS2 mass accuracy preview stops before the libraries are read and the recalibration is set up.
        var method = Write("method.txt", "MS2 mass accuracy preview only: True\nMass recalibration: True\nMSP file path: absent.msp\n");

        var (exitCode, output) = Validate("lcms", method);

        Assert.AreEqual(MethodFileValidation.WouldStart, exitCode, output);
        Assert.IsFalse(output.Contains("absent.msp"), "a library the preview does not read is not reported missing: " + output);
    }

    [TestMethod]
    public void AnMspFilePathTheSettingsTableReplacesIsNotReportedMissing() {
        Write("present.msp", string.Empty);
        Write("annotators.tsv", "annotator_id\tmsp_file_path\nlibrary\tpresent.msp\n");
        var method = Write("method.txt", "MSP file path: absent.msp\nMSP annotator settings file path: annotators.tsv\n");

        var (exitCode, output) = Validate("lcms", method);

        Assert.AreEqual(MethodFileValidation.WouldStart, exitCode, output);
    }

    [TestMethod]
    public void AMissingRtCorrectionPeakSelectionFileIsARefusalOnlyWhenTheRunReadsIt() {
        Write("anchors.txt", TwoAnchors);
        var used = Write("used.txt", "Execute RT correction: True\nCompounds library file path for RT correction: anchors.txt\nRT correction peak selection file path: selections.tsv\n");
        var unused = Write("unused.txt", "Execute RT correction: False\nRT correction peak selection file path: selections.tsv\n");

        var (usedExitCode, usedOutput) = Validate("lcms", used);
        var (unusedExitCode, unusedOutput) = Validate("lcms", unused);

        Assert.AreEqual(MethodFileValidation.WouldBeRefused, usedExitCode, usedOutput);
        StringAssert.Contains(usedOutput, Path.Combine(_scratch, "selections.tsv"));
        Assert.AreEqual(MethodFileValidation.WouldStart, unusedExitCode, unusedOutput);
    }

    [TestMethod]
    public void TheModeIsSpelledAsTheProcessingCommandIs() {
        var method = Write("method.txt", "Ion mode: Positive\n");

        Assert.AreEqual(MethodFileValidation.WouldBeRefused, Validate("LCMS", method).ExitCode);
        Assert.AreEqual(MethodFileValidation.WouldStart, Validate("lcms", method).ExitCode);
    }

    /// <summary>
    /// The GC-MS run makes the same check only after it has listed the analysis files, so this one
    /// needs a raw file to reach it.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DataRow("MSP file path: library.msp\n", DisplayName = "MSP library")]
    [DataRow("RI dictionary file path: ri-map.txt\nRetention type: RI\n", DisplayName = "RI dictionary map")]
    public void TheGcmsRunRefusesAMissingFileWithTheReasonValidateGives(string lines) {
        var input = Directory.CreateDirectory(Path.Combine(_scratch, "raw")).FullName;
        var output = Directory.CreateDirectory(Path.Combine(_scratch, "output")).FullName;
        SyntheticLcmsMzml.Write(Path.Combine(input, "s1.mzML"), new[] { (73d, 3d, 100000d) }, end: 5);
        var method = Write("method.txt", lines);

        var (exitCode, validateOutput) = Validate("gcms", method);
        var (originalOut, originalError) = (Console.Out, Console.Error);
        FileNotFoundException error;
        try {
            Console.SetOut(new StringWriter());
            Console.SetError(new StringWriter());
            error = Assert.ThrowsException<FileNotFoundException>(() => new GcmsProcess().Run(input, output, method, isProjectStore: false));
        }
        finally {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }

        Assert.AreEqual(MethodFileValidation.WouldBeRefused, exitCode, validateOutput);
        StringAssert.Contains(validateOutput, error.Message);
    }

    [TestMethod]
    public void AMolecularNetworkingMethodIsJudgedOnItsNetworkingKeys() {
        Assert.AreEqual(MethodFileValidation.WouldStart, Validate("msn", Write("good.txt", "MsmsSimilarityCalc: Bonanza\nMnMassTolerance: 0.025\n")).ExitCode);
        Assert.AreEqual(MethodFileValidation.WouldBeRefused, Validate("msn", Write("blank.txt", "MsmsSimilarityCalc:\n")).ExitCode);
        Assert.AreEqual(MethodFileValidation.WouldBeRefused, Validate("msn", Write("good2.txt", "MsmsSimilarityCalc: Cosine\n"), Path.Combine(_scratch, "x.json")).ExitCode,
            "a networking method file has no key record to write");
    }

    [TestMethod]
    public async Task ABinaryParameterFileIsReadWithoutAKeyRecord() {
        var method = Path.Combine(_scratch, "method.mdparameter");
        using (var stream = File.Open(method, FileMode.Create)) {
            await new MsdialLcmsDataStorage { MsdialLcmsParameter = new MsdialLcmsParameter() }.SaveParameterAsync(stream);
        }

        var (exitCode, output) = Validate("lcms", method);

        Assert.AreEqual(MethodFileValidation.WouldStart, exitCode, output);
        StringAssert.Contains(output, "No key record");
        Assert.AreEqual(0, Directory.GetFiles(_scratch, "*.keys.json").Length);
    }

    [TestMethod]
    [DataRow("validate", "lcms", DisplayName = "no method file")]
    [DataRow("validate", "lcms", "-m", "method.txt", "--bogus", DisplayName = "unknown option")]
    [DataRow("validate", "maldi", "-m", "method.txt", DisplayName = "unknown mode")]
    [DataRow("validate", "lcms", "-m", "absent.txt", DisplayName = "missing method file")]
    public async Task ACommandLineValidateCannotUseEndsWithTwoNotTheParsersOne(params string[] args) {
        Write("method.txt", "Ion mode: Positive\n");
        var root = BuildRoot();
        var current = Environment.CurrentDirectory;
        var (originalOut, originalError) = (Console.Out, Console.Error);
        try {
            Environment.CurrentDirectory = _scratch;
            Console.SetOut(new StringWriter());
            Console.SetError(new StringWriter());

            Assert.AreEqual(MethodFileValidation.WouldBeRefused, await MainProcess.InvokeAsync(root.Parse(args)));
        }
        finally {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            Environment.CurrentDirectory = current;
        }
    }

    [TestMethod]
    public async Task OtherCommandsKeepTheParsersExitCode() {
        var (originalOut, originalError) = (Console.Out, Console.Error);
        try {
            Console.SetOut(new StringWriter());
            Console.SetError(new StringWriter());

            Assert.AreEqual(1, await MainProcess.InvokeAsync(BuildRoot().Parse(["template", "maldi"])));
        }
        finally {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    [TestMethod]
    public void TheHelpGivesTheExitCodes() {
        var root = BuildRoot();
        var help = root.Options.OfType<System.CommandLine.Help.HelpOption>().Single();
        help.Action = new Program.HelpWithNotesAction((SynchronousCommandLineAction)help.Action!);
        var output = new StringWriter();

        var exitCode = root.Parse(["validate", "--help"]).Invoke(new InvocationConfiguration { Output = output });

        Assert.AreEqual(0, exitCode);
        StringAssert.Contains(output.ToString(), "Exit codes:");
        StringAssert.Contains(output.ToString(), "2  the run would be refused");
    }

    [TestMethod]
    public void TheTemplateHeaderNamesTheValidateCommandAndItsExitCodes() {
        var header = MethodFileTemplate.Create(MethodFileMode.Dims).Split('\n').TakeWhile(line => line.StartsWith("#", StringComparison.Ordinal)).ToList();

        Assert.IsTrue(header.Any(line => line.Contains("MSDIALCUI validate dims -m")), string.Join("\n", header));
        Assert.IsTrue(header.Any(line => line.Contains("2 when it would be refused")), string.Join("\n", header));
    }

    private const string TwoAnchors =
        "Name\tRT\tRT tolerance\tm/z\tm/z tolerance\tMinimum height\tInclude\n"
        + "Anchor A\t3.0\t0.5\t300.1\t0.01\t1000\ttrue\n"
        + "Anchor B\t4.0\t0.5\t400.2\t0.01\t1000\ttrue\n";

    private string Write(string name, string content) {
        var path = Path.Combine(_scratch, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static (int ExitCode, string Output) Validate(string mode, string method, string? keysOutput = null) {
        var (originalOut, originalError) = (Console.Out, Console.Error);
        var output = new StringWriter();
        try {
            Console.SetOut(output);
            Console.SetError(new StringWriter());
            var exitCode = MethodFileValidation.Validate(mode, method, keysOutput);
            return (exitCode, output.ToString());
        }
        finally {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    private (int Result, string Error) RunLcms(string method) {
        var input = Directory.CreateDirectory(Path.Combine(_scratch, "raw")).FullName;
        var output = Directory.CreateDirectory(Path.Combine(_scratch, "output")).FullName;
        var (originalOut, originalError) = (Console.Out, Console.Error);
        var error = new StringWriter();
        try {
            Console.SetOut(new StringWriter());
            Console.SetError(error);
            var result = new LcmsProcess().Run(input, output, method, isProjectSaved: false, targetMz: -1, acquisitionType: AcquisitionType.DDA);
            return (result, error.ToString());
        }
        finally {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    private static RootCommand BuildRoot() {
        var root = new RootCommand("test");
        MainProcess.SetTemplateCommand(root);
        MainProcess.SetValidateCommand(root);
        return root;
    }
}
