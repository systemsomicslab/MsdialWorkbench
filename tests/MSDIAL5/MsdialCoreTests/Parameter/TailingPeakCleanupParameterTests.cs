using CompMs.Common.MessagePack;
using MessagePack;
using CompMs.Common.Algorithm.PeakPick;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Buffers;
using System.Globalization;
using System.IO;

namespace CompMs.MsdialCore.Parameter.Tests;

[TestClass]
public class TailingPeakCleanupParameterTests
{
    [TestMethod]
    public void DefaultAndOldProjectsKeepCleanupOff() {
        Assert.IsFalse(new PeakPickBaseParameter().RemoveTailingPeakArtifacts);
        using var stream = new MemoryStream();
        MessagePackDefaultHandler.SaveToStream(new LegacyPeakPickParameter(), stream);
        stream.Position = 0;
        var restored = MessagePackDefaultHandler.LoadFromStream<PeakPickBaseParameter>(stream);
        Assert.IsFalse(restored.RemoveTailingPeakArtifacts);
        Assert.AreEqual(TailingPeakCleanupStrength.Conservative, restored.TailingPeakCleanupStrength);
    }

    [TestMethod]
    public void BinaryAndMethodExportPreserveOptIn() {
        using var stream = new MemoryStream();
        var parameter = new ParameterBase { RemoveTailingPeakArtifacts = true, TailingPeakCleanupStrength = TailingPeakCleanupStrength.Strong };
        MessagePackDefaultHandler.SaveToStream(parameter.PeakPickBaseParam, stream);
        stream.Position = 0;
        var restored = MessagePackDefaultHandler.LoadFromStream<PeakPickBaseParameter>(stream);
        Assert.IsTrue(restored.RemoveTailingPeakArtifacts);
        Assert.AreEqual(TailingPeakCleanupStrength.Strong, restored.TailingPeakCleanupStrength);
        CollectionAssert.Contains(parameter.ParametersAsText(), "Remove tailing peak artifacts: True");
        CollectionAssert.Contains(parameter.ParametersAsText(), "Tailing peak cleanup strength: Strong");
    }

    [TestMethod]
    public void FirstExperimentalProjectsKeepConservativeStrengthWhenEnabled() {
        var restored = SavedWith(18, new PeakPickBaseParameter { RemoveTailingPeakArtifacts = true });
        Assert.IsTrue(restored.RemoveTailingPeakArtifacts);
        Assert.AreEqual(TailingPeakCleanupStrength.Conservative, restored.TailingPeakCleanupStrength);
        AssertLimits(TailingPeakCleanupOptions.ForStrength(TailingPeakCleanupStrength.Conservative), restored.GetTailingPeakCleanupOptions());
    }

    [DataTestMethod]
    [DataRow(TailingPeakCleanupStrength.Conservative)]
    [DataRow(TailingPeakCleanupStrength.Balanced)]
    [DataRow(TailingPeakCleanupStrength.Strong)]
    public void ProjectsSavedWithAStrengthOnlyKeepItsLimits(TailingPeakCleanupStrength strength) {
        var restored = SavedWith(19, new PeakPickBaseParameter { RemoveTailingPeakArtifacts = true, TailingPeakCleanupStrength = strength });
        Assert.AreEqual(strength, restored.TailingPeakCleanupStrength);
        Assert.IsNull(restored.TailingPeakMaxHeightPercent);
        Assert.IsNull(restored.TailingPeakMinRawSupport);
        AssertLimits(TailingPeakCleanupOptions.ForStrength(strength), restored.GetTailingPeakCleanupOptions());
    }

    [TestMethod]
    public void LimitsSetByNumberAreSavedAndWinOverTheStrength() {
        using var stream = new MemoryStream();
        var parameter = new ParameterBase { TailingPeakCleanupStrength = TailingPeakCleanupStrength.Strong };
        parameter.PeakPickBaseParam.TailingPeakMaxHeightPercent = 35.5;
        parameter.PeakPickBaseParam.TailingPeakMinRawSupport = 0;
        MessagePackDefaultHandler.SaveToStream(parameter.PeakPickBaseParam, stream);
        stream.Position = 0;
        var restored = MessagePackDefaultHandler.LoadFromStream<PeakPickBaseParameter>(stream);
        AssertLimits(new TailingPeakCleanupOptions(35.5, 60, 150, 10, 4, 0), restored.GetTailingPeakCleanupOptions());
    }

    [TestMethod]
    public void ReportWritesEveryLimitTheCleanupUsesWithADecimalPoint() {
        var parameter = new ParameterBase { TailingPeakCleanupStrength = TailingPeakCleanupStrength.Balanced };
        parameter.PeakPickBaseParam.TailingPeakMinDeclinePercent = 2.5;
        var culture = CultureInfo.CurrentCulture;
        try {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var text = parameter.ParametersAsText();
            foreach (var line in new[] {
                "Tailing peak maximum height: 30", "Tailing peak maximum prominence: 40", "Tailing peak maximum width: 100",
                "Tailing peak maximum distance: 8", "Tailing peak minimum decline: 2.5", "Tailing peak minimum raw support: 3",
            }) {
                CollectionAssert.Contains(text, line);
            }
        }
        finally {
            CultureInfo.CurrentCulture = culture;
        }
    }

    private static void AssertLimits(TailingPeakCleanupOptions expected, TailingPeakCleanupOptions actual) {
        Assert.AreEqual(expected.MaxHeightPercent, actual.MaxHeightPercent);
        Assert.AreEqual(expected.MaxProminencePercent, actual.MaxProminencePercent);
        Assert.AreEqual(expected.MaxWidthPercent, actual.MaxWidthPercent);
        Assert.AreEqual(expected.MaxDistance, actual.MaxDistance);
        Assert.AreEqual(expected.MinDeclinePercent, actual.MinDeclinePercent);
        Assert.AreEqual(expected.MinRawSupport, actual.MinRawSupport);
    }

    // The array an older version wrote: its fields only, without nil placeholders for those added since.
    private static PeakPickBaseParameter SavedWith(int fields, PeakPickBaseParameter parameter) {
        var reader = new MessagePackReader(MessagePackSerializer.Serialize(parameter));
        Assert.IsTrue(reader.ReadArrayHeader() > fields);
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(buffer);
        writer.WriteArrayHeader(fields);
        for (int i = 0; i < fields; i++) writer.WriteRaw(reader.ReadRaw());
        writer.Flush();
        using var stream = new MemoryStream(buffer.WrittenSpan.ToArray());
        return MessagePackDefaultHandler.LoadFromStream<PeakPickBaseParameter>(stream);
    }

    [MessagePackObject]
    public class LegacyPeakPickParameter
    {
        [Key(0)] public CompMs.Common.Enum.SmoothingMethod SmoothingMethod { get; set; }
    }
}
