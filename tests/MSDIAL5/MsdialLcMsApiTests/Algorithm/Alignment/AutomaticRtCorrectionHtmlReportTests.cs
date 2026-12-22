using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests;

/// <summary>
/// The page that shows the automatic RT correction to a person: it stands alone, says what to
/// check first, and gives a reason in words for every anchor of every file.
/// </summary>
[TestClass]
public class AutomaticRtCorrectionHtmlReportTests {
    private const double Height = 1e6d;
    private static readonly string Sha256 = new string('a', 64);

    [TestMethod]
    public void ThePageStandsAlone() {
        var html = Render(Build(), Hybrid());

        StringAssert.StartsWith(html, "<!DOCTYPE html>");
        foreach (var outside in new[] { "<script", "<link", "<img", "@import", "url(", "src=", "href=", "http://", "https://", "javascript:" }) {
            Assert.IsFalse(html.IndexOf(outside, StringComparison.OrdinalIgnoreCase) >= 0, $"the page must hold no \"{outside}\"");
        }
        StringAssert.Contains(html, "default-src 'none'");
        // Well-formed apart from the meta tags, so that every browser draws the plots.
        System.Xml.Linq.XDocument.Parse(Regex.Replace(html.Replace("<!DOCTYPE html>", string.Empty), "<meta [^>]*>", string.Empty).Replace(" open>", ">"));
    }

    [TestMethod]
    public void NamesAreShownAsTextAndNotAsMarkup() {
        var html = Render(Build(), Hybrid(), resultName: "Result <1> & \"2\"");

        StringAssert.Contains(html, "Result &lt;1&gt; &amp; &quot;2&quot;");
        StringAssert.Contains(html, "Std &lt;b&gt;B&lt;/b&gt;");
        Assert.IsFalse(html.Contains("<b>"));
    }

    [TestMethod]
    public void TheLibraryIsNamedByFileNameAndChecksum() {
        var html = Render(Build(), Hybrid());

        StringAssert.Contains(html, "<td>anchors.txt</td>");
        StringAssert.Contains(html, Sha256);
        Assert.IsFalse(html.Contains("private"), "the folder of the library, which is in the settings, is not in the page");
    }

    [TestMethod]
    public void WhatIsWrongComesFirst() {
        var html = Render(Build(), Hybrid());

        var first = Between(html, "Check these first", "</section>");
        StringAssert.Contains(first, "Your anchor Std C was not found in 1 of 4 files (Blanks not counted): S3.");
        StringAssert.Contains(first, "Your anchor Absent was not found in the reference file, so it is used in no file.");
        StringAssert.Contains(first, "B1, a Blank, was not corrected with its own anchors.");
        Assert.IsTrue(first.IndexOf(">Warning<", StringComparison.Ordinal) < first.IndexOf(">Note<", StringComparison.Ordinal), "warnings before notes");
        Assert.IsTrue(html.IndexOf("Check these first", StringComparison.Ordinal) < html.IndexOf("Reference file</h2>", StringComparison.Ordinal));
    }

    [TestMethod]
    public void AFileThatCouldNotBeCorrectedIsNamed() {
        // S4 has one of the anchors: a map needs 2.
        var html = Render(Build(mode: AutomaticRtCorrectionAnchorMode.UserOnly, onlyFirstAnchorIn: 4), Hybrid());

        StringAssert.Contains(Between(html, "Check these first", "</section>"), "1 file (Blanks not counted) could not be corrected, because too few anchors were usable: S4 (1 found).");
        StringAssert.Contains(html, "3 of 4 files were moved");
    }

    [TestMethod]
    public void WithNothingWrong_ThePageSaysSo() {
        var html = Render(Build(library: Library.Take(2).ToArray(), blankHeight: Height), Hybrid());

        StringAssert.Contains(html, "Nothing to check: every file was corrected");
        Assert.IsFalse(html.Contains(">Warning<"));
    }

