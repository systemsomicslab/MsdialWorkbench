using CompMs.Common.Enum;
using CompMs.App.MsdialConsole.Process;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace MsdialCoreTestAppTests.Process;

[TestClass]
[TestCategory("Integration")]
public sealed class MztabExportSwitchTests
{
    [TestMethod]
    [DataRow("", true)]
    [DataRow("True", true)]
    [DataRow("False", false)]
    public void LcmsAlignmentWritesMztabUnlessExplicitlyDisabled(string value, bool expected)
    {
        var root = Path.Combine(Path.GetTempPath(), "msdial-mztab-export-" + Guid.NewGuid().ToString("N"));
        var input = Directory.CreateDirectory(Path.Combine(root, "raw")).FullName;
        var output = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        try {
            SyntheticLcmsMzml.Write(Path.Combine(input, "sample.mzML"), new[] { (200.1, 0.5, 100000d), (300.2, 1d, 100000d) }, end: 1.5);
            var method = Path.Combine(root, "method.txt");
            File.WriteAllText(method, "Together with alignment: True\nNumber of threads: 1\nRetention time end: 1.5\n"
                + (value.Length == 0 ? "" : "Export as mztabM format: " + value + "\n"));
            Assert.AreEqual(0, new LcmsProcess().Run(input, output, method, isProjectSaved: false, targetMz: -1, acquisitionType: AcquisitionType.DDA));
            Assert.AreEqual(expected ? 1 : 0, Directory.GetFiles(output, "*.mzTab").Length);
            Assert.AreEqual(1, Directory.GetFiles(output, "*.mdalign").Length, "Other exports remain enabled.");
        }
        finally {
            Directory.Delete(root, recursive: true);
        }
    }
}
