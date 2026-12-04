using CompMs.App.MsdialConsole.Parser;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.IO;

namespace MsdialCoreTestAppTests.Parser;

[TestClass]
public sealed class MztabExportMethodKeyTests
{
    [TestMethod]
    [DataRow(MethodFileMode.Gcms)]
    [DataRow(MethodFileMode.Lcms)]
    [DataRow(MethodFileMode.Dims)]
    [DataRow(MethodFileMode.Imms)]
    [DataRow(MethodFileMode.Lcimms)]
    public void ConsoleDefaultsAndBothSwitchDirectionsAreAppliedAndRecorded(MethodFileMode mode)
    {
        var root = Path.Combine(Path.GetTempPath(), "msdial-mztab-key-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try {
            var path = Path.Combine(root, "method.txt");
            foreach (var (text, expected) in new[] { ("", true), ("True", true), ("False", false), ("True", true) }) {
                File.WriteAllText(path, text.Length == 0 ? "" : "Export as mztabM format: " + text);
                Assert.AreEqual(expected, Read(mode, path).IsExportedAsMzTabM, text);
                if (text.Length > 0) {
                    var report = JObject.Parse(File.ReadAllText(Path.ChangeExtension(path, ".keys.json")));
                    StringAssert.Contains(report["applied"]!.ToString(), "Export as mztabM format");
                    Assert.IsFalse(report["unrecognised"]!.ToString().Contains("Export as mztabM format"));
                }
            }
        }
        finally {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void GuiDefaultIsUnchangedAndInvalidSwitchIsNotApplied()
    {
        var parameter = new MsdialLcmsParameter();
        Assert.IsFalse(parameter.IsExportedAsMzTabM);
        parameter.IsExportedAsMzTabM = true;
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, "Export as mztabM format", "yes").IsUnusableValue);
        Assert.IsTrue(parameter.IsExportedAsMzTabM);
    }

    private static ParameterBase Read(MethodFileMode mode, string path) => mode switch {
        MethodFileMode.Gcms => ConfigParser.ReadForGcms(path),
        MethodFileMode.Lcms => ConfigParser.ReadForLcmsParameter(path),
        MethodFileMode.Dims => ConfigParser.ReadForDimsParameter(path),
        MethodFileMode.Imms => ConfigParser.ReadForImmsParameter(path),
        MethodFileMode.Lcimms => ConfigParser.ReadForLcImMsParameter(path),
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };
}
