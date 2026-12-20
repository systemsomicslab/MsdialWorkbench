using CompMs.Common.MessagePack;
using MessagePack;
using CompMs.Common.Algorithm.PeakPick;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Buffers;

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
        // Reproduce an actual 18-field array, without nil placeholders for older numeric fields.
        var bytes = MessagePackSerializer.Serialize(new PeakPickBaseParameter { RemoveTailingPeakArtifacts = true });
        var reader = new MessagePackReader(bytes);
        Assert.AreEqual(19, reader.ReadArrayHeader());
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(buffer);
        writer.WriteArrayHeader(18);
        for (int i = 0; i < 18; i++) writer.WriteRaw(reader.ReadRaw());
        writer.Flush();
        using var stream = new MemoryStream(buffer.WrittenSpan.ToArray());
        var restored = MessagePackDefaultHandler.LoadFromStream<PeakPickBaseParameter>(stream);
        Assert.IsTrue(restored.RemoveTailingPeakArtifacts);
        Assert.AreEqual(TailingPeakCleanupStrength.Conservative, restored.TailingPeakCleanupStrength);
    }

    [MessagePackObject]
    public class LegacyPeakPickParameter
    {
        [Key(0)] public CompMs.Common.Enum.SmoothingMethod SmoothingMethod { get; set; }
    }
}
