using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rfx.Riken.OsakaUniv;
using Riken.Metabolomics.MsfinderCommon.Utility;

namespace Riken.Metabolomics.MsfinderCommon.Tests;

/// <summary>Choosing the structure and the formula database by a setting.</summary>
[TestClass]
public class LocalDatabaseTests
{
    private const string Small = "UnitTestDatabase";
    private const string StructureHeader = "Title\tInChIkey\tShort InChIKey\tPubChem\tExact mass\tFormula\tSMILES\tHMDB";
    private const string FormulaHeader = "Exact mass\tFormula\tPubChem CID\tRecords\tHMDB";

    private static readonly string Resources = Path.GetDirectoryName(FileStorageUtility.GetResourcesPath("ExistFormulaLib"))!;
    private static readonly string StructureFile = Path.Combine(Resources, Small + ".esd");
    private static readonly string FormulaFile = Path.Combine(Resources, Small + ".efd");

    [TestInitialize]
    public void Initialize() {
        File.WriteAllLines(StructureFile, new[] { StructureHeader, "water\tXLYOFNOQVPJJNP-UHFFFAOYSA-N\tXLYOFNOQVPJJNP\tN/A\t18.0105646863\tH2O\tO\tHMDB0002111" });
        File.WriteAllLines(FormulaFile, new[] { FormulaHeader, "18.0105646863\tH2O\tN/A\t1\tTRUE" });
        File.WriteAllText(CopyOf(StructureFile), "not read, and not a file to choose");
    }

    [TestCleanup]
    public void Cleanup() {
        foreach (var file in new[] { StructureFile, FormulaFile, CopyOf(StructureFile), CopyOf(FormulaFile) }) {
            File.Delete(file);
        }
    }

    private static string CopyOf(string path) => Path.Combine(Resources, Small + "_bin" + Path.GetExtension(path));

    [TestMethod]
    public void EmptySetting_IsTheShippedFile() {
        foreach (var setting in new[] { null, string.Empty, " " }) {
            Assert.AreEqual(FileStorageUtility.GetResourcesPath("ExistStructureLib"), LocalDatabase.Structure.Find(setting));
            Assert.AreEqual(FileStorageUtility.GetResourcesPath("ExistFormulaLib"), LocalDatabase.Formula.Find(setting));
            Assert.IsNull(LocalDatabase.Structure.Problem(setting));
        }
        Assert.AreEqual("MsfinderStructureDB-VS16.esd", LocalDatabase.Structure.ShippedFile);
        Assert.AreEqual("MsfinderFormulaDB-VS14.efd", LocalDatabase.Formula.ShippedFile);
        Assert.AreEqual(string.Empty, new AnalysisParamOfMsfinder().StructureDbFileName + new AnalysisParamOfMsfinder().FormulaDbFileName);
    }

    [TestMethod]
    [DataRow(Small)]
    [DataRow(Small + ".esd")]
    [DataRow("unittestdatabase.ESD")]
    public void NamedFile_IsFound(string setting) => Assert.AreEqual(StructureFile, LocalDatabase.Structure.Find(setting));

    /// <summary>
    /// A setting that names a database of an earlier version keeps it, and where that file is missing it is an
    /// error: never the newer database in its place.
    /// </summary>
    [TestMethod]
    public void SettingThatNamesAnEarlierDatabase_DoesNotGetTheNewOne() {
        var path = IniTestFiles.NewTempIni("StructureDbFileName=MsfinderStructureDB-VS15.esd", "FormulaDbFileName=MsfinderFormulaDB-VS13.efd");
        var param = MsFinderIniParcer.Read(path);
        File.Delete(path);

        Assert.AreEqual(Path.Combine(Resources, "MsfinderFormulaDB-VS13.efd"), LocalDatabase.Formula.Find(param.FormulaDbFileName));
        var structure = LocalDatabase.Structure.Find(param.StructureDbFileName);
        Assert.AreEqual(File.Exists(Path.Combine(Resources, "MsfinderStructureDB-VS15.esd")) ? "MsfinderStructureDB-VS15.esd" : null, Path.GetFileName(structure));
        Assert.AreEqual(structure == null, LocalDatabase.Structure.Problem(param.StructureDbFileName) != null);
    }

