using Microsoft.VisualStudio.TestTools.UnitTesting;
using MsdialCoreTestAppTests.Process;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace CompMs.App.Msdial.UiTests.Infrastructure;

internal sealed class CurationProject {
    private readonly string _root;
    public string ProjectFile { get; }

    public CurationProject(TestContext context) {
        // Keep generated paths short enough for the Windows project picker.
        _root = Path.Combine(Path.GetTempPath(), "MsdialUiTests", Guid.NewGuid().ToString("N"));
        ProjectFile = Create(context, _root);
    }

    public void Delete() => Directory.Delete(_root, recursive: true);

    private static string Create(TestContext context, string root) {
        var cli = RunParameters.Require(context, "MsdialConsoleDll");
        Assert.IsTrue(File.Exists(cli), $"Missing MS-DIAL console: {cli}");
        context.WriteLine($"Synthetic project directory: {root}");
        var raw = Directory.CreateDirectory(Path.Combine(root, "raw")).FullName;
        var output = Directory.CreateDirectory(Path.Combine(root, "project")).FullName;
        var method = Path.Combine(root, "method.txt");
        File.WriteAllLines(method, new[] { "Together with alignment: True", "Minimum peak height: 1000", "Number of threads: 2" });
        var compounds = new[] { (150.1, 1.5), (250.2, 3d), (305.15, 5.25), (350.3, 4.5), (450.4, 6d), (550.5, 7.5), (650.6, 9d) };
        foreach (var (name, shift) in new[] { ("sample-a", 0d), ("sample-b", 0.02d) }) {
            SyntheticLcmsMzml.Write(Path.Combine(raw, name + ".mzML"),
                compounds.Select(c => (c.Item1, c.Item2 + shift, 100000d)).ToArray());
        }

        using var process = Process.Start(new ProcessStartInfo("dotnet",
            $"\"{cli}\" lcms -i \"{raw}\" -o \"{output}\" -m \"{method}\" -p --acquisitiontype DDA") {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
        });
        if (!process.WaitForExit(120000)) {
            process.Kill();
            Assert.Fail("Timed out generating the synthetic LC-MS project.");
        }
        Assert.AreEqual(0, process.ExitCode, $"LC-MS processing failed in {root}");
        var files = Directory.GetFiles(raw, "*_tags.xml");
        Assert.AreEqual(3, files.Length, "Expected two samples and one alignment.");
        foreach (var file in files) {
            var document = XDocument.Load(file);
            // Legacy RT confirmation, manual confirmation, and one row with overflow.
            document.Root!.Element("Peaks")!.ReplaceNodes(
                new XElement("Peak", new XAttribute("Id", 0), new XElement("Tag", new XAttribute("Source", "MsdialLipidRtCheck/1.0"), 1)),
                new XElement("Peak", new XAttribute("Id", 1), new XElement("Tag", 1)),
                new XElement("Peak", new XAttribute("Id", 2), Enumerable.Range(1, 5).Select(id => new XElement("Tag", id))));
            document.Save(file);
        }
        return Directory.GetFiles(output, "*.mdproject").Single();
    }
}