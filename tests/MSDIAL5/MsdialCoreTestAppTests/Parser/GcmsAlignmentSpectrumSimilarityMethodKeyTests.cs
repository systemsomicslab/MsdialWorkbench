using CompMs.App.MsdialConsole.Parser;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MsdialCoreTestAppTests.Parser;

/// <summary>
/// The GC-MS alignment's similarity threshold and EI weight, which GcmsPeakJoiner reads, are
/// "EI similarity tolerance / factor for GC-MS alignment" in a method file. The generic "Spectrum
/// similarity tolerance / factor for alignment" is in every parameter file MS-DIAL 5 releases wrote,
/// at 0.8 and 0.5, and no release applied it to GC-MS, so a GC-MS method file's generic lines are
/// reported and not applied. GC-MS alignment reads no MS1 alignment setting either.
/// </summary>
[TestClass]
public sealed class GcmsAlignmentSpectrumSimilarityMethodKeyTests
{
    private const string ToleranceKey = "EI similarity tolerance for GC-MS alignment";
    private const string FactorKey = "EI similarity factor for GC-MS alignment";
    private const string GenericToleranceKey = "Spectrum similarity tolerance for alignment";
    private const string GenericFactorKey = "Spectrum similarity factor for alignment";
    private const string ToleranceLine = "\n" + ToleranceKey + ": 0.5\n";
    private const string FactorLine = "\n" + FactorKey + ": 0.5\n";

    [TestMethod]
    public void TheGcmsTemplateWritesTheGcmsKeysAndNoOtherAlignmentSimilaritySetting()
    {
        var template = MethodFileTemplate.Create(MethodFileMode.Gcms);

        // 0.5, the GC-MS default, not the 0.8 that the alignment parameter starts with elsewhere.
        StringAssert.Contains(template, ToleranceLine);
        StringAssert.Contains(template, FactorLine);
        var keys = template.Split('\n')
            .Where(line => !line.StartsWith("#", StringComparison.Ordinal) && line.Contains(':'))
            .Select(line => line.Substring(0, line.IndexOf(':')).Trim())
            .ToList();
        CollectionAssert.DoesNotContain(keys, GenericToleranceKey);
        CollectionAssert.DoesNotContain(keys, GenericFactorKey);
        CollectionAssert.DoesNotContain(keys, "MS1 tolerance for alignment");
        CollectionAssert.DoesNotContain(keys, "MS1 factor for alignment");
    }