    [TestMethod]
    [DataRow(AutomaticRtCorrectionAnchorMode.UserOnly, "1 Blank was left at the measured RT, because none of your anchors was found there and \"Interpolate Blanks by analytical order\" is off: B1.")]
    [DataRow(AutomaticRtCorrectionAnchorMode.Hybrid, "1 Blank was left at the measured RT, because none of your anchors was found there and \"Interpolate Blanks by analytical order\" is off: B1.")]
    [DataRow(AutomaticRtCorrectionAnchorMode.Automatic, "1 Blank was left at the measured RT, because \"Interpolate Blanks by analytical order\" is off: B1.")]
    public void ABlankLeftAtItsMeasuredRtIsNamed_AndThereIsNoAllClear(AutomaticRtCorrectionAnchorMode mode, string note) {
        var parameter = Hybrid(mode);
        parameter.InterpolateBlankByAnalyticalOrder = false;

        var result = Build(library: Library.Take(2).ToArray(), blankHeight: 0d, parameter: parameter);
        var html = Render(result, parameter);

        Assert.AreEqual(AutomaticRtCorrectionModelSource.Uncorrected, result.Files.Single(file => file.FileId == 0).ModelSource);
        StringAssert.Contains(html, "3 of 4 files were moved");
        StringAssert.Contains(Between(html, "Check these first", "</section>"), System.Net.WebUtility.HtmlEncode(note));
        Assert.IsFalse(html.Contains("Nothing to check"));
    }

    [TestMethod]
    [DataRow(AutomaticRtCorrectionAnchorMode.UserOnly)]
    [DataRow(AutomaticRtCorrectionAnchorMode.Automatic)]
    public void ABlankTheOrderCannotPlace_IsNotSaidToBeMovedAsItsNeighbours(AutomaticRtCorrectionAnchorMode mode) {
        var html = Render(Build(mode, blankOrder: 0), Hybrid(mode));

        var first = Between(html, "Check these first", "</section>");
        StringAssert.Contains(first, "Blank B1 (file ID 0) is not interpolated: its analytical order 0 is not an injection position");
        Assert.IsFalse(first.Contains("left at the measured RT"), "said once");
        var details = Between(html, "Every file and anchor</h2>", "</section>");
        StringAssert.Contains(details, "Blank, not corrected");
        Assert.IsFalse(details.Contains("the files next to it"));
        if (mode == AutomaticRtCorrectionAnchorMode.Automatic) {
            StringAssert.Contains(details, "Not used: this Blank keeps its measured RT.");
        }
    }

    // The order MS-DIAL knows is the one given for the files; nothing says it is that of injection.
    [TestMethod]
    public void ABlankMovedAsItsNeighbours_SaysWhichOrderThatIs() {
        var html = Render(Build(mode: AutomaticRtCorrectionAnchorMode.Automatic), Hybrid());

        StringAssert.Contains(html, "Moved as the files next to it in the analytical order. Used nearest non-Blank model from file ID 1 (analysis batch 1). That order is the one given for the files, not one read from the raw data");
        StringAssert.Contains(html, "Not used: this Blank takes the correction of the files next to it in the analytical order.");
        Assert.IsFalse(html.Contains("injection order"));
    }

    // The samples' shifts lie between -0.06 and 0 min.
    [TestMethod]
    [DataRow(0.3d, "B1 (-0.300 min)")]
    [DataRow(-0.2d, "B1 (+0.200 min)")]
    [DataRow(0.1d, null)]
    [DataRow(-0.04d, null)]
    public void ABlankMovedMuchFartherThanTheOtherFilesIsPointedOut(double blankShift, string? named) {
        var html = Render(Build(library: Library.Take(2).ToArray(), blankHeight: Height, blankShift: blankShift), Hybrid());

        if (named is null) {
            StringAssert.Contains(html, "Nothing to check: every file was corrected");
            return;
        }
        StringAssert.Contains(Between(html, "Check these first", "</section>"), $"Your anchor Std A was moved much farther in 1 Blank than in any other file (-0.060 to 0.000 min): {named}. Check in its chromatogram");
        Assert.AreEqual(2, Regex.Matches(html, "Used. The only peak here. Its shift lies far outside those of the other files.").Count, "both anchors of the Blank");
    }

