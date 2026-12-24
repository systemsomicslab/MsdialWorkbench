using CompMs.Common.MessagePack;
using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Buffers;
using System.IO;

namespace CompMs.MsdialCore.Parameter.Tests;

[TestClass]
public class AlignmentLadderNoiseParameterTests
{
    [TestMethod]
    public void ProjectsSavedBeforeItHaveItOffWithTheDefaults() {
        // The array an older version wrote has its fields only, without nil placeholders for those added since.
        const int fields = 11;
        var reader = new MessagePackReader(MessagePackSerializer.Serialize(new AlignmentBaseParameter { RemoveLadderNoise = true, LadderNoiseMinRows = 60 }));
        Assert.IsTrue(reader.ReadArrayHeader() >= fields + 4);
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(buffer);
        writer.WriteArrayHeader(fields);
        for (int i = 0; i < fields; i++) writer.WriteRaw(reader.ReadRaw());
        writer.Flush();
        using var stream = new MemoryStream(buffer.WrittenSpan.ToArray());
        var restored = MessagePackDefaultHandler.LoadFromStream<AlignmentBaseParameter>(stream);
        Assert.IsFalse(restored.RemoveLadderNoise);
        var options = restored.GetLadderNoiseRowCleanupOptions();
        Assert.AreEqual((40d, 1, 10), (options.MaxRisePercent, options.MaxFiles, options.MinRows));
    }

    [TestMethod]
    public void SettingsAreSavedAndReported() {
        var parameter = new ParameterBase();
        CollectionAssert.Contains(parameter.ParametersAsText(), "Remove ladder noise at alignment: False");
        var alignment = parameter.AlignmentBaseParam;
        (alignment.RemoveLadderNoise, alignment.LadderNoiseMaxRisePercent, alignment.LadderNoiseMaxFiles, alignment.LadderNoiseMinRows) = (true, 32.5, 2, 15);
        foreach (var line in new[] {
            "Remove ladder noise at alignment: True", "Alignment ladder noise maximum rise: 32.5", "Alignment ladder noise maximum files: 2", "Alignment ladder noise minimum rows: 15",
        }) {
            CollectionAssert.Contains(parameter.ParametersAsText(), line);
        }

        using var stream = new MemoryStream();
        MessagePackDefaultHandler.SaveToStream(alignment, stream);
        stream.Position = 0;
        var restored = MessagePackDefaultHandler.LoadFromStream<AlignmentBaseParameter>(stream);
        Assert.IsTrue(restored.RemoveLadderNoise);
        var options = restored.GetLadderNoiseRowCleanupOptions();
        Assert.AreEqual((32.5, 2, 15), (options.MaxRisePercent, options.MaxFiles, options.MinRows), "A project keeps the numbers it was saved with.");
    }
}
