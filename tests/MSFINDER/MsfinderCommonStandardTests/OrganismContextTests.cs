#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rfx.Riken.OsakaUniv;
using Riken.Metabolomics.MsfinderCommon.OrganismContext;
using Riken.Metabolomics.MsfinderCommon.Utility;
using Riken.Metabolomics.StructureFinder.Result;

namespace Riken.Metabolomics.MsfinderCommon.Tests;

/// <summary>The organism of the sample as an extra ranking of the console.</summary>
[TestClass]
public class OrganismContextTests
{
    // Eight pairs. Rosaceae has three of them, two with scaffold 0 and two with the ontology Flavonols.
    private static readonly string[] Table = {
        "#MSFINDER-ORGANISM-TABLE\t1", "#source\ta test",
        "T\t0\tRosa alba\tRosa alba\tRosa\tRosaceae",
        "T\t1\tRosa canina\tRosa canina\tRosa\tRosaceae",
        "T\t2\tMalus domestica\tMalus domestica\tMalus\tRosaceae",
        "T\t3\tHomo sapiens\tHomo sapiens\tHomo\tHominidae",
        "T\t4\tRosa sp. X\tRosa sp. X\tRosa\t",
        "T\t5\tTwinia prima\tTwinia prima\tTwinia\tAidae",
        "T\t6\tTwinia secunda\tTwinia secunda\tTwinia\tBidae",
        "T\t7\tSola nullius\tSola nullius\tSola\t",
        "T\t8\tRosaceae\t\tRosaceae\tRosaceae",
        "F\t0\tc1ccccc1", "F\t1\tC1CCCCC1",
        "S\tAAAAAAAAAAAAAA\t0\tFlavonols", "S\tBBBBBBBBBBBBBB\t0\tFlavonols", "S\tCCCCCCCCCCCCCC\t1\tSteroids",
        "S\tDDDDDDDDDDDDDD\t\tAmino acids", "S\tEEEEEEEEEEEEEE\t0\t",
        "O\tAAAAAAAAAAAAAA\t0\t1\t", "O\tAAAAAAAAAAAAAA\t2\t1\t10.1/a2", "O\tBBBBBBBBBBBBBB\t3\t2\t10.1/b3", "O\tBBBBBBBBBBBBBB\t4\t1\t10.1/b4",
        "O\tCCCCCCCCCCCCCC\t3\t1\t10.1/c3", "O\tCCCCCCCCCCCCCC\t5\t1\t10.1/c5", "O\tDDDDDDDDDDDDDD\t1\t1\t10.1/d1", "O\tDDDDDDDDDDDDDD\t3\t1\t10.1/d3",
        "#end\t8",
    };

    private static string NewTable(params string[] lines) {
        var path = IniTestFiles.NewTempFile(".txt.gz");
        using var writer = new StreamWriter(new GZipStream(File.Create(path), CompressionMode.Compress), Encoding.ASCII);
        foreach (var line in lines) {
            writer.WriteLine(line);
        }
        return path;
    }

    private static OrganismContextTable Load(string organism) {
        var path = NewTable(Table);
        var table = OrganismContextTable.Load(path, organism, out var error);
        File.Delete(path);
        Assert.IsNull(error);
        return table;
    }

    private static string ErrorOf(string path, string organism) {
        Assert.IsNull(OrganismContextTable.Load(path, organism, out var error));
        File.Delete(path);
        return error;
    }

    [TestMethod]
    public void Score_IsTheLiftOfScaffoldOrOntologyInTheFamily() {
        var table = Load("Rosa alba");
        Assert.AreEqual(3, table.FamilyReports, "a taxon without a family is not counted in the family");
        Assert.AreEqual(8, table.TotalReports);

        // Scaffold 0 and Flavonols: 2 of 3 in the family, 4 of 8 in all. The scaffold counts twice as much.
        var lift = Math.Log((2 + 20 * 0.5) / 23 / 0.5, 2) / 4;
        var candidate = table.Evaluate("EEEEEEEEEEEEEE-UHFFFAOYSA-N", "");
        Assert.AreEqual(0.25 * 0.4 * lift, candidate.Score, 1e-12);
        Assert.AreEqual("scaffold c1ccccc1: 2 of 3 reports in Rosaceae, 4 of 8 in all", candidate.Basis);
        var unknown = table.Evaluate("ZZZZZZZZZZZZZZ-UHFFFAOYSA-N", "Flavonols");
        Assert.AreEqual(0.25 * 0.2 * lift, unknown.Score, 1e-12);
        Assert.AreEqual("ontology Flavonols: 2 of 3 reports in Rosaceae, 4 of 8 in all", unknown.Basis);

        // The ontology is that of the candidate; the table's is not used in its place.
        Assert.AreEqual(0.0, table.Evaluate("DDDDDDDDDDDDDD-UHFFFAOYSA-N", "").Score);
    }