    [TestMethod]
    public void TheReferenceFileAndWhyItWasChosenAreSaid() {
        var chosen = Render(Build(), Hybrid());
        var requested = Render(Build(referenceFileId: 3), Hybrid());
        var automatic = Render(Build(mode: AutomaticRtCorrectionAnchorMode.Automatic), Hybrid());

        StringAssert.Contains(chosen, "<strong>S1</strong> (file ID 1). It was chosen automatically, among the files that are not Blanks, as the one with the most of your anchors found (3)");
        StringAssert.Contains(chosen, "the one whose anchors lie closest to the RTs in your anchor library");
        StringAssert.Contains(requested, "<strong>S3</strong> (file ID 3). It is the file named as the reference in the settings");
        StringAssert.Contains(automatic, "as the one whose good peaks cover the run best");
    }

    [TestMethod]
    public void EveryFileAndUserAnchorHasARowThatSaysWhy() {
        var result = Build();

        var html = Render(result, Hybrid());

        var details = Between(html, "Every file and anchor</h2>", "</section>");
        Assert.AreEqual(result.Files.Count, Regex.Matches(details, "<details").Count);
        Assert.AreEqual(result.Anchors.Count, Regex.Matches(details, "<tr><td>").Count);
        StringAssert.Contains(details, "Not found in this file. No signal here.");
        StringAssert.Contains(details, "its peak is lower than a tenth of the peak in the other files");
        foreach (var anchor in result.Anchors) {
            StringAssert.Contains(details, System.Net.WebUtility.HtmlEncode(AutomaticRtCorrectionHtmlReport.Explain(anchor)));
        }
    }

    [TestMethod]
    [DataRow("Reference")]
    [DataRow("Used")]
    [DataRow("Missing")]
    [DataRow("Ambiguous")]
    [DataRow("LocalOutlier")]
    [DataRow("MadOutlier")]
    [DataRow("NonMonotonic")]
    [DataRow("SameOriginalRt")]
    [DataRow("InsufficientAnchors")]
    [DataRow("MissingInReference")]
    [DataRow("Duplicate")]
    [DataRow("BlankAnchorTooLow")]
    [DataRow("BlankAutomaticNotUsed")]
    [DataRow("BlankInterpolateByOrder")]
    [DataRow("BlankNotCorrected")]
    [DataRow("Detected")]
    public void EveryStatusIsExplainedInWords(string status) {
        var sentence = AutomaticRtCorrectionHtmlReport.Explain(new AutomaticRtCorrectionAnchorAudit { Status = status, ExpectedOffset = 0.0123d });

        // A status of several words written as one is a code, not English.
        Assert.IsFalse(Regex.IsMatch(sentence, "[a-z][A-Z]"), sentence);
        StringAssert.EndsWith(sentence, ".");
    }

    [TestMethod]
    public void TheChromatogramsOfTheUserAnchorsAreDrawnBeforeAndAfter() {
        var withChromatograms = Between(Render(Build(), Hybrid()), "Chromatograms of your anchors</h2>", "</section>");

        Assert.AreEqual(4, Regex.Matches(withChromatograms, "<strong>As measured</strong>").Count, "one pair per anchor");
        Assert.AreEqual(4, Regex.Matches(withChromatograms, "<strong>After the correction</strong>").Count);
        Assert.AreEqual(2 * 4 * 5, Regex.Matches(withChromatograms, "<polyline").Count, "every file in every plot");
        StringAssert.Contains(withChromatograms, "RT difference between the files: 0.060 min measured, 0.000 min corrected.");
        Assert.IsFalse(Render(Build(mode: AutomaticRtCorrectionAnchorMode.Automatic), Hybrid()).Contains("Chromatograms of your anchors"), "automatic anchors have none");
    }

    [TestMethod]
    public void ManyFiles_AreNotAllDrawnOverOneAnother() {
        var html = Render(Build(samples: 120), Hybrid());

        StringAssert.Contains(html, "The plots show 100 of 121 files");
        StringAssert.Contains(html, "<details><summary>One plot per file</summary>");
    }