    [TestMethod]
    [DataRow("0.65", "0.3")]
    // The tolerance released parameter files carry under the generic key: written under the GC-MS key, it applies.
    [DataRow("0.8", "0.5")]
    public void AGcmsMethodFileSetsTheSettingsTheJoinerReads(string tolerance, string factor)
    {
        var template = GcmsTemplateWith($"{ToleranceKey}: {tolerance}", $"{FactorKey}: {factor}");
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", template);

        var output = ReadCapturingConsole(methodFile, out var parameter);

        Assert.AreEqual(Float(tolerance), parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
        Assert.AreEqual(Float(factor), parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor);
        var record = Record(methodFile);
        CollectionAssert.Contains(Keys(record, "applied"), ToleranceKey);
        CollectionAssert.Contains(Keys(record, "applied"), FactorKey);
        Assert.AreEqual(0, record["overridden"]!.Count());
        Assert.IsFalse(output.Contains("is not used"), output);
    }

    [TestMethod]
    public void TheGenericKeysOfAGcmsMethodFileAreReportedAndNotApplied()
    {
        // A GC-MS parameter file as MS-DIAL 5 releases wrote it: the generic keys and no GC-MS key.
        // The factor is not the default, so that applying it would show.
        var template = GcmsTemplateWith($"{GenericToleranceKey}: 0.8", $"{GenericFactorKey}: 0.3");
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", template);

        var output = ReadCapturingConsole(methodFile, out var parameter);

        Assert.AreEqual(0.5f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
        Assert.AreEqual(0.5f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor);
        var record = Record(methodFile);
        var overridden = record["overridden"]!.ToDictionary(entry => (string)entry["key"]!, entry => (string?)entry["value"]);
        Assert.AreEqual("0.8", overridden[GenericToleranceKey]);
        Assert.AreEqual("0.3", overridden[GenericFactorKey]);
        CollectionAssert.DoesNotContain(Keys(record, "applied"), GenericToleranceKey);
        CollectionAssert.DoesNotContain(Keys(record, "applied"), GenericFactorKey);
        CollectionAssert.DoesNotContain(Keys(record, "unrecognised"), GenericToleranceKey);
        CollectionAssert.DoesNotContain(Keys(record, "unrecognised"), GenericFactorKey);
        StringAssert.Contains(output,
            $"'{GenericToleranceKey}: 0.8' is not used: written by MS-DIAL 5 releases without effect on GC-MS; set '{ToleranceKey}' instead (0.5 in this run)");
        StringAssert.Contains(output,
            $"'{GenericFactorKey}: 0.3' is not used: written by MS-DIAL 5 releases without effect on GC-MS; set '{FactorKey}' instead (0.5 in this run)");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void TheGcmsKeyIsAppliedWhereverTheGenericKeyIsWritten(bool genericFirst)
    {
        // A released parameter file to which the GC-MS key was added, before or after the generic line.
        var template = genericFirst
            ? GcmsTemplateWith($"{GenericToleranceKey}: 0.8", $"{ToleranceKey}: 0.65")
            : GcmsTemplateWith($"{ToleranceKey}: 0.65", $"{GenericToleranceKey}: 0.8");
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", template);

        var output = ReadCapturingConsole(methodFile, out var parameter);

        Assert.AreEqual(0.65f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
        StringAssert.Contains(output,
            $"'{GenericToleranceKey}: 0.8' is not used: written by MS-DIAL 5 releases without effect on GC-MS; this file's '{ToleranceKey}: 0.65' applies instead.");
        // The file sets the GC-MS key, so it is not asked for.
        Assert.IsFalse(output.Contains($"set '{ToleranceKey}' instead"), output);
    }

    [TestMethod]
    public void AGenericKeyWrittenTwiceIsReportedOnlyAsNotUsed()
    {
        // A released parameter file to which a corrected generic line was appended.
        var template = GcmsTemplateWith($"{GenericToleranceKey}: 0.8", $"{GenericToleranceKey}: 0.6");
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", template);

        var output = ReadCapturingConsole(methodFile, out var parameter);

        Assert.AreEqual(0.5f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
        StringAssert.Contains(output, $"'{GenericToleranceKey}' is written on 2 lines; the run uses none of them, as reported below.");
        StringAssert.Contains(output, $"'{GenericToleranceKey}: 0.6' is not used:");
        Assert.IsFalse(output.Contains("the last line applied was used"), output);
        var record = Record(methodFile);
        var repeated = record["repeated"]!.Single(entry => (string)entry["key"]! == GenericToleranceKey);
        Assert.AreEqual(2, (int)repeated["lines"]!);
        Assert.AreEqual(JTokenType.Null, repeated["used"]!.Type);
        var overridden = record["overridden"]!.Single(entry => (string)entry["key"]! == GenericToleranceKey);
        Assert.AreEqual("0.6", (string?)overridden["value"]);
    }

    [TestMethod]
    public void TheCommonReaderDoesNotGiveAGcmsParameterTheGenericKeys()
    {
        // The Console and the GUI report these lines before they reach the common reader; another caller is told
        // the key is unknown and the GC-MS default stays.
        var gcms = new MsdialGcmsParameter();
        Assert.IsTrue(ConfigParser.ReadCommonParameter(gcms, GenericToleranceKey, "0.8").IsUnknownKey);
        Assert.IsTrue(ConfigParser.ReadCommonParameter(gcms, GenericFactorKey, "0.3").IsUnknownKey);
        Assert.AreEqual(0.5f, gcms.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
        Assert.AreEqual(0.5f, gcms.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor);

        var lcms = new MsdialLcmsParameter();
        Assert.IsTrue(ConfigParser.ReadCommonParameter(lcms, GenericToleranceKey, "0.65").IsApplied);
        Assert.AreEqual(0.65f, lcms.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
    }

    [TestMethod]
    public void AnLcmsMethodFileStillAppliesTheGenericKeysAndDoesNotReadTheGcmsKeys()
    {
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt",
            $"{GenericToleranceKey}: 0.65\n{GenericFactorKey}: 0.3\n{ToleranceKey}: 0.4\n{FactorKey}: 0.2\n");

        var parameter = RecordedReads.Lcms(methodFile);

        Assert.AreEqual(0.65f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
        Assert.AreEqual(0.3f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor);
        var record = Record(methodFile);
        CollectionAssert.Contains(Keys(record, "applied"), GenericToleranceKey);
        CollectionAssert.Contains(Keys(record, "applied"), GenericFactorKey);
        CollectionAssert.Contains(Keys(record, "unrecognised"), ToleranceKey);
        CollectionAssert.Contains(Keys(record, "unrecognised"), FactorKey);
        Assert.AreEqual(0, record["overridden"]!.Count());
    }

    [TestMethod]
    [DataRow("en-US")]
    // A decimal comma: the GC-MS keys are written invariantly, whatever the culture.
    [DataRow("de-DE")]
    public void AGcmsParameterExportIsReadBackWithItsEiSimilaritySettings(string culture)
    {
        // A GC-MS project's parameter export (GUI Export > Parameter, and the file saved after each
        // processing) writes the GC-MS keys, so the Console reads the dialog's settings back.
        var written = new MsdialGcmsParameter();
        written.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance = 0.65f;
        written.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor = 0.3f;
        List<string> text;
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            text = written.ParametersAsText();
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }

        CollectionAssert.Contains(text, $"{ToleranceKey}: 0.65");
        CollectionAssert.Contains(text, $"{FactorKey}: 0.3");
        Assert.IsFalse(text.Any(line => line.StartsWith(GenericToleranceKey, StringComparison.OrdinalIgnoreCase)), string.Join("\n", text));
        Assert.IsFalse(text.Any(line => line.StartsWith(GenericFactorKey, StringComparison.OrdinalIgnoreCase)), string.Join("\n", text));

        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", string.Join(Environment.NewLine, text));
        var output = ReadCapturingConsole(methodFile, out var parameter);

        Assert.AreEqual(0.65f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
        Assert.AreEqual(0.3f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor);
        CollectionAssert.Contains(Keys(Record(methodFile), "applied"), ToleranceKey);
        CollectionAssert.Contains(Keys(Record(methodFile), "applied"), FactorKey);
        // The export also writes the MS1 alignment keys; the report does not ask for keys the file sets.
        Assert.IsFalse(output.Contains("set 'EI similarity"), output);
        Assert.IsFalse(output.Contains(GenericToleranceKey), output);
    }

    [TestMethod]
    public void AGcmsMethodFileWritingTheMs1AlignmentKeysAndTheGcmsKeysIsToldWhichApply()
    {
        var template = GcmsTemplateWith($"{ToleranceKey}: 0.65", $"{FactorKey}: 0.3")
            + "\nMS1 tolerance for alignment: 0.7\nMS1 factor for alignment: 0.5\n";
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", template);

        var output = ReadCapturingConsole(methodFile, out var parameter);

        Assert.AreEqual(0.65f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
        Assert.AreEqual(0.3f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor);
        StringAssert.Contains(output,
            $"'MS1 tolerance for alignment: 0.7' is not used: MS-DIAL 5 releases used it as the GC-MS EI similarity threshold; this file's '{ToleranceKey}: 0.65' applies instead.");
        StringAssert.Contains(output,
            $"'MS1 factor for alignment: 0.5' is not used: MS-DIAL 5 releases used it as the GC-MS EI similarity weight; this file's '{FactorKey}: 0.3' applies instead.");
    }

    [TestMethod]
    public void AGcmsMethodFileWithoutTheGcmsKeysAlignsWithTheGcmsDefaults()
    {
        // A method file with no similarity key and an "MS1 tolerance for alignment", here 0.015 as in a
        // method file written like an LC-MS one. The MS1 tolerance is an m/z tolerance by name and is not
        // read as the similarity threshold.
        var template = GcmsTemplateWith("MS1 tolerance for alignment: 0.015");
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", template);

        var parameter = (MsdialGcmsParameter)ConfigParser.ReadForGcms(methodFile);

        Assert.AreEqual(0.5f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
        Assert.AreEqual(0.5f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor);
        Assert.AreEqual(0.015f, parameter.AlignmentBaseParam.Ms1AlignmentTolerance);
    }

    [TestMethod]
    public void AGcmsMethodFileWritingTheMs1AlignmentKeysIsToldTheyAreNotUsed()
    {
        // The Kovats method file of MS-DIAL Interactive, among others, still writes both and no GC-MS
        // key. Releases used them as the EI similarity threshold and weight; this version does not apply them.
        var template = GcmsTemplateWith()
            + "\nMS1 tolerance for alignment: 0.015\nMS1 factor for alignment: 0.6\n";
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", template);

        var output = ReadCapturingConsole(methodFile, out var parameter);

        Assert.AreEqual(0.5f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance);
        Assert.AreEqual(0.5f, parameter.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor);
        var record = Record(methodFile);
        var overridden = Keys(record, "overridden");
        var applied = Keys(record, "applied");
        CollectionAssert.Contains(overridden, "MS1 tolerance for alignment");
        CollectionAssert.Contains(overridden, "MS1 factor for alignment");
        CollectionAssert.DoesNotContain(applied, "MS1 tolerance for alignment");
        CollectionAssert.DoesNotContain(applied, "MS1 factor for alignment");
        StringAssert.Contains(output,
            $"'MS1 tolerance for alignment: 0.015' is not used: MS-DIAL 5 releases used it as the GC-MS EI similarity threshold; set '{ToleranceKey}' instead (0.5 in this run)");
        StringAssert.Contains(output,
            $"'MS1 factor for alignment: 0.6' is not used: MS-DIAL 5 releases used it as the GC-MS EI similarity weight; set '{FactorKey}' instead (0.5 in this run)");
        Assert.IsFalse(output.Contains($"'{GenericToleranceKey}'"), output);
    }

    [TestMethod]
    public void AskingToTrackIsotopeLabelsIsReportedAsNotUsedAndDoesNotKeepTheMs1AlignmentTolerance()
    {
        // Isotope label tracking reads "MS1 tolerance for alignment" as its m/z tolerance, in LC-MS only.
        var template = MethodFileTemplate.Create(MethodFileMode.Gcms)
            + "\nMS1 tolerance for alignment: 0.015\nMS1 factor for alignment: 0.5\nTracking isotope label: True\n";
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", template);

        var output = ReadCapturingConsole(methodFile, out _);

        var record = Record(methodFile);
        var overridden = Keys(record, "overridden");
        var applied = Keys(record, "applied");
        CollectionAssert.DoesNotContain(applied, "MS1 tolerance for alignment");
        CollectionAssert.Contains(overridden, "MS1 tolerance for alignment");
        CollectionAssert.Contains(overridden, "MS1 factor for alignment");
        CollectionAssert.DoesNotContain(applied, "Tracking isotope label");
        StringAssert.Contains(output, "'Tracking isotope label: True' is not used: only LC-MS alignment tracks isotope labels");
    }

    [TestMethod]
    public void AGcmsMethodFileWithoutTheMs1AlignmentKeysIsToldNothingAboutThem()
    {
        using var directory = new TemporaryDirectory();
        var methodFile = directory.CreateFile("method.txt", MethodFileTemplate.Create(MethodFileMode.Gcms));

        var output = ReadCapturingConsole(methodFile, out _);

        Assert.AreEqual(0, Record(methodFile)["overridden"]!.Count());
        Assert.IsFalse(output.Contains("MS1 tolerance for alignment"), output);
        Assert.IsFalse(output.Contains("MS1 factor for alignment"), output);
    }

    private static string ReadCapturingConsole(string methodFile, out MsdialGcmsParameter parameter)
    {
        var original = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            parameter = RecordedReads.Gcms(methodFile);
        }
        finally
        {
            Console.SetOut(original);
        }
        return writer.ToString();
    }

    private static float Float(string text)
    {
        return (float)double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static JObject Record(string methodFile)
    {
        return JObject.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(methodFile)!, "method.keys.json")));
    }

    /// <summary>The keys of one list of the key record; "overridden" lists objects with a key.</summary>
    private static List<string> Keys(JObject record, string list)
    {
        return record[list]!.Select(entry => entry is JObject written ? (string)written["key"]! : (string)entry!).ToList();
    }

    /// <summary>
    /// The GC-MS template with these lines where it writes the alignment's similarity settings, and no
    /// other line of a similarity key.
    /// </summary>
    private static string GcmsTemplateWith(params string[] lines)
    {
        var similarityKeys = new[] { ToleranceKey, FactorKey, GenericToleranceKey, GenericFactorKey };
        var template = MethodFileTemplate.Create(MethodFileMode.Gcms).Split('\n').ToList();
        bool IsSimilarityLine(string line) => similarityKeys.Any(key => line.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase));
        var index = template.FindIndex(IsSimilarityLine);
        Assert.IsTrue(index >= 0, "the template writes no similarity setting");
        template.RemoveAll(IsSimilarityLine);
        template.InsertRange(index, lines);
        return string.Join("\n", template);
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
