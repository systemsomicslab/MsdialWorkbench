using CompMs.App.MsdialConsole;
using CompMs.App.MsdialConsole.Process;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.IO;
using System.Linq;

namespace MsdialCoreTestAppTests.Process;

[TestClass]
public sealed class MainProcessCommandTests
{
    [TestMethod]
    public void RtCorrection_IsTopLevelAndLegacyEicPathIsHidden() {
        var root = BuildRoot();

        Assert.IsNotNull(root.Subcommands.SingleOrDefault(command => command.Name == "rtcorrection"));
        var eic = root.Subcommands.Single(command => command.Name == "eic");
        var legacy = eic.Subcommands.Single(command => command.Name == "rtcorrection");
        Assert.IsTrue(legacy.Hidden);
        Assert.AreEqual(0, root.Parse(["rtcorrection", "--help"]).Errors.Count);
        Assert.AreEqual(0, root.Parse(["eic", "rtcorrection", "--help"]).Errors.Count);
    }

    [TestMethod]
    public void EicProject_ProvidesJsonWhenFormatIsOmitted() {
        var root = BuildRoot();
        var project = root.Subcommands.Single(command => command.Name == "eic")
            .Subcommands.Single(command => command.Name == "project");
        var format = (Option<string>)project.Options.Single(option => option.Name.TrimStart('-') == "format");

        var result = root.Parse(["eic", "project", "-i", "project.mdproject", "-o", "eic.json"]);

        Assert.AreEqual(0, result.Errors.Count);
        Assert.AreEqual("json", result.GetRequiredValue(format));
    }

