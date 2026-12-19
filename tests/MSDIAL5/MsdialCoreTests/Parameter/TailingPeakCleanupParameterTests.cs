using CompMs.Common.MessagePack;
using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;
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
    }

    [TestMethod]
    public void BinaryAndMethodExportPreserveOptIn() {
        using var stream = new MemoryStream();
        var parameter = new ParameterBase { RemoveTailingPeakArtifacts = true };
        MessagePackDefaultHandler.SaveToStream(parameter.PeakPickBaseParam, stream);
        stream.Position = 0;
        Assert.IsTrue(MessagePackDefaultHandler.LoadFromStream<PeakPickBaseParameter>(stream).RemoveTailingPeakArtifacts);
        CollectionAssert.Contains(parameter.ParametersAsText(), "Remove tailing peak artifacts: True");
    }

    [MessagePackObject]
    public class LegacyPeakPickParameter
    {
        [Key(0)] public CompMs.Common.Enum.SmoothingMethod SmoothingMethod { get; set; }
    }
}