    [TestMethod]
    public void Score_IsNeverNegative() {
        var table = Load("Rosa alba");
        Assert.AreEqual(0.0, table.Evaluate("CCCCCCCCCCCCCC", "Steroids").Score);
        Assert.AreEqual(0.0, table.Evaluate("ZZZZZZZZZZZZZZ", "No such ontology").Score);
        Assert.AreEqual(0.0, table.Evaluate("", "").Score);
        Assert.AreEqual(0.0, table.Evaluate(null!, null!).Score);
    }

    [TestMethod]
    public void Reports_AreListedButNotScored() {
        var table = Load("Rosa alba");
        AssertReport(table, "AAAAAAAAAAAAAA", "species", "");
        AssertReport(table, "BBBBBBBBBBBBBB", "genus", "10.1/b4");
        AssertReport(table, "DDDDDDDDDDDDDD", "genus", "10.1/d1");
        AssertReport(table, "CCCCCCCCCCCCCC", "", "");
        AssertReport(Load("Malus domestica"), "DDDDDDDDDDDDDD", "family", "10.1/d1");
        AssertReport(Load("Rosaceae"), "AAAAAAAAAAAAAA", "family", "10.1/a2");

        Assert.AreEqual(table.Evaluate("AAAAAAAAAAAAAA", "x").Score, table.Evaluate("EEEEEEEEEEEEEE", "x").Score);
    }

    private static void AssertReport(OrganismContextTable table, string block, string level, string reference) {
        var score = table.Evaluate(block + "-UHFFFAOYSA-N", "");
        Assert.AreEqual(level, score.ReportedIn, block);
        Assert.AreEqual(reference, score.Reference, block);
    }

    [DataTestMethod]
    [DataRow("Rosa alba", "species", "Rosaceae")]
    [DataRow("  rosa   ALBA ", "species", "Rosaceae")]
    [DataRow("Rosa alba L.", "species", "Rosaceae")]
    [DataRow("Rosa unknown", "genus", "Rosaceae")]
    [DataRow("Rosa", "genus", "Rosaceae")]
    [DataRow("rosaceae", "family", "Rosaceae")]
    [DataRow("Twinia prima", "species", "Aidae")]
    public void Organism_IsFound(string name, string rank, string family) {
        var table = Load(name);
        Assert.AreEqual(rank, table.FoundAs);
        Assert.AreEqual(family, table.Family);
        Assert.AreEqual(name == "Rosa unknown", table.IsSpeciesUnknown);
        Assert.AreEqual(table.IsSpeciesUnknown, OrganismContextExport.Describe(table).Any(line => line.StartsWith("Warning: ")));
    }

    [DataTestMethod]
    [DataRow("Rosea alba", "does not know 'Rosea alba'")]
    [DataRow("human", "does not know 'human'")]
    [DataRow("Twinia", "more than one family of the organism table (Aidae, Bidae)")]
    [DataRow("Sola nullius", "no family for 'Sola nullius'")]
    public void Organism_ThatCannotBeUsedStopsTheRun(string name, string expected) {
        StringAssert.Contains(ErrorOf(NewTable(Table), name), expected);
    }

    [TestMethod]
    public void OtherFiles_AreRefused() {
        StringAssert.Contains(ErrorOf(NewTable("NAME: x"), "Rosa"), "not a file made by make_table.py");
        StringAssert.Contains(ErrorOf(NewTable("#MSFINDER-ORGANISM-TABLE\t2"), "Rosa"), "another format version");
        StringAssert.Contains(ErrorOf(NewTable(Table.Where(line => line[0] != 'O').ToArray()), "Rosa"), "not complete");
        StringAssert.Contains(ErrorOf(NewTable(Table.Take(Table.Length - 1).ToArray()), "Rosa"), "not complete");
        StringAssert.Contains(ErrorOf(NewTable(Table[0], "#end\t0"), "Rosa"), "no reports");
        StringAssert.Contains(ErrorOf(NewTable(Table.Concat(new[] { "O\tAAAAAAAAAAAAAA\t99\t1\t" }).ToArray()), "Rosa"), "cannot be read");
        StringAssert.Contains(ErrorOf(IniTestFiles.NewTempIni("not packed"), "Rosa"), "cannot be read");
    }

