using CompMs.Common.Enum;
using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Process;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;

namespace MsdialCoreTestAppTests.Process;

[TestClass]
public sealed class ConsoleTargetModeTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void BothLibraryReadersPassTheSingleCliTargetToPeakDetection(bool multiAnnotatorReader)
    {
        var parameter = new MsdialLcmsParameter { MassSliceWidth = 0.1f };
        if (multiAnnotatorReader) {
            CommonProcess.ParseLibraries(parameter, 200.1f, Array.Empty<MspAnnotatorSetting>(), Array.Empty<TextAnnotatorSetting>(),
                out _, out _, out _, out _, out _, out _);
        }
        else {
            CommonProcess.ParseLibraries(parameter, 200.1f, out _, out _, out _, out _, out _, out _);
        }
        Assert.AreEqual(1, parameter.CompoundListInTargetMode.Count);
        Assert.AreEqual((double)200.1f, parameter.CompoundListInTargetMode.Single().PrecursorMz);
        Assert.AreEqual(parameter.MassSliceWidth, parameter.CompoundListInTargetMode.Single().MassTolerance);
    }

    [TestMethod]
    public void WithoutCliTargetTheNormalPeakDetectionPathRemainsSelected()
    {
        var parameter = new MsdialLcmsParameter();
        CommonProcess.ParseLibraries(parameter, -1f, out _, out _, out _, out _, out _, out _);
        Assert.AreEqual(0, parameter.CompoundListInTargetMode.Count);
    }
}

[TestClass]
[TestCategory("Integration")]
public sealed class ConsoleTargetModeIntegrationTests
{
    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void LcmsOnlyPicksTheRequestedMzInBothThreadPaths(int threads)
    {
        var root = Path.Combine(Path.GetTempPath(), "msdial-cli-target-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try {
            var input = Directory.CreateDirectory(Path.Combine(root, "raw")).FullName;
            var output = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
            SyntheticLcmsMzml.Write(Path.Combine(input, "sample.mzML"),
                new[] { (150.1, 0.3, 100000d), (200.1, 0.5, 100000d), (300.2, 0.7, 100000d) }, end: 1.5);
            var method = Path.Combine(root, "method.txt");
            File.WriteAllText(method, $"Together with alignment: False\nNumber of threads: {threads}\nMass slice width: 0.1\n");
            Assert.AreEqual(0, new LcmsProcess().Run(input, output, method, isProjectSaved: false, targetMz: 200.1f, acquisitionType: AcquisitionType.DDA));
            var lines = File.ReadAllLines(Path.Combine(output, "sample.mdpeak"));
            Assert.AreEqual(2, lines.Length, "One header and only the target peak.");
            StringAssert.Contains(lines[1], "200.1");
        }
        finally {
            Directory.Delete(root, recursive: true);
        }
    }
}
