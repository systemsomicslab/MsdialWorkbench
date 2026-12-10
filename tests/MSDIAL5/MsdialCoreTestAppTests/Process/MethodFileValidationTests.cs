using CompMs.App.MsdialConsole;
using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Enum;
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
/// processing command's own start-up refusals, and ends with 0 (would start), 1 (would start, with
/// keys that had no effect or missing files) or 2 (would be refused).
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
    public void TheTemplateOfEachModeWouldStartAndItsKeyRecordGoesWhereARunPutsIt(MethodFileMode mode) {
        var method = Write("method.txt", MethodFileTemplate.Create(mode));

        var (exitCode, output) = Validate(MethodFileTemplate.CommandName(mode), method);

        Assert.AreEqual(MethodFileValidation.WouldStart, exitCode, output);
        var record = JObject.Parse(File.ReadAllText(Path.Combine(_scratch, "method.keys.json")));
        Assert.AreEqual("msdial-method-file-keys.v1", (string?)record["schema"]);
        Assert.AreEqual(0, ((JArray)record["unrecognised"]!).Count);
        Assert.AreEqual(0, ((JArray)record["unusable"]!).Count);
        StringAssert.Contains(output, "would start");
    }

    [TestMethod]
    public void AnUnrecognisedKeyOrAnUnusableValueGivesOne() {
        var method = Write("method.txt", "Adduct list: [M+H]+\nSmoothing level: abc\nIon mode: Negative\n");

        var (exitCode, output) = Validate("lcms", method);

        Assert.AreEqual(MethodFileValidation.WouldStartWithWarnings, exitCode, output);
        StringAssert.Contains(output, "Adduct list");
        StringAssert.Contains(output, "Smoothing level: abc");
        var record = JObject.Parse(File.ReadAllText(Path.Combine(_scratch, "method.keys.json")));
        CollectionAssert.AreEqual(new[] { "Adduct list" }, record["unrecognised"]!.Select(key => (string)key!).ToArray());
        CollectionAssert.AreEqual(new[] { "Smoothing level: abc" }, record["unusable"]!.Select(key => (string)key!).ToArray());
    }

    [TestMethod]
    public void AKeyThatDoesNotApplyToTheModeGivesOne() {
        var method = Write("method.txt", "Execute automatic RT correction for alignment: True\n");

        var (exitCode, output) = Validate("dims", method);

        Assert.AreEqual(MethodFileValidation.WouldStartWithWarnings, exitCode, output);
        StringAssert.Contains(output, "Not applicable in this mode");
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
        Assert.IsTrue(File.Exists(target));
        Assert.IsFalse(File.Exists(Path.Combine(_scratch, "method.keys.json")));
        Assert.AreEqual("method.txt", (string?)JObject.Parse(File.ReadAllText(target))["method_file"]);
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

        var (exitCode, output) = Validate(mode, method);

        Assert.AreEqual(MethodFileValidation.WouldBeRefused, exitCode, output);
        StringAssert.Contains(output, "choose different blank filtering comparisons");
        StringAssert.Contains(output, "Keys: 2 applied");
        Assert.IsTrue(File.Exists(Path.Combine(_scratch, "method.keys.json")));
    }

    [TestMethod]
    public void APreviewOutsideLcmsIsRefused() {
        var method = Write("method.txt", "Automatic RT correction preview only: True\n");

        var (exitCode, output) = Validate("imms", method);

        Assert.AreEqual(MethodFileValidation.WouldBeRefused, exitCode, output);
        StringAssert.Contains(output, "only LC-MS runs have");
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
            var result = new LcmsProcess().Run(input, output, method, isProjectSaved: false, targetMz: -1);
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