    [TestMethod]
    public void AFailedCorrectionLeavesWhatWasRead() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.UserOnly);
        parameter.MinimumAnchorCount = 4;
        var failure = Assert.ThrowsException<AutomaticRtCorrectionFailedException>(() => Build(parameter: parameter));

        var html = AutomaticRtCorrectionHtmlReport.Render(failure.PartialAudit, parameter, new AutomaticRtCorrectionReportHeader("Result", "Run", "anchors.txt", Sha256, failure.Message));

        StringAssert.Contains(html, "The correction could not be made, so the files were not aligned.");
        StringAssert.Contains(Between(html, "Check these first", "</section>"), System.Net.WebUtility.HtmlEncode(failure.Message));
        StringAssert.Contains(html, "Every file and anchor");
        Assert.IsFalse(html.Contains("How far each file was moved"));
        Assert.IsFalse(html.Contains("After the correction"));
        Assert.IsFalse(html.Contains("NaN"));
    }

    [TestMethod]
    public void ThePageDoesNotDependOnTheComputersNumberFormat() {
        var result = Build();
        var expected = Render(result, Hybrid());
        var culture = CultureInfo.CurrentCulture;
        try {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.AreEqual(expected, Render(result, Hybrid()));
        }
        finally {
            CultureInfo.CurrentCulture = culture;
        }
        Assert.IsFalse(expected.Contains("NaN"));
    }

    [TestMethod]
    public void ThePageOfAnEarlierRunIsRemovedWithItsTables() {
        var folder = Path.Combine(Path.GetTempPath(), "msdial-rt-report-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            var path = Path.Combine(folder, AutomaticAlignmentRetentionTimeCorrectionResult.ReportFileName);
            AutomaticRtCorrectionHtmlReport.Write(path, Build(), Hybrid(), new AutomaticRtCorrectionReportHeader("Result", "Run", "anchors.txt", Sha256));
            Assert.IsTrue(File.Exists(path));

            AutomaticAlignmentRetentionTimeCorrectionResult.RemoveAudit(folder);

            Assert.IsFalse(File.Exists(path));
        }
        finally {
            Directory.Delete(folder, true);
        }
    }

    private static string Render(AutomaticAlignmentRetentionTimeCorrectionResult result, AutomaticAlignmentRetentionTimeCorrectionParameter parameter, string resultName = "Result") {
        return AutomaticRtCorrectionHtmlReport.Render(result, parameter, new AutomaticRtCorrectionReportHeader(resultName, "Run", "anchors.txt", Sha256));
    }

    private static string Between(string text, string from, string to) {
        var start = text.IndexOf(from, StringComparison.Ordinal);
        Assert.IsTrue(start >= 0, $"\"{from}\" is not in the page");
        return text.Substring(start, text.IndexOf(to, start, StringComparison.Ordinal) - start);
    }

    private static readonly MoleculeMsReference[] Library = {
        Anchor(0, "Std A", 200.1d, 2d),
        Anchor(1, "Std <b>B</b>", 300.2d, 6d),
        Anchor(2, "Std C", 400.3d, 11d),
        Anchor(3, "Absent", 500.4d, 14d),
    };

    private static AutomaticAlignmentRetentionTimeCorrectionParameter Hybrid(AutomaticRtCorrectionAnchorMode mode = AutomaticRtCorrectionAnchorMode.Hybrid) {
        return new AutomaticAlignmentRetentionTimeCorrectionParameter {
            Execute = true,
            AnchorMode = mode,
            AnchorLibraryFilePath = @"D:\private\anchors.txt",
            MinimumAnchorCount = 2,
            MaximumAnchorCount = 12,
            RtBinWidth = 0.5f,
            IntensityQuantile = 0f,
            MaximumPeakWidthQuantile = 1f,
            MinimumSignalToNoise = 0f,
        };
    }

    // B1 is a Blank with noise where the anchors are, or nothing at a height of 0; S1 to S4 are
    // samples, each 0.02 min later than the one before; S3 lacks Std C, and no file has Absent.
    private static AutomaticAlignmentRetentionTimeCorrectionResult Build(
        AutomaticRtCorrectionAnchorMode mode = AutomaticRtCorrectionAnchorMode.Hybrid,
        MoleculeMsReference[]? library = null,
        double blankHeight = 1e3d,
        int referenceFileId = -1,
        int onlyFirstAnchorIn = -1,
        int samples = 4,
        int blankOrder = 1,
        double blankShift = 0d,
        AutomaticAlignmentRetentionTimeCorrectionParameter? parameter = null) {
        parameter ??= Hybrid(mode);
        parameter.ReferenceFileId = referenceFileId;
        var files = Enumerable.Range(0, samples + 1).Select(id => new AnalysisFileBean {
            AnalysisFileId = id,
            AnalysisFileName = id == 0 ? "B1" : "S" + id.ToString(CultureInfo.InvariantCulture),
            AnalysisFileType = id == 0 ? AnalysisFileType.Blank : AnalysisFileType.Sample,
            AnalysisBatch = 1,
            AnalysisFileAnalyticalOrder = id == 0 ? blankOrder : id + 1,
        }).ToList();
        double Shift(AnalysisFileBean file) => file.AnalysisFileId == 0 ? blankShift : 0.02d * (file.AnalysisFileId - 1);
        double HeightIn(AnalysisFileBean file) => file.AnalysisFileId == 0 ? blankHeight : Height;
        bool Has(AnalysisFileBean file, MoleculeMsReference anchor) => anchor.ScanID != 3
            && HeightIn(file) > 0d
            && !(file.AnalysisFileId == 3 && anchor.ScanID == 2)
            && !(file.AnalysisFileId == onlyFirstAnchorIn && anchor.ScanID != 0);
        return AutomaticAlignmentRetentionTimeCorrection.Build(
            files,
            parameter,
            0.01d,
            file => new List<ChromatogramPeakFeature> { Peak(600d, 8.5d + Shift(file)), Peak(620d, 16d + Shift(file)) },
            parameter.AnchorMode == AutomaticRtCorrectionAnchorMode.Automatic ? Array.Empty<MoleculeMsReference>() : library ?? Library,
            (file, anchors) => new AutomaticRtCorrectionRawFileReading(
                new Ms1CycleProfile(Enumerable.Range(0, 2001).Select(scan => scan * 0.01d)),
                anchors.Select(anchor => Has(file, anchor) ? new AutomaticRtCorrectionUserAnchorObservation(anchor.ChromXs.RT.Value + Shift(file), anchor.PrecursorMz, HeightIn(file)) : null).ToArray(),
                anchors.Select(anchor => Has(file, anchor) ? "The only peak here." : "No signal here.").ToArray(),
                anchors.Select(anchor => Chromatogram(anchor.ChromXs.RT.Value, Shift(file), Has(file, anchor) ? HeightIn(file) : 0d)).ToArray()));
    }

    private static AutomaticRtCorrectionAnchorChromatogram Chromatogram(double libraryRt, double shift, double height) {
        var rts = Enumerable.Range(-60, 121).Select(scan => (float)(libraryRt + scan * 0.01d)).ToArray();
        return new AutomaticRtCorrectionAnchorChromatogram(
            rts,
            rts.Select(rt => (float)(100d + height * Math.Exp(-Math.Pow((rt - libraryRt - shift) / 0.04d, 2d)))).ToArray());
    }

    private static ChromatogramPeakFeature Peak(double mz, double rt) {
        return new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
            ChromXsLeft = new ChromXs(rt - 0.05d, ChromXType.RT, ChromXUnit.Min),
            ChromXsTop = new ChromXs(rt, ChromXType.RT, ChromXUnit.Min),
            ChromXsRight = new ChromXs(rt + 0.05d, ChromXType.RT, ChromXUnit.Min),
            PeakHeightTop = 10000d,
            Mass = mz,
        }) {
            PrecursorMz = mz,
            PeakShape = new ChromatogramPeakShape { SignalToNoise = 50f, GaussianSimilarityValue = 0.9f, IdealSlopeValue = 0.9f, SymmetryValue = 0.9f },
        };
    }

    private static MoleculeMsReference Anchor(int id, string name, double mz, double rt) {
        return new MoleculeMsReference {
            ScanID = id,
            Name = name,
            PrecursorMz = mz,
            ChromXs = new ChromXs(rt, ChromXType.RT, ChromXUnit.Min),
            RetentionTimeTolerance = 0.5f,
            MassTolerance = 0.005f,
            MinimumPeakHeight = 0f,
            IsTargetMolecule = true,
        };
    }
}
