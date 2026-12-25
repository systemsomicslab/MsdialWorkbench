using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.MessagePack;
using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Buffers;
using System.Globalization;
using System.IO;

namespace CompMs.MsdialCore.Parameter.Tests;

[TestClass]
public class LadderNoiseCleanupParameterTests
{
    [DataTestMethod]
    [DataRow(17)]
    [DataRow(19)]
    [DataRow(25)]
    public void ProjectsSavedBeforeItHaveItOffWithTheDefaults(int fields) {
        // The array an older version wrote has its fields only, without nil placeholders for those added since.
        var reader = new MessagePackReader(MessagePackSerializer.Serialize(new PeakPickBaseParameter { RemoveLadderNoise = true, LadderNoiseRippleWindow = 60 }));
        Assert.AreEqual(33, reader.ReadArrayHeader());
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(buffer);
        writer.WriteArrayHeader(fields);
        for (int i = 0; i < fields; i++) writer.WriteRaw(reader.ReadRaw());
        writer.Flush();
        using var stream = new MemoryStream(buffer.WrittenSpan.ToArray());
        var restored = MessagePackDefaultHandler.LoadFromStream<PeakPickBaseParameter>(stream);
        Assert.IsFalse(restored.RemoveLadderNoise);
        AssertSettings(LadderNoiseCleanupOptions.Default, restored.GetLadderNoiseCleanupOptions());
    }

    [TestMethod]
    public void SettingsAreSavedAndReported() {
        var parameter = new ParameterBase();
        Assert.IsFalse(parameter.PeakPickBaseParam.RemoveLadderNoise);
        CollectionAssert.Contains(parameter.ParametersAsText(), "Remove ladder noise: False");
        parameter.PeakPickBaseParam.RemoveLadderNoise = true;
        parameter.PeakPickBaseParam.LadderNoiseMinRippleRatio = 1.5;
        parameter.PeakPickBaseParam.LadderNoiseMaxProminencePercent = 30;
        parameter.PeakPickBaseParam.LadderNoiseRippleWindow = 60;
        parameter.PeakPickBaseParam.LadderNoiseMinRipples = 8;
        parameter.PeakPickBaseParam.RemoveRegularLadders = false;
        parameter.PeakPickBaseParam.RegularLadderMinPeaks = 12;
        parameter.PeakPickBaseParam.RegularLadderMaxSpacingVariationPercent = 7.5;

        using var stream = new MemoryStream();
        MessagePackDefaultHandler.SaveToStream(parameter.PeakPickBaseParam, stream);
        stream.Position = 0;
        var restored = MessagePackDefaultHandler.LoadFromStream<PeakPickBaseParameter>(stream);
        Assert.IsTrue(restored.RemoveLadderNoise);
        AssertSettings(new LadderNoiseCleanupOptions(1.5, 30, 60, 8, false, 12, 7.5), restored.GetLadderNoiseCleanupOptions());

        var culture = CultureInfo.CurrentCulture;
        try {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var text = parameter.ParametersAsText();
            foreach (var line in new[] {
                "Remove ladder noise: True", "Ladder noise minimum ratio to ripples: 1.5", "Ladder noise maximum prominence: 30",
                "Ladder noise ripple window: 60", "Ladder noise minimum ripples: 8", "Remove regular ladders: False",
                "Regular ladder minimum peaks: 12", "Regular ladder maximum spacing variation: 7.5",
            }) {
                CollectionAssert.Contains(text, line);
            }
        }
        finally {
            CultureInfo.CurrentCulture = culture;
        }
    }

    private static void AssertSettings(LadderNoiseCleanupOptions expected, LadderNoiseCleanupOptions actual) {
        Assert.AreEqual(expected.MinRippleRatio, actual.MinRippleRatio);
        Assert.AreEqual(expected.MaxProminencePercent, actual.MaxProminencePercent);
        Assert.AreEqual(expected.RippleWindow, actual.RippleWindow);
        Assert.AreEqual(expected.MinRipples, actual.MinRipples);
        Assert.AreEqual(expected.RemoveRegularLadders, actual.RemoveRegularLadders);
        Assert.AreEqual(expected.MinRegularPeaks, actual.MinRegularPeaks);
        Assert.AreEqual(expected.MaxSpacingVariationPercent, actual.MaxSpacingVariationPercent);
    }
}
