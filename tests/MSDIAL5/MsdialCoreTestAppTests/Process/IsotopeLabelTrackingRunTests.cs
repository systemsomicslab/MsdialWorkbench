using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// Isotope label tracking in complete Console runs of LC-MS files: a sample without label, one labelled for a while and
/// one with every carbon labelled.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class IsotopeLabelTrackingRunTests
{
    // m/z of [M+H]+ or [M+NH4]+, retention time, number of carbon atoms.
    private static readonly (string Name, double Mz, double Rt, int Carbons, string Adduct, string Formula)[] Compounds = [
        ("Hexose", 181.0707, 2d, 6, "[M+H]+", "C6H12O6"),
        ("Nucleoside", 268.1040, 2d, 10, "[M+H]+", "C10H13N5O4"),
        ("Triacylglycerol", 834.7545, 6d, 52, "[M+NH4]+", "C52H96O6"),
    ];
    private string _scratch = null!;

    [TestInitialize]
    public void Initialize() {
        _scratch = Path.Combine(Path.GetTempPath(), $"msdial-isotope-labels-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_scratch, "raw"));
        Write("0_unlabelled", (carbons, labels) => labels == 0 ? 1e6 : labels == 1 ? 1e6 * .0108 * carbons : 0);
        Write("1_partly", (carbons, labels) => labels <= 4 ? 5e5 * Math.Pow(.7, labels) : 0);
        Write("2_fully", (carbons, labels) => labels == carbons ? 9e5 : labels == carbons - 1 ? 9e4 : 0);
        File.WriteAllLines(Path.Combine(_scratch, "compounds.txt"), Compounds
            .Select(c => string.Join("\t", c.Name, c.Mz.ToString(CultureInfo.InvariantCulture), c.Rt.ToString(CultureInfo.InvariantCulture), c.Adduct, "KEY-" + c.Name, c.Formula))
            .Prepend("Name\tMz\tRt\tAdduct\tInChIKey\tFormula"));
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_scratch, recursive: true);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TheTableGivesTheParentAndTheNumberOfLabelsOfEveryForm(bool isAnnotated) {
        var rows = Run("tracking", TrackingMethod + (isAnnotated ? LibraryMethod : string.Empty));

        foreach (var compound in Compounds) {
            var parent = Find(rows, compound.Mz, compound.Rt);
            Assert.AreEqual(isAnnotated ? compound.Name : "Unknown", parent["Metabolite name"]);
            foreach (var labels in new[] { 0, 1, 2, 3, 4, compound.Carbons - 1, compound.Carbons }) {
                var row = Find(rows, compound.Mz + labels * SyntheticLcmsMzml.C13Spacing, compound.Rt);
                Assert.IsNotNull(row, $"{compound.Name} with {labels} labels has no row.");
                Assert.AreEqual(parent["Alignment ID"], row["Isotope tracking parent ID"], $"{compound.Name} with {labels} labels");
                Assert.AreEqual(labels.ToString(CultureInfo.InvariantCulture), row["Isotope tracking weight number"], $"{compound.Name} with {labels} labels");
            }
        }
    }

    /// <summary>The method file gives the references as IDs, so the run names the files before it reads them.</summary>
    [TestMethod]
    public void TheRunNamesTheLabelAndTheReferenceFiles() {
        Run("named", TrackingMethod, out var stdout);

        StringAssert.Contains(stdout, "Isotope label tracking: 13C, non-labeled reference file 0_unlabelled (ID 0), fully labeled reference file 2_fully (ID 2)");
    }

    /// <summary>Validate does not list the analysis files, so it can only refuse what no list of files could make right.</summary>
    [TestMethod]
    [DataRow("Non labeled reference ID: 3\n", "the non-labeled reference ID, 3, is not the ID of an analysis file (0 to 2)", false)]
    [DataRow("Set fully labeled reference file: True\nFully labeled reference ID: 3\n", "the fully labeled reference ID, 3, is not the ID of an analysis file (0 to 2)", false)]
    [DataRow("Non labeled reference ID: -1\n", "the non-labeled reference ID, -1, is not the ID of an analysis file", true)]
    [DataRow("Set fully labeled reference file: True\n", "must be another file than the non-labeled one", true)]
    [DataRow("Isotope tracking dictionary ID: 9\n", "9 is not the ID of a label", true)]
    [DataRow("Alignment light mode: True\n", "the light mode does not track isotope labels", true)]
    [DataRow("Use reference matched peaks only for alignment: True\n", "the alignment uses reference-matched peaks only", true)]
    public void SettingsThatCannotBeTrackedAreRefusedBeforeAnyFileIsRead(string lines, string reason, bool isRefusedByValidate) {
        var method = Path.Combine(_scratch, "method.txt");
        File.WriteAllText(method, CommonMethod + "Tracking isotope label: True\n" + lines);
        var output = Directory.CreateDirectory(Path.Combine(_scratch, "refused")).FullName;

        var (result, _, stderr) = Capture(() => RunLcms(output, method));
        var (validated, report, _) = Capture(() => MethodFileValidation.Validate("lcms", method, null));

        Assert.AreEqual(-1, result, stderr);
        StringAssert.Contains(stderr, reason);
        Assert.AreEqual(0, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Count(file => !file.EndsWith(".json")), "nothing was processed");
        Assert.AreEqual(isRefusedByValidate ? MethodFileValidation.WouldBeRefused : MethodFileValidation.WouldStart, validated, report);
        if (isRefusedByValidate) {
            StringAssert.Contains(report, reason);
        }
    }

    [TestMethod]
    public void ReferencesAreOnlyCheckedWhenLabelsAreTrackedInAnAlignment() {
        var method = Path.Combine(_scratch, "method.txt");
        foreach (var lines in new[] { "Tracking isotope label: False\n", "Tracking isotope label: True\nTogether with alignment: False\n" }) {
            File.WriteAllText(method, CommonMethod + "Non labeled reference ID: -1\n" + lines);

            var (validated, report, _) = Capture(() => MethodFileValidation.Validate("lcms", method, null));

            Assert.AreEqual(MethodFileValidation.WouldStart, validated, report);
        }
    }

    private const string CommonMethod = "Minimum peak height: 3000\nRetention time tolerance for alignment: 0.05\nNumber of threads: 2\n";
    private const string TrackingMethod = CommonMethod + "Tracking isotope label: True\nNon labeled reference ID: 0\nSet fully labeled reference file: True\nFully labeled reference ID: 2\nIsotope tracking dictionary ID: 0\n";
    private const string LibraryMethod = "Text DB file path: compounds.txt\nRT tolerance for Text-based annotation: 0.2\nAccurate MS1 tolerance for Text-based annotation: 0.01\n";

    private void Write(string name, Func<int, int, double> height) {
        var ions = Compounds.SelectMany(c => Enumerable.Range(0, c.Carbons + 1).Select(labels => (Mz: c.Mz + labels * SyntheticLcmsMzml.C13Spacing, c.Rt, Height: height(c.Carbons, labels))))
            .Where(ion => ion.Height > 0)
            .OrderBy(ion => ion.Mz)
            .ToArray();
        SyntheticLcmsMzml.Write(Path.Combine(_scratch, "raw", name + ".mzML"), ions, end: 8);
    }

    private int RunLcms(string output, string method) {
        return new LcmsProcess().Run(Path.Combine(_scratch, "raw"), output, method, isProjectSaved: false, targetMz: -1f, acquisitionType: AcquisitionType.DDA);
    }

    private static (int Result, string Stdout, string Stderr) Capture(Func<int> run) {
        var (originalOut, originalError) = (Console.Out, Console.Error);
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        try {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            return (run(), stdout.ToString(), stderr.ToString());
        }
        finally {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    private List<Dictionary<string, string>> Run(string name, string methodText) => Run(name, methodText, out _);

    private List<Dictionary<string, string>> Run(string name, string methodText, out string stdout) {
        var output = Path.Combine(_scratch, name);
        Directory.CreateDirectory(output);
        var method = Path.Combine(_scratch, name + ".method.txt");
        File.WriteAllText(method, methodText);
        (var result, stdout, var stderr) = Capture(() => RunLcms(output, method));
        Assert.AreEqual(0, result, stderr + stdout);
        var lines = File.ReadAllLines(Directory.GetFiles(output, "*_Height.txt").Single());
        var headerLine = Array.FindIndex(lines, line => line.StartsWith("Alignment ID\t"));
        var header = lines[headerLine].Split('\t');
        return lines.Skip(headerLine + 1)
            .Select(line => header.Zip(line.Split('\t'), (key, value) => (key, value)).GroupBy(pair => pair.key).ToDictionary(pair => pair.Key, pair => pair.First().value))
            .ToList();
    }

    private static Dictionary<string, string>? Find(IEnumerable<Dictionary<string, string>> rows, double mz, double rt) {
        return rows.SingleOrDefault(row => Math.Abs(Number(row["Average Mz"]) - mz) < .003 && Math.Abs(Number(row["Average Rt(min)"]) - rt) < .05);
    }

    private static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);
}
