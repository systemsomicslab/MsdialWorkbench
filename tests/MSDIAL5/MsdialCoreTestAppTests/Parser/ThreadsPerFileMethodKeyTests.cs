using CompMs.App.MsdialConsole.Parser;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MsdialCoreTestAppTests.Parser;

/// <summary>
/// "Threads per file": read by the LC-MS reader (0 automatic, a positive count fixed, anything else refused), unknown to
/// every other mode, written by the LC-MS template as 0, and the same line the LC-MS parameter text writes.
/// </summary>
[TestClass]
public sealed class ThreadsPerFileMethodKeyTests
{
    [TestMethod]
    [DataRow("0", 0)]
    [DataRow("6", 6)]
    [DataRow("4.0", 4)]
    public void ReadForLcms_AppliesTheKey(string value, int expected)
    {
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", $"Number of threads: 16\nThreads per file: {value}\n");

        var parameter = ConfigParser.ReadForLcmsParameter(methodFile);

        Assert.AreEqual(expected, parameter.ProcessBaseParam.ThreadsPerFile);
        Assert.AreEqual(16, parameter.NumThreads);
        CollectionAssert.Contains(RecordedKeys(methodFile, "applied"), "Threads per file");
    }

    [TestMethod]
    public void ReadForLcms_WithoutTheKeyTheBudgetIsAutomatic()
    {
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", "Number of threads: 16\n");

        Assert.AreEqual(0, ConfigParser.ReadForLcmsParameter(methodFile).ProcessBaseParam.ThreadsPerFile);
    }

    [TestMethod]
    [DataRow("-1")]
    [DataRow("2.5")]
    [DataRow("auto")]
    public void ReadForLcms_RefusesAnUnusableValue(string value)
    {
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", $"Threads per file: {value}\n");

        var parameter = ConfigParser.ReadForLcmsParameter(methodFile);

        CollectionAssert.AreEqual(new[] { $"Threads per file: {value}" }, RecordedKeys(methodFile, "unusable"));
        Assert.AreEqual(0, parameter.ProcessBaseParam.ThreadsPerFile, "the run used the default");
    }

    /// <summary>Only LC-MS file processing sizes its threads from the key, so every other mode reports it as having no effect.</summary>
    [TestMethod]
    public void OtherModes_ReportTheKeyAsUnrecognised()
    {
        var readers = new (string Mode, Action<string> Read)[] {
            ("gcms", path => ConfigParser.ReadForGcms(path)),
            ("dims", path => ConfigParser.ReadForDimsParameter(path)),
            ("imms", path => ConfigParser.ReadForImmsParameter(path)),
            ("lcimms", path => ConfigParser.ReadForLcImMsParameter(path)),
        };
        using var directory = new TemporaryDirectory();
        foreach (var (mode, read) in readers) {
            var methodFile = directory.CreateFile($"{mode}.txt", "Threads per file: 4\n");

            read(methodFile);

            CollectionAssert.AreEqual(new[] { "Threads per file" }, RecordedKeys(methodFile, "unrecognised"), mode);
        }
    }

    /// <summary>The parameter text writes the key beside "Number of threads", and the line reads back as the same setting.</summary>
    [TestMethod]
    public void TheParameterTextLineReadsBackAsTheSameSetting()
    {
        var written = new MsdialLcmsParameter();
        written.ProcessBaseParam.ThreadsPerFile = 6;
        var text = written.ParametersAsText();
        var index = text.IndexOf("Threads per file: 6");
        Assert.IsTrue(index > 0);
        StringAssert.StartsWith(text[index - 1], "Number of threads: ");

        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", text[index] + "\n");
        Assert.AreEqual(6, ConfigParser.ReadForLcmsParameter(methodFile).ProcessBaseParam.ThreadsPerFile);
    }

    [TestMethod]
    public void OnlyTheLcmsParameterTextHasTheKey()
    {
        Assert.IsTrue(new MsdialLcmsParameter().ParametersAsText().Contains("Threads per file: 0"));
        Assert.IsFalse(new MsdialLcImMsParameter().ParametersAsText().Any(line => line.StartsWith("Threads per file", StringComparison.Ordinal)), "LC-IM-MS does not read it");
    }

    [TestMethod]
    public void TheLcmsTemplateWritesTheAutomaticBudget()
    {
        StringAssert.Contains(MethodFileTemplate.Create(MethodFileMode.Lcms), "\nThreads per file: 0\n");
        foreach (var mode in new[] { MethodFileMode.Gcms, MethodFileMode.Dims, MethodFileMode.Imms, MethodFileMode.Lcimms }) {
            Assert.IsFalse(MethodFileTemplate.Create(mode).Contains("Threads per file"), mode.ToString());
        }
    }

    private static List<string> RecordedKeys(string methodFile, string list)
    {
        var record = Path.Combine(
            Path.GetDirectoryName(methodFile)!,
            Path.GetFileNameWithoutExtension(methodFile) + ".keys.json");
        return JObject.Parse(File.ReadAllText(record))[list]!.Select(item => (string)item!).ToList();
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "MsdialCoreTestAppTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string CreateFile(string name, string content = "")
        {
            var path = System.IO.Path.Combine(Path, name);
            File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return path;
        }

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
