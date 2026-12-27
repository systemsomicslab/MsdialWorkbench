using CompMs.Common.MessagePack;
using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Buffers;
using System.IO;

namespace CompMs.MsdialCore.Parameter.Tests;

[TestClass]
public class JoinDividedRowsParameterTests
{
    [TestMethod]
    public void ItIsOffInNewProjectsAndInThoseSavedBeforeIt() {
        Assert.IsFalse(new AlignmentBaseParameter().JoinDividedRows);

        // The array an older version wrote ends before this field.
        const int fields = 15;
        var reader = new MessagePackReader(MessagePackSerializer.Serialize(new AlignmentBaseParameter { JoinDividedRows = true, LadderNoiseMinRows = 60 }));
        Assert.IsTrue(reader.ReadArrayHeader() > fields);
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(buffer);
        writer.WriteArrayHeader(fields);
        for (var i = 0; i < fields; i++) {
            writer.WriteRaw(reader.ReadRaw());
        }
        writer.Flush();
        using var stream = new MemoryStream(buffer.WrittenSpan.ToArray());
        var restored = MessagePackDefaultHandler.LoadFromStream<AlignmentBaseParameter>(stream);
        Assert.IsFalse(restored.JoinDividedRows);
        Assert.AreEqual(60, restored.LadderNoiseMinRows);
    }

    [TestMethod]
    public void ItIsSavedAndReported() {
        var parameter = new ParameterBase();
        CollectionAssert.Contains(parameter.ParametersAsText(), "Join divided rows at alignment: False");
        parameter.AlignmentBaseParam.JoinDividedRows = true;
        CollectionAssert.Contains(parameter.ParametersAsText(), "Join divided rows at alignment: True");

        using var stream = new MemoryStream();
        MessagePackDefaultHandler.SaveToStream(parameter.AlignmentBaseParam, stream);
        stream.Position = 0;
        Assert.IsTrue(MessagePackDefaultHandler.LoadFromStream<AlignmentBaseParameter>(stream).JoinDividedRows);
    }
}