    [TestMethod]
    [DataRow("gcms")]
    [DataRow("lcms")]
    [DataRow("lcimms")]
    [DataRow("dims")]
    [DataRow("imms")]
    public void ProcessingCommand_MakesTheOutputFolderBeforeItProcesses(string command) {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var input = Directory.CreateDirectory(Path.Combine(root, "raw")).FullName;
        var method = Path.Combine(root, "method.txt");
        var output = Path.Combine(root, "results", "first run");
        try {
            File.WriteAllText(method, string.Empty);

            BuildProcessingRoot().Parse([command, "-i", input, "-o", output, "-m", method]).Invoke();

            Assert.IsTrue(Directory.Exists(output));
        }
        finally {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public void Lcms_WritesItsResultsIntoAnOutputFolderThatDidNotExist() {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var input = Directory.CreateDirectory(Path.Combine(root, "raw")).FullName;
        var method = Path.Combine(root, "method.txt");
        var output = Path.Combine(root, "results", "first run");
        try {
            SyntheticLcmsMzml.Write(Path.Combine(input, "sample.mzML"), new[] { (200.1, 0.5, 100000d), (300.2, 1d, 100000d) }, end: 1.5);
            File.WriteAllText(method, "Together with alignment: False");

            var exitCode = BuildProcessingRoot().Parse(["lcms", "-i", input, "-o", output, "-m", method, "--acquisitiontype", "DDA"]).Invoke();

            Assert.AreEqual(0, exitCode);
            Assert.IsTrue(File.Exists(Path.Combine(output, "sample.mdpeak")));
        }
        finally {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public void Root_DoesNotExposePartialFeatureInventoryCommands() {
        var root = BuildRoot();

        Assert.IsNull(root.Subcommands.SingleOrDefault(command => command.Name == "info"));
        Assert.IsTrue(root.Parse(["capabilities"]).Errors.Count > 0);
        Assert.IsTrue(root.Parse(["info"]).Errors.Count > 0);
    }

    [TestMethod]
    public void Msn_AcceptsStringInputPathWithoutValidatorCastError() {
        var root = BuildRoot();
        var existingPath = typeof(MainProcessCommandTests).Assembly.Location;

        var parseResult = root.Parse([
            "msn",
            "-i", existingPath,
            "-o", existingPath,
            "-m", existingPath,
        ]);

        Assert.AreEqual(0, parseResult.Errors.Count);
    }

    [TestMethod]
    public void Msn_HelpDoesNotRequireExecutionOptions() {
        var root = BuildRoot();

        var parseResult = root.Parse(["msn", "--help"]);

        Assert.AreEqual(0, parseResult.Errors.Count);
    }

    [TestMethod]
    public void Msn_ExposesSpectrumOptionWithShortAlias() {
        var root = BuildRoot();
        var msn = root.Subcommands.Single(command => command.Name == "msn");

        var spectrum = msn.Options.SingleOrDefault(option => option.Name.Contains("spectrum") || option.Aliases.Contains("--spectrum"));
        Assert.IsNotNull(spectrum);
        Assert.IsTrue(spectrum!.Aliases.Contains("-s"));
    }

    [TestMethod]
    public void Msn_HelpDescriptionsDocumentInputTypesAndOptionPrecedence() {
        var root = BuildRoot();
        var msn = root.Subcommands.Single(command => command.Name == "msn");

        var descriptions = msn.Options.ToDictionary(
            option => option.Aliases.FirstOrDefault(alias => alias.StartsWith("--"))?.TrimStart('-') ?? option.Name.TrimStart('-'),
            option => option.Description);

        StringAssert.Contains(descriptions["input"], ".msp");
        StringAssert.Contains(descriptions["spectrum"], ".dcl");
        StringAssert.Contains(descriptions["targetFile"], "MSP");
        StringAssert.Contains(descriptions["analysis-file"], "Takes precedence over --alignment");
        StringAssert.Contains(descriptions["alignment"], "Ignored when --analysis-file is specified");
        StringAssert.Contains(descriptions["all-edge-export"], "[default: false]");
        Assert.IsFalse(descriptions["ionmode"].Contains("Default:"));
    }

    [TestMethod]
    [DataRow("gcms")]
    [DataRow("lcms")]
    [DataRow("lcimms")]
    [DataRow("dims")]
    [DataRow("imms")]
    public void ProcessingCommandHelp_SaysWhatIsWrittenWhere(string command) {
        var root = BuildProcessingRoot(withNotes: true);

        var (exitCode, output) = Help(root, command);

        Assert.AreEqual(0, exitCode);
        StringAssert.Contains(output, "Usage:");
        StringAssert.Contains(output, $"MSDIALCUI template {command}");
        StringAssert.Contains(output, "Together with alignment");
        StringAssert.Contains(output, "AlignResult-<timestamp>.mzTab (mzTab-M)");
        StringAssert.Contains(output, "'Export as mztabM format'");
        StringAssert.Contains(output, "False suppresses .mzTab");
        Assert.IsFalse(output.Contains("not read here and has no effect"));
        StringAssert.Contains(output, "Beside the raw data files, whatever -o says");
        StringAssert.Contains(output, "https://systemsomicslab.github.io/msdial5tutorial/consoleapp.html");
    }

    [TestMethod]
    public void TemplateHelp_IsTheStandardHelp() {
        var (_, standard) = Help(BuildProcessingRoot(withNotes: false), "template");
        var (exitCode, withNotes) = Help(BuildProcessingRoot(withNotes: true), "template");

        Assert.AreEqual(0, exitCode);
        Assert.AreEqual(standard, withNotes);
    }

    [TestMethod]
    [DataRow("lcms", "0")]
    [DataRow("lcms", "-2")]
    [DataRow("lcms", "NaN")]
    [DataRow("lcms", "Infinity")]
    [DataRow("lcms", "200.1,300.2")]
    [DataRow("imms", "0")]
    [DataRow("lcimms", "NaN")]
    public void TargetOptionRejectsInvalidMassesInsteadOfSilentlyRunningUntargeted(string mode, string mass) {
        var method = Path.GetTempFileName();
        try {
            var root = BuildProcessingRoot(withNotes: false);
            var result = root.Parse(new[] { mode, "-i", Path.GetTempPath(), "-o", Path.GetTempPath(), "-m", method, "-t", mass });
            Assert.IsTrue(result.Errors.Count > 0, mass);
        }
        finally {
            File.Delete(method);
        }
    }

    [TestMethod]
    [DataRow("lcms", "")]
    [DataRow("imms", "")]
    [DataRow("lcimms", "")]
    [DataRow("dims", "")]
    [DataRow("lcms", "200.1")]
    public void TargetOptionIsOptionalAndAcceptsOnePositiveMass(string mode, string mass) {
        var method = Path.GetTempFileName();
        try {
            var arguments = new[] { mode, "-i", Path.GetTempPath(), "-o", Path.GetTempPath(), "-m", method };
            if (mass.Length > 0) {
                arguments = arguments.Concat(new[] { "-t", mass }).ToArray();
            }
            Assert.AreEqual(0, BuildProcessingRoot(withNotes: false).Parse(arguments).Errors.Count);
        }
        finally {
            File.Delete(method);
        }
    }

    [TestMethod]
    public void DimsRejectsAnUnsupportedTargetRatherThanSilentlyIgnoringIt() {
        var method = Path.GetTempFileName();
        try {
            var root = BuildProcessingRoot(withNotes: false);
            var parsed = root.Parse(new[] { "dims", "-i", Path.GetTempPath(), "-o", Path.GetTempPath(), "-m", method, "-t", "200.1" });
            Assert.IsTrue(parsed.Errors.Any(error => error.Message.Contains("not implemented for DI-MS")));
            Assert.ThrowsException<System.NotSupportedException>(() => new DimsProcess().Run("unused", "unused", method, false, 200.1f));
        }
        finally {
            File.Delete(method);
        }
    }

    [TestMethod]
    public void Imms_IsDescribedAsIonMobility() {
        var root = BuildProcessingRoot(withNotes: false);

        var imms = root.Subcommands.Single(command => command.Name == "imms");

        StringAssert.Contains(imms.Description, "ion mobility");
        Assert.IsFalse(imms.Description!.Contains("IC-MS"));
    }

    private static RootCommand BuildProcessingRoot(bool withNotes) {
        var root = new RootCommand("test");
        MainProcess.SetGcmsCommand(root);
        MainProcess.SetLcmsCommand(root);
        MainProcess.SetLcimmsCommand(root);
        MainProcess.SetDimsCommand(root);
        MainProcess.SetImmsCommand(root);
        MainProcess.SetTemplateCommand(root);
        if (withNotes) {
            var help = root.Options.OfType<System.CommandLine.Help.HelpOption>().Single();
            help.Action = new Program.HelpWithNotesAction((SynchronousCommandLineAction)help.Action!);
        }
        return root;
    }

    private static (int ExitCode, string Output) Help(RootCommand root, string command) {
        var output = new StringWriter();
        var exitCode = root.Parse([command, "--help"]).Invoke(new InvocationConfiguration { Output = output });
        return (exitCode, output.ToString());
    }

    private static RootCommand BuildProcessingRoot() {
        var root = new RootCommand("test");
        MainProcess.SetGcmsCommand(root);
        MainProcess.SetLcmsCommand(root);
        MainProcess.SetLcimmsCommand(root);
        MainProcess.SetDimsCommand(root);
        MainProcess.SetImmsCommand(root);
        return root;
    }

    private static RootCommand BuildRoot() {
        var root = new RootCommand("test");
        MainProcess.SetEicCommand(root);
        MainProcess.SetRtCorrectionCommand(root);
        MainProcess.SetMsnCommand(root);
        return root;
    }
}
