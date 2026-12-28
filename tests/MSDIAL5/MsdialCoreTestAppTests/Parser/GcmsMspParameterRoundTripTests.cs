using CompMs.App.MsdialConsole.Parser;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace MsdialCoreTestAppTests.Parser;

[TestClass]
public sealed class GcmsMspParameterRoundTripTests
{
    private const string Ms2ToleranceKey = "MS2 tolerance for MSP-based annotation";

    [TestMethod]
    public void GcmsTextParameterExportRoundTripsMs2Tolerance()
    {
        var exported = new MsdialGcmsParameter();
        exported.MspSearchParam.Ms2Tolerance = 0.037f;
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", string.Join(Environment.NewLine, exported.ParametersAsText()));

        var imported = ConfigParser.ReadForGcms(methodFile);

        Assert.AreEqual(0.037f, imported.MspSearchParam.Ms2Tolerance);
    }

    [TestMethod]
    public void LegacyGcmsTextWithoutMs2ToleranceKeepsExistingValue()
    {
        var exported = new MsdialGcmsParameter();
        exported.MspSearchParam.Ms2Tolerance = 0.037f;
        var imported = new MsdialGcmsParameter();
        imported.MspSearchParam.Ms2Tolerance = 0.123f;

        foreach (var line in exported.ParametersAsText().Where(line => !line.StartsWith(Ms2ToleranceKey + ":", StringComparison.Ordinal))) {
            var separator = line.IndexOf(": ", StringComparison.Ordinal);
            if (separator < 0) {
                continue;
            }
            var outcome = ConfigParser.ReadCommonParameter(imported, line[..separator], line[(separator + 2)..]);
            Assert.IsFalse(outcome.IsUnusableValue, line);
        }

        Assert.AreEqual(0.123f, imported.MspSearchParam.Ms2Tolerance);
    }

    [TestMethod]
    public void GcmsMspAmplitudeAndMatchThresholdsRoundTrip()
    {
        var exported = new MsdialGcmsParameter();
        exported.MspSearchParam.RelativeAmpCutoff = 0.012f;
        exported.MspSearchParam.AbsoluteAmpCutoff = 15f;
        exported.MspSearchParam.MatchedPeaksPercentageCutOff = 0.35f;
        exported.MspSearchParam.MinimumSpectrumMatch = 4;
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", string.Join(Environment.NewLine, exported.ParametersAsText()));

        var imported = ConfigParser.ReadForGcms(methodFile);

        Assert.AreEqual(0.012f, imported.MspSearchParam.RelativeAmpCutoff, 1e-7f);
        Assert.AreEqual(15f, imported.MspSearchParam.AbsoluteAmpCutoff);
        Assert.AreEqual(0.35f, imported.MspSearchParam.MatchedPeaksPercentageCutOff);
        Assert.AreEqual(4f, imported.MspSearchParam.MinimumSpectrumMatch);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), nameof(GcmsMspParameterRoundTripTests), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string CreateFile(string name, string contents)
        {
            var path = System.IO.Path.Combine(Path, name);
            File.WriteAllText(path, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return path;
        }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
