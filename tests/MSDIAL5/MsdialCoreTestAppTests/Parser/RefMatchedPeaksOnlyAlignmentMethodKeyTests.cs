using CompMs.App.MsdialConsole.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MsdialCoreTestAppTests.Parser;

/// <summary>
/// "Use reference matched peaks only for alignment" sets AlignmentBaseParameter.UseRefMatchedPeaksOnly, which the GUI
/// offers as "Do alignment for ref.matched peaks only". Only the LC-MS and GC-MS peak joiners read it, so only their
/// templates write it, and a DIMS, IMMS or LC-IMMS method file that sets it is told it has no effect.
/// </summary>
[TestClass]
public sealed class RefMatchedPeaksOnlyAlignmentMethodKeyTests
{
    private const string Key = "Use reference matched peaks only for alignment";
    private const string OffLine = "\n" + Key + ": False\n";

    [DataTestMethod]
    [DataRow(MethodFileMode.Gcms)]
    [DataRow(MethodFileMode.Lcms)]
    public void TheTemplatesOfTheJoinersThatReadItOfferItOff(MethodFileMode mode)
    {
        StringAssert.Contains(MethodFileTemplate.Create(mode), OffLine);
    }

    [DataTestMethod]
    [DataRow(MethodFileMode.Dims)]
    [DataRow(MethodFileMode.Imms)]
    [DataRow(MethodFileMode.Lcimms)]
    public void TheOtherTemplatesDoNotOfferIt(MethodFileMode mode)
    {
        Assert.IsFalse(MethodFileTemplate.Create(mode).Contains(Key));
    }

    [TestMethod]
    public void AGcmsMethodFileTurnsItOn()
    {
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", TurnedOn(MethodFileMode.Gcms));

        var parameter = ConfigParser.ReadForGcms(methodFile);

        Assert.IsTrue(parameter.AlignmentBaseParam.UseRefMatchedPeaksOnly);
        CollectionAssert.Contains(Applied(methodFile), Key);
    }

    [TestMethod]
    public void AnLcmsMethodFileTurnsItOn()
    {
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", TurnedOn(MethodFileMode.Lcms));

        var parameter = ConfigParser.ReadForLcmsParameter(methodFile);

        Assert.IsTrue(parameter.AlignmentBaseParam.UseRefMatchedPeaksOnly);
        CollectionAssert.Contains(Applied(methodFile), Key);
    }

    [DataTestMethod]
    [DataRow(MethodFileMode.Dims)]
    [DataRow(MethodFileMode.Imms)]
    [DataRow(MethodFileMode.Lcimms)]
    public void AMethodFileWhoseAlignmentDoesNotReadItIsToldSo(MethodFileMode mode)
    {
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", MethodFileTemplate.Create(mode) + "\n" + Key + ": True\n");

        var output = CapturingConsole(() => {
            switch (mode) {
                case MethodFileMode.Dims: ConfigParser.ReadForDimsParameter(methodFile); break;
                case MethodFileMode.Imms: ConfigParser.ReadForImmsParameter(methodFile); break;
                default: ConfigParser.ReadForLcImMsParameter(methodFile); break;
            }
        });

        var record = Record(methodFile);
        CollectionAssert.Contains(record["overridden"]!.Select(entry => (string)entry["key"]!).ToList(), Key);
        CollectionAssert.DoesNotContain(Applied(methodFile), Key);
        StringAssert.Contains(output, $"'{Key}: True' is not used");
    }

    private static string TurnedOn(MethodFileMode mode)
    {
        var template = MethodFileTemplate.Create(mode);
        var index = template.IndexOf(OffLine, StringComparison.Ordinal);
        Assert.IsTrue(index >= 0, $"'{OffLine.Trim()}' is not in the {mode} template");
        return template.Substring(0, index) + "\n" + Key + ": True\n" + template.Substring(index + OffLine.Length);
    }

    private static string CapturingConsole(Action read)
    {
        var original = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            read();
        }
        finally
        {
            Console.SetOut(original);
        }
        return writer.ToString();
    }

    private static List<string> Applied(string methodFile)
    {
        return Record(methodFile)["applied"]!.Select(entry => (string)entry!).ToList();
    }

    private static JObject Record(string methodFile)
    {
        return JObject.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(methodFile)!, "method.keys.json")));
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