    [TestMethod]
    [DataRow("MsfinderStructureDB-VS99")]
    [DataRow(Small + ".efd")]
    [DataRow(Small + "_bin.esd")]
    [DataRow("..\\Resources\\" + Small + ".esd")]
    public void UnknownName_IsAnErrorThatListsTheFiles(string setting) {
        Assert.IsNull(LocalDatabase.Structure.Find(setting));
        Assert.IsNull(FileStorageUtility.GetExistStructureDB(setting));

        var problem = LocalDatabase.Structure.Problem(setting);
        StringAssert.StartsWith(problem, $"there is no structure database '{setting}' in {Resources}; there is ");
        CollectionAssert.AreEquivalent(LocalDatabase.Structure.Files(), problem.Substring(problem.LastIndexOf("there is ") + 9).Split(new[] { ", " }, StringSplitOptions.None));
        CollectionAssert.Contains(LocalDatabase.Structure.Files(), Small + ".esd");
        Assert.IsFalse(LocalDatabase.Structure.Files().Any(file => file.Contains("_bin")));
    }

    [TestMethod]
    public void MethodFile_WithAnUnknownNameIsRefused() {
        var path = IniTestFiles.NewTempIni("StructureDbFileName=" + Small, "FormulaDbFileName=", "FormulaDbFileName=VS99");

        Assert.AreEqual("line 3: " + LocalDatabase.Formula.Problem("VS99"), MethodFileCheck.Problems(path).Single());
        File.Delete(path);
    }

    [TestMethod]
    public void Settings_AreReadAndWritten() {
        var path = IniTestFiles.NewTempFile();
        MsFinderIniParcer.Write(new AnalysisParamOfMsfinder { StructureDbFileName = Small + ".esd", FormulaDbFileName = Small }, path);

        var param = MsFinderIniParcer.Read(path);
        Assert.AreEqual(Small + ".esd", param.StructureDbFileName);
        Assert.AreEqual(Small, param.FormulaDbFileName);
        File.Delete(path);
    }

    /// <summary>A file that takes the place of another of the same name is read, not the copy of the older one.</summary>
    [TestMethod]
    public void ChosenFormulaDatabase_IsReadAndSoIsItsReplacement() {
        Assert.AreEqual("H2O", FormulasOf(Small));
        Assert.IsTrue(File.Exists(CopyOf(FormulaFile)));
        Assert.AreEqual("H2O", FormulasOf(Small));

        File.WriteAllLines(FormulaFile, new[] { FormulaHeader, "18.0105646863\tH2O\tN/A\t1\tTRUE", "16.0313001284\tCH4\tN/A\t1\tTRUE" });
        Assert.AreEqual("CH4,H2O", FormulasOf(Small));
    }

    private static string FormulasOf(string setting)
        => string.Join(",", FileStorageUtility.GetExistFormulaDB(setting).Select(query => query.Formula.FormulaString));

    /// <summary>The record is of what the program has read: not of a file that took its place later, nor of one it could not read.</summary>
    [TestMethod]
    public void UsedFiles_AreWrittenWithTheChecksumOfWhatWasRead() {
        var path = IniTestFiles.NewTempFile(".txt");
        var library = IniTestFiles.NewTempFile(".tsv");
        File.WriteAllText(library, "abc");
        LocalDatabase.KeepChecksum(library);
        File.WriteAllText(library, "abcd");
        FileStorageUtility.GetExistFormulaDB("MsfinderFormulaDB-VS13");
        var param = new AnalysisParamOfMsfinder { StructureDbFileName = Small, FormulaDbFileName = "MsfinderFormulaDB-VS13", IsMinesOnlyUseForNecessary = true };

        LocalDatabase.WriteUsed(path, param, library);

        CollectionAssert.AreEqual(new[] {
            "Database\tFile\tSHA-256",
            $"Structure\t{Small}.esd\tnot read",
            "Formula\tMsfinderFormulaDB-VS13.efd\t03af07e0e539fea8deda7e06a1dbb5f1776833357b5c12461d4eb303b83f3c84",
            "Compound classes\tInchikeyClassyfireDB-VS6.icd\tnot read",
            "Structure (MINEs)\tMINEs-StructureDB-vs1.msd\tnot read",
            $"Structure (user-defined)\t{Path.GetFileName(library)}\tba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
        }, File.ReadAllLines(path));
        File.Delete(path);
        File.Delete(library);
    }
}