    private static FragmenterResult Candidate(string inchikey, double totalScore)
        => new FragmenterResult(new MspFormatCompoundInformationBean { InchiKey = inchikey, Ontology = "" }, "") { TotalScore = totalScore };

    [TestMethod]
    public void Rank_ShowsBothOrders() {
        var table = Load("Rosa alba");
        var bonus = table.Evaluate("EEEEEEEEEEEEEE", "").Score;
        var first = Candidate("CCCCCCCCCCCCCC-UHFFFAOYSA-N", 5.0);
        var tie = Candidate("ZZZZZZZZZZZZZZ-UHFFFAOYSA-N", 5.0);
        var second = Candidate("EEEEEEEEEEEEEE-UHFFFAOYSA-N", 5.0 - bonus / 2);
        var zero = Candidate("AAAAAAAAAAAAAA-UHFFFAOYSA-N", 0.0);

        var ranked = OrganismContextExport.Rank(table, new[] { first, tie, second, zero });

        CollectionAssert.AreEqual(new[] { second, first, tie }, ranked.Select(candidate => candidate.Result).ToList());
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, ranked.Select(candidate => candidate.Rank).ToList());
        CollectionAssert.AreEqual(new[] { 3, 1, 2 }, ranked.Select(candidate => candidate.RankWithoutOrganism).ToList());
        Assert.AreEqual(5.0 - bonus / 2, second.TotalScore, "the score without the organism is kept");
        foreach (var candidate in ranked) {
            Assert.AreEqual(OrganismContextExport.Columns.Split('\t').Length, candidate.Columns.Split('\t').Length);
        }
        StringAssert.StartsWith(ranked[1].Columns, "\t2\t1\t5.0000\t0.0000\t");
    }

    [TestMethod]
    public void Settings_AreReadAndWritten() {
        var param = MsFinderIniParcer.Read(IniTestFiles.NewTempIni("organismcontextname= Rosa alba ", @"OrganismContextTable=C:\tables\Tolerance=5.gz"));
        Assert.AreEqual("Rosa alba", param.OrganismContext.Name);
        Assert.AreEqual(@"C:\tables\Tolerance=5.gz", param.OrganismContext.TableFilePath);
        DeepAssert.AreEqual(MsFinderIniParcer.Read(IniTestFiles.NewTempIni("#empty")), param, "param", new HashSet<string> { "param.OrganismContext" });

        var written = IniTestFiles.NewTempFile();
        MsFinderIniParcer.Write(param, written);
        var reread = MsFinderIniParcer.Read(written).OrganismContext;
        File.Delete(written);
        Assert.AreEqual(param.OrganismContext.Name, reread.Name);
        Assert.AreEqual(param.OrganismContext.TableFilePath, reread.TableFilePath);
    }

    [TestMethod]
    public void EmptySettings_AreOffAndNotWritten() {
        var param = MsFinderIniParcer.Read(IniTestFiles.NewTempIni("OrganismContextName=", "OrganismContextTable="));
        Assert.IsFalse(param.OrganismContext.IsOn);
        var written = IniTestFiles.NewTempFile();
        MsFinderIniParcer.Write(param, written);
        IniTestFiles.AssertBytes(File.ReadAllBytes(IniTestFiles.Golden("Default.ini")), written, "empty organism settings");
    }

    [TestMethod]
    public void MethodFile_NeedsTheTable() {
        Assert.AreEqual(0, MethodFileCheck.Problems(IniTestFiles.NewTempIni("OrganismContextName=", "OrganismContextTable=C:\\none.gz")).Count);
        StringAssert.Contains(MethodFileCheck.Problems(IniTestFiles.NewTempIni("OrganismContextName=Rosa")).Single(), "needs the file");
        StringAssert.Contains(MethodFileCheck.Problems(IniTestFiles.NewTempIni("OrganismContextName=Rosa", "OrganismContextTable=C:\\none.gz")).Single(), "does not exist");
        StringAssert.Contains(MethodFileCheck.Problems(IniTestFiles.NewTempIni("OrganismContextNam=Rosa")).Single(), "unknown key");
    }
}
