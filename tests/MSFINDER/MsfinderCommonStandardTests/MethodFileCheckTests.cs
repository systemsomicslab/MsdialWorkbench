using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rfx.Riken.OsakaUniv;
using Riken.Metabolomics.MsfinderCommon.Utility;

namespace Riken.Metabolomics.MsfinderCommon.Tests;

/// <summary>What the console refuses in a method file instead of passing over it.</summary>
[TestClass]
public class MethodFileCheckTests
{
    /// <summary>
    /// A key added to the reader or the writer has to be added to the lists too, with the kind of value the reader
    /// takes, and nothing else is in them.
    /// </summary>
    [TestMethod]
    public void Keys_AreThoseOfTheReaderAndTheWriter() {
        var folder = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        while (folder != null && !Directory.Exists(Path.Combine(folder.FullName, "src", "MSFINDER"))) {
            folder = folder.Parent;
        }
        Assert.IsNotNull(folder, "The sources are not above the test's folder.");
        var source = string.Join("\n", File.ReadAllLines(Path.Combine(folder!.FullName, "src", "MSFINDER", "MsfinderCommonStandard", "Utility", "MsFinderIniParcer.cs"))
            .Where(line => !line.TrimStart().StartsWith("//")));

        // One part of the text per key the reader looks for: up to the next one.
        var read = Regex.Split(source, @"(?=IsMatch\(line, "")").Skip(1)
            .Select(part => new { Key = Regex.Match(part, @"^IsMatch\(line, ""\^?(\w+)=").Groups[1].Value.ToLowerInvariant(), Code = part.Split(new[] { "else if (" }, StringSplitOptions.None)[0] })
            .ToList();
        AreEqual(MethodFileCheck.Numbers, read.Where(part => part.Code.Contains("DecimalText.TryParse(ans")).Select(part => part.Key));
        AreEqual(MethodFileCheck.WholeNumbers, read.Where(part => part.Code.Contains("int.TryParse(ans")).Select(part => part.Key));
        AreEqual(MethodFileCheck.Switches.Except(new[] { "CanExcuteMS1AdductSearch" }), read.Where(part => Regex.IsMatch(part.Code, @"Contains\(""[TF]""\)|== ""TRUE""")).Select(part => part.Key));

        var written = Regex.Matches(source, @"sw\.WriteLine\(""(\w+)=").Cast<Match>().Select(match => match.Groups[1].Value.ToLowerInvariant());
        AreEqual(MethodFileCheck.Switches.Concat(MethodFileCheck.Numbers).Concat(MethodFileCheck.WholeNumbers).Concat(MethodFileCheck.Texts),
            read.Select(part => part.Key).Union(written));
    }

    private static void AreEqual(IEnumerable<string> listed, IEnumerable<string> inSource)
        => CollectionAssert.AreEquivalent(inSource.ToList(), listed.Select(key => key.ToLowerInvariant()).ToList());

    [TestMethod]
    public void WrittenSettings_HaveNoProblem() {
        var path = IniTestFiles.NewTempFile();
        var param = new AnalysisParamOfMsfinder();
        param.DiagnosticRules.Evaluation = true;
        MsFinderIniParcer.Write(param, path);

        Assert.AreEqual(string.Empty, string.Join("\n", MethodFileCheck.Problems(path)));
        File.Delete(path);
    }

    [TestMethod]
    public void MistypedLines_AreNamed() {
        var path = IniTestFiles.NewTempIni(
            "# Ms1Tolerence=5 in a comment",
            "",
            "ms1tolerance=5",
            "  Ms2Tolerance=10",
            "UserDefinedDbFilePath=C:\\a=b\\true.txt",
            "DiagnosticRuleEvaluation=true",
            "Ms1Tolerence=5",
            "Ms1Tolerance =5",
            "Ms1Tolerance 5",
            "Ocheck=true",
            "PubChem=false",
            "Halogens=True");

        CollectionAssert.AreEqual(
            new[] {
                "line 7 has an unknown key 'Ms1Tolerence'; did you mean Ms1Tolerance?",
                "line 8 has an unknown key 'Ms1Tolerance '; did you mean Ms1Tolerance?",
                "line 9 is not Key=Value: Ms1Tolerance 5",
                "line 10: write Ocheck=True, with a capital letter",
                "line 11: write PubChem=False, with a capital letter",
                "line 12 has an unknown key 'Halogens'",
            },
            MethodFileCheck.Problems(path));
        File.Delete(path);
    }

    /// <summary>Values the reader leaves out or takes for something else.</summary>
    [TestMethod]
    public void UnreadableValues_AreNamed() {
        var path = IniTestFiles.NewTempIni(
            "MassToleranceType=Ppm",
            "MassToleranceType=Da",
            "MassToleranceType=da",
            "MassToleranceType=",
            "Ms1Tolerance=0,005",
            "Ms1Tolerance=5 ppm",
            "TreeDepth=2.5",
            "FormulaPredictionTimeOut=-1",
            "CommonRange=TRUE",
            "LewisAndSeniorCheck=yes",
            "SolventType=anything");

        CollectionAssert.AreEqual(
            new[] {
                "line 3: MassToleranceType is Da or Ppm, not 'da'",
                "line 4: MassToleranceType is Da or Ppm, not ''",
                "line 6: Ms1Tolerance is a number, not '5 ppm'",
                "line 7: TreeDepth is a whole number, not '2.5'",
                "line 10: LewisAndSeniorCheck is True or False, not 'yes'",
            },
            MethodFileCheck.Problems(path));
        File.Delete(path);
    }

    /// <summary>A structure library that is asked for and not found stops the console, as it does the GUI.</summary>
    [TestMethod]
    public void MissingStructureLibrary_IsNamed() {
        var library = IniTestFiles.NewTempIni("Title");
        var missing = IniTestFiles.NewTempFile();

        Assert.AreEqual(string.Empty, Library("True", library));
        Assert.AreEqual(string.Empty, Library("False", missing));
        Assert.AreEqual("IsUserDefinedDB=True needs the file of your structure library in UserDefinedDbFilePath", Library("True", string.Empty));
        Assert.AreEqual("the structure library of UserDefinedDbFilePath does not exist: " + missing, Library("True", missing));
        StringAssert.EndsWith(Library("True", missing + "\u65E5"), "saved as UTF-8 with BOM");
        File.Delete(library);
    }

    private static string Library(string isUsed, string path) {
        var method = IniTestFiles.NewTempIni("IsUserDefinedDB=" + isUsed, "UserDefinedDbFilePath=" + path);
        var problems = string.Join("\n", MethodFileCheck.Problems(method));
        File.Delete(method);
        return problems;
    }

    [TestMethod]
    public void MissingFile_IsNamed() {
        var path = IniTestFiles.NewTempFile();

        CollectionAssert.AreEqual(new[] { "The method file does not exist: " + path }, MethodFileCheck.Problems(path));
        Assert.IsFalse(File.Exists(path));
    }
}
