using System;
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
    /// <summary>A key added to the reader or the writer has to be added to the list too, and nothing else is in it.</summary>
    [TestMethod]
    public void Keys_AreThoseOfTheReaderAndTheWriter() {
        var folder = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        while (folder != null && !Directory.Exists(Path.Combine(folder.FullName, "src", "MSFINDER"))) {
            folder = folder.Parent;
        }
        Assert.IsNotNull(folder, "The sources are not above the test's folder.");
        var source = File.ReadAllLines(Path.Combine(folder!.FullName, "src", "MSFINDER", "MsfinderCommonStandard", "Utility", "MsFinderIniParcer.cs"));
        var keys = source.Where(line => !line.TrimStart().StartsWith("//"))
            .SelectMany(line => Regex.Matches(line, @"(?:IsMatch\(line, ""\^?|sw\.WriteLine\("")(\w+)=").Cast<Match>())
            .Select(match => match.Groups[1].Value);

        CollectionAssert.AreEquivalent(
            keys.Distinct(StringComparer.OrdinalIgnoreCase).Select(key => key.ToLowerInvariant()).ToList(),
            MethodFileCheck.Keys.Select(key => key.ToLowerInvariant()).ToList());
    }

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

    [TestMethod]
    public void MissingFile_IsNamed() {
        var path = IniTestFiles.NewTempFile();

        CollectionAssert.AreEqual(new[] { "The method file does not exist: " + path }, MethodFileCheck.Problems(path));
        Assert.IsFalse(File.Exists(path));
    }
}
