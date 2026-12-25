#nullable enable
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rfx.Riken.OsakaUniv;
using Riken.Metabolomics.MsfinderCommon.Utility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Riken.Metabolomics.MsfinderCommon.Tests;

/// <summary>
/// The formula search drops candidates that cannot be among the FormulaMaximumReportNumber best ones while it runs.
/// The reported formulas must be the head of the complete ranking, with the same scores and the same order of ties.
/// </summary>
[TestClass]
public class FormulaReportLimitTests
{
    // Above ReportedRanks.MaxTrackedNumber the search keeps every candidate.
    private const int KeepAll = 1000000;

    [DataTestMethod]
    [DataRow("[M-H]-", "Negative", 1107.5954, 1, false)]
    [DataRow("[M-H]-", "Negative", 1107.5954, 20, false)]
    [DataRow("[M-H]-", "Negative", 1107.5954, 100, false)]
    [DataRow("[M-H]-", "Negative", 1107.5954, 100, true)]
    [DataRow("[M+H]+", "Positive", 854.3382, 100, false)]
    [DataRow("[M+Na]+", "Positive", 633.1426, 100, false)]
    [DataRow("[M+H]+", "Positive", 286.1438, 5, false)]
    [DataRow("[M+H]+", "Positive", 286.1438, 100, true)]
    public void ReportedFormulasAreTheHeadOfTheCompleteRanking(string adduct, string ionMode, double precursorMz, int reportNumber, bool isMs2AdductSearch) {
        var spectrum = SyntheticSpectrum.Text(adduct, ionMode, precursorMz, peakCount: 60);

        var all = Search(spectrum, KeepAll, isMs2AdductSearch);
        var reported = Search(spectrum, reportNumber, isMs2AdductSearch);

        Assert.IsTrue(all.Count > 0);
        CollectionAssert.AreEqual(all.Take(reportNumber).ToList(), reported);
    }

    private static List<string> Search(string spectrum, int reportNumber, bool isMs2AdductSearch) {
        var param = new AnalysisParamOfMsfinder {
            MassTolType = MassToleranceType.Ppm,
            Mass1Tolerance = 5,
            Mass2Tolerance = 20,
            IsotopicAbundanceTolerance = 20,
            IsElementProbabilityCheck = false,
            RelativeAbundanceCutOff = 0.0001,
            FormulaMaximumReportNumber = reportNumber,
            CanExcuteMS2AdductSearch = isMs2AdductSearch,
        };
        return MolecularFormulaFinder.GetMolecularFormulaList(FormulaLibraries.ProductIons, FormulaLibraries.NeutralLosses, FormulaLibraries.ExistFormulas,
            SyntheticSpectrum.Read(spectrum, param), param).Select(Describe).ToList();
    }

    private static string Describe(FormulaResult n) => string.Join("|", n.Formula.FormulaString, n.Formula.Mass, n.TotalScore, n.MassDiffScore, n.IsotopicScore,
        n.ProductIonScore, n.NeutralLossScore, n.ProductIonNum, n.NeutralLossHits, n.NeutralLossNum, n.ResourceNames, n.ResourceRecords, n.IsSelected,
        string.Join(",", n.ProductIonResult.Select(p => p.Mass + ":" + p.Formula.FormulaString)),
        string.Join(",", n.NeutralLossResult.Select(p => p.MassLoss + ":" + p.Formula.FormulaString)));
}

internal static class FormulaLibraries
{
    public static readonly List<ProductIon> ProductIons = FileStorageUtility.GetProductIonDB();
    public static readonly List<NeutralLoss> NeutralLosses = FileStorageUtility.GetNeutralLossDB();
    public static readonly List<ExistFormulaQuery> ExistFormulas = FileStorageUtility.GetExistFormulaDB("MsfinderFormulaDB-VS13");
}

/// <summary>A made-up spectrum: evenly spread peaks with the mass defect of organic ions, the same in every run.</summary>
internal static class SyntheticSpectrum
{
    public static string Text(string adduct, string ionMode, double precursorMz, int peakCount) {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var lines = new List<string> {
            "NAME: synthetic", FormattableString.Invariant($"PRECURSORMZ: {precursorMz:F4}"), "PRECURSORTYPE: " + adduct, "IONMODE: " + ionMode,
            "MSTYPE: MS1", "Num Peaks: 3",
            FormattableString.Invariant($"{precursorMz:F4}\t1000"), FormattableString.Invariant($"{precursorMz + 1.00335:F4}\t550"), FormattableString.Invariant($"{precursorMz + 2.0067:F4}\t160"),
            "MSTYPE: MS2", "Num Peaks: " + peakCount.ToString(culture),
        };
        for (int i = 0; i < peakCount; i++) {
            var nominal = (int)(60 + (precursorMz - 70) * i / peakCount);
            lines.Add(FormattableString.Invariant($"{nominal + nominal * 0.0005 + 0.002 * (i % 7 - 3):F4}\t{1 + i * 37 % 100}"));
        }
        return string.Join("\r\n", lines) + "\r\n";
    }

    public static RawData Read(string text, AnalysisParamOfMsfinder param) {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".mat");
        File.WriteAllText(file, text);
        try { return RawDataParcer.RawDataFileReader(file, param); }
        finally { File.Delete(file); }
    }
}
