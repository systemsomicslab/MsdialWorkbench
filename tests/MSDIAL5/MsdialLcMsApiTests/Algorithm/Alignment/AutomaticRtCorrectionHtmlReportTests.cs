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

    // Anchors with no other compound near are judged only by the file's few anchors: 3 MS1 cycles
    // off pass, in every file at once when the peak is wrong in the reference file.
    [TestMethod]
    [DataRow(AutomaticRtCorrectionAnchorMode.Automatic, "an anchor library with a False row for it, in the Hybrid mode, keeps it out.")]
    [DataRow(AutomaticRtCorrectionAnchorMode.Hybrid, "a False row for it in your anchor library keeps it out.")]
    public void AShiftThatJumpsAtAnAnchorNothingConfirms_IsPointedOut(AutomaticRtCorrectionAnchorMode mode, string advice) {
        var result = BuildAutomatic(mode, (file, anchor) => anchor == 3 && file != 2 ? 0.06d : 0d);
        Assert.IsTrue(result.Anchors.All(anchor => anchor.Used), "the correction keeps the anchor");

        var html = Render(result, Hybrid(mode));

        var first = Between(html, "Check these first", "</section>");
        Assert.AreEqual(1, Regex.Matches(first, ">Warning<").Count, "the jump and the way back are one: " + first);
        StringAssert.Contains(first, "The shift jumps at the automatic anchor m/z 400.000 at 9.00 min in 2 files: S3 (-0.060 min from 7.00 to 9.00 min), S4 (-0.060 min from 7.00 to 9.00 min). "
            + "Too few other compounds lie near it to say whether this is right. Look at its peak in these files; if it is wrong, " + advice);
        Assert.IsFalse(html.Contains("Nothing to check"));
    }

    // Wrong at 7 min in every file, later in two and earlier in one.
    [TestMethod]
    public void JumpsAtOneAnchorInSeveralFiles_AreOneItem() {
        var result = BuildAutomatic(AutomaticRtCorrectionAnchorMode.Automatic, (file, anchor) => (file, anchor) switch {
            (2, 2) or (4, 2) => 0.06d,
            (3, 2) => -0.06d,
            _ => 0d,
        }, 1d, 5d, 7d, 9d, 12d);

        var first = Between(Render(result, Hybrid(AutomaticRtCorrectionAnchorMode.Automatic)), "Check these first", "</section>");

        Assert.AreEqual(1, Regex.Matches(first, ">Warning<").Count, first);
        StringAssert.Contains(first, "The shift jumps at the automatic anchor m/z 300.000 at 7.00 min in 3 files: S2 (-0.060 min from 5.00 to 7.00 min), S3 (+0.060 min from 5.00 to 7.00 min), S4 (-0.060 min from 5.00 to 7.00 min).");
    }

    [TestMethod]
    public void AJumpToTheLastAnchor_LeavesOpenWhichOfTheTwoIsWrong() {
        var first = Between(Render(BuildAutomatic(AutomaticRtCorrectionAnchorMode.Automatic, (file, anchor) => anchor == 4 ? 0.06d : 0d, 1d, 4d, 7d, 9d, 11d), Hybrid(AutomaticRtCorrectionAnchorMode.Automatic)), "Check these first", "</section>");

        Assert.AreEqual(1, Regex.Matches(first, ">Warning<").Count, first);
        StringAssert.Contains(first, "The shift jumps between the automatic anchors m/z 400.000 at 9.00 min and m/z 500.000 at 11.00 min in 3 files: S2 (-0.060 min from 9.00 to 11.00 min)");
        StringAssert.Contains(first, "Too few other compounds lie near them to say whether this is right. Look at their peaks in these files; if one is wrong, ");
    }

    [TestMethod]
    public void AnAnchorOffTheTrendOfItsNeighboursFartherAway_IsPointedOut() {
        // The anchor at 4 min lies more than 3 min from the one before and the one after.
        var html = Render(BuildAutomatic(AutomaticRtCorrectionAnchorMode.Automatic, (file, anchor) => anchor == 1 && file == 3 ? 0.06d : 0d, 0.5d, 4d, 7.5d, 9d, 12d), Hybrid(AutomaticRtCorrectionAnchorMode.Automatic));

        var first = Between(html, "Check these first", "</section>");
        Assert.AreEqual(1, Regex.Matches(first, ">Warning<").Count, first);
        StringAssert.Contains(first, "The shift jumps at the automatic anchor m/z 200.000 at 4.00 min in 1 file: S3 (-0.060 min off the line between the anchors next to it). Too few other compounds lie near it to say whether this is right. Look at its peak in this file;");
    }

    [TestMethod]
    [DataRow("rounding to whole MS1 scans")]
    [DataRow("a drift that grows with the RT")]
    [DataRow("other compounds near show the same shift")]
    [DataRow("less than two fifths of the alignment's RT tolerance")]
    public void AShiftThatIsNotSuddenOrIsConfirmed_IsNot(string why) {
        var result = why switch {
            "rounding to whole MS1 scans" => BuildAutomatic(AutomaticRtCorrectionAnchorMode.Automatic, (file, anchor) => anchor == 3 ? 0.04d : 0d),
            "a drift that grows with the RT" => BuildAutomatic(AutomaticRtCorrectionAnchorMode.Automatic, (file, anchor) => 0.03d * anchor * (file - 1)),
            "less than two fifths of the alignment's RT tolerance" => BuildAutomatic(AutomaticRtCorrectionAnchorMode.Automatic, (file, anchor) => anchor == 3 ? 0.06d : 0d),
            // Four compounds within 1.5 min of one another on both sides of the change.
            _ => BuildAutomatic(AutomaticRtCorrectionAnchorMode.Automatic, (file, anchor) => anchor >= 4 ? 0.06d : 0d, 4.4d, 4.7d, 5d, 5.3d, 8d, 8.4d, 8.8d, 9.2d),
        };

        var html = Render(result, Hybrid(AutomaticRtCorrectionAnchorMode.Automatic), alignmentRtTolerance: why.StartsWith("less", StringComparison.Ordinal) ? 0.2d : 0.1d);

        StringAssert.Contains(html, "Nothing to check: every file was corrected.");
    }

    // S2 and S3 have the anchor at 6 min 0.1 min earlier; the other peaks up to it agree, those after
    // it lie as in the reference, where the correction still moves them.
    [TestMethod]
    [DataRow(AutomaticRtCorrectionAnchorMode.UserOnly, "It can help to add to your anchor library a compound that elutes there, or to use the anchor mode Hybrid, which adds automatic anchors where yours leave a gap.")]
    [DataRow(AutomaticRtCorrectionAnchorMode.Hybrid, "It can help to raise &quot;Maximum anchors&quot; (now 3), so that one more can be chosen there, or to add to your anchor library a compound that elutes there.")]
    public void WhereThePeaksBetweenTwoAnchorsDisagree_TheFilesAndTheRtsAreNamed(AutomaticRtCorrectionAnchorMode mode, string advice) {
        var parameter = Hybrid(mode);
        parameter.MaximumAnchorCount = 3;
        var html = Render(BuildWithPeaks(parameter, (file, rt) => file is 2 or 3 && rt <= 6d ? 0.1d * (rt - 2d) / 4d : 0d), parameter);

        var first = Between(html, "Check these first", "</section>");
        Assert.AreEqual(1, Regex.Matches(first, ">Warning<").Count, first);
        StringAssert.Contains(first, "From about 6.30 to 9.70 min, the correction moves the peaks of 2 files away from the reference file&#39;s: "
            + "S2 (0.059 min off after it, 0.000 before, from 6.30 to 9.70 min), S3 (0.059 min off after it, 0.000 before, from 6.30 to 9.70 min). "
            + "Between the anchors Std &lt;b&gt;B&lt;/b&gt; and Std C the shift is drawn as a straight line, which these peaks do not follow. " + advice);
        Assert.AreEqual(2, Regex.Matches(html, "<path class=\"peaks\"").Count, "their peaks are drawn");
        Assert.AreEqual(2, Regex.Matches(Between(html, "Every file and anchor</h2>", "</section>"), "The correction moves its peaks away from the reference file&#39;s in one stretch: 0.059 min off after it, 0.000 before, from 6.30 to 9.70 min.").Count);
    }

    [TestMethod]
    [DataRow(8d, 12d, "The stretch lies after the last used anchor, where the shift is taken to be the same as at that anchor.")]
    [DataRow(-1d, 3.5d, "The stretch lies before the first used anchor, where the shift is taken to be the same as at that anchor.")]
    public void BeyondTheOutermostAnchor_ThatIsSaid(double from, double to, string why) {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.UserOnly);
        // Every anchor is 0.1 min earlier in S2.
        var result = BuildWithPeaks(parameter, (file, rt) => file == 2 && !(rt > from && rt < to) ? 0.1d : 0d, firstAnchor: 5d, lastAnchor: 7d);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        Assert.AreEqual(1, Regex.Matches(first, ">Warning<").Count, first);
        StringAssert.Contains(first, why);
    }

    // Automatic anchors at 1, 4, 7, 10 and 13 min. In S3 and S4, or in S3 alone, the one at 10 min
    // lies 0.06 min late, which draws a line down to it from 4 min; the peaks between lie 0.1 min
    // early instead, so that the anchor at 7 min is refused where it is found with them.
    [TestMethod]
    [DataRow("Rejected in S3", "The anchor m/z 300.000 at 7.00 min (measured at 6.90 min), which lies in the stretch, was found in this file but not used, because its shift differs from that at the file&#39;s other anchors. It can help to use the anchor mode Hybrid with an anchor library that names a compound that elutes there. A compound you name is used even when its shift differs.")]
    [DataRow("Missing", "The anchor m/z 300.000 at 7.00 min, which lies in each file&#39;s stretch, was not found in these files. It can help to use the anchor mode Hybrid with an anchor library that names a compound that elutes there and is present in these files.")]
    [DataRow("Ambiguous", "The anchor m/z 300.000 at 7.00 min, which lies in each file&#39;s stretch, was not used in these files, because more than one peak fits. It can help to use the anchor mode Hybrid with an anchor library that names a compound that elutes there and is present in these files.")]
    [DataRow("Rejected in S3, missing in S4", "In S3: the anchor m/z 300.000 at 7.00 min (measured at 6.90 min), which lies in the stretch, was found in this file but not used, because its shift differs from that at the file&#39;s other anchors. It can help to use the anchor mode Hybrid with an anchor library that names a compound that elutes there. A compound you name is used even when its shift differs. "
        + "In S4: the anchor m/z 300.000 at 7.00 min, which lies in the stretch, was not found in this file. It can help to use the anchor mode Hybrid with an anchor library that names a compound that elutes there and is present in this file.")]
    [DataRow("Missing next to it", "The anchor m/z 300.000 at 9.70 min, which lies after each file&#39;s stretch, was not found in these files. It can help to use the anchor mode Hybrid with an anchor library that names a compound that elutes there and is present in these files.")]
    [DataRow("None, all anchors in use", "It can help to raise &quot;Maximum anchors&quot; (now 4), so that one more can be chosen there, or to use the anchor mode Hybrid with an anchor library that names a compound that elutes there.")]
    [DataRow("None, fewer anchors in use than allowed", "It can help to use the anchor mode Hybrid with an anchor library that names a compound that elutes there.")]
    public void WhatCanHelpDependsOnTheAnchorsThatLieThere(string there, string advice) {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.IntensityQuantile = 0.95f;
        parameter.MaximumAnchorCount = there == "None, all anchors in use" ? 4 : 12;
        var rts = there.StartsWith("None", StringComparison.Ordinal) ? new[] { 1d, 4d, 10d, 13d } : new[] { 1d, 4d, there == "Missing next to it" ? 9.7d : 7d, 10d, 13d };
        bool IsMissing(int file) => there.StartsWith("Missing", StringComparison.Ordinal) || there.EndsWith("in S4", StringComparison.Ordinal) && file == 4;
        double Later(int file, double rt) => file == 2 || there == "Rejected in S3" && file == 4 || rt < 4.5d ? 0d : rt < 9.3d ? -0.1d : rt < 11.5d ? 0.06d : 0d;
        var result = BuildAutomatic(
            AutomaticRtCorrectionAnchorMode.Automatic,
            (file, anchor) => rts.Length == 5 && anchor == 2 && file != 2 && IsMissing(file) ? double.NaN : Later(file, rts[anchor]),
            parameter,
            file => Enumerable.Range(0, 60).Select(index => (Mz: 700d + index, Rt: 0.5d + 0.22d * index)).Select(peak => Peak(peak.Mz, peak.Rt + (file == 1 ? 0d : Later(file, peak.Rt)), 2000d))
                .Concat(there == "Ambiguous" && file > 2 ? new[] { Peak(300d, 7.3d) } : Array.Empty<ChromatogramPeakFeature>()),
            rts);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        Assert.AreEqual(1, Regex.Matches(first, ">Warning<").Count, first);
        StringAssert.Contains(first, "Between the anchors m/z 200.000 at 4.00 min and m/z " + (rts.Length == 4 ? "300" : "400") + ".000 at 10.00 min the shift is drawn as a straight line, which these peaks do not follow. " + advice + "</span>");

        const string label = "The RT in the name of an automatic anchor is its RT in the reference file. The stretches are given in the RT measured in each file.";
        const string missing = " A compound that elutes more than the match RT tolerance (0.5 min) away from its RT in the reference file is not found either, so a large drift is possible where an anchor was not found.";
        const string more = " More automatic anchors rarely help where an anchor was not found or not used.";
        StringAssert.Contains(first, ">Note</span><span>" + label + (there.IndexOf("issing", StringComparison.Ordinal) > 0 ? missing : string.Empty) + (there.StartsWith("None", StringComparison.Ordinal) ? string.Empty : more) + "</span>");
    }

    // In S3 the shifts lie so far apart that the anchor at 7 min passes the outlier test, but not
    // the one against the compounds before and after it. The clear peaks around it have its shift.
    [TestMethod]
    public void AnAnchorRefusedByTheCompoundsOnBothSides_WasFound() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.IntensityQuantile = 0.95f;
        var result = BuildBetween(parameter, new[] { 1d, 2.5d, 4d, 7d, 10d, 11.5d, 13d }, (_, rt) => rt < 4.5d ? 0.1d : rt < 9.3d ? 0d : 0.2d, 3);
        Assert.AreEqual("OffBothSides", result.Anchors.Single(anchor => anchor.FileId == 3 && !anchor.Used).Status);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        StringAssert.Contains(first, "The anchor m/z 400.000 at 7.00 min, which lies in the stretch, was found in this file but not used, because the compounds around it do not share its shift, although the clear peaks closest to it do. ");
    }

    // The peaks of S3 between 4.5 and 9.3 min lie 0.1 min early, but the one taken for the anchor at
    // 7 min lies 0.2 min late.
    [TestMethod]
    public void AnAnchorTheCompoundsAroundItDoNotFollow_MayBeAnotherPeak() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.MaximumAnchorCount = 5;
        var result = BuildBetween(parameter, new[] { 1d, 4d, 7d, 10d, 13d }, (_, rt) => rt == 7d ? 0.2d : BetweenAnchors(rt), 3);
        Assert.AreEqual("LocalOutlier", result.Anchors.Single(anchor => anchor.FileId == 3 && anchor.ReferenceRt == 7d).Status);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        StringAssert.Contains(first, "The anchor m/z 300.000 at 7.00 min (measured at 7.20 min), which lies in the stretch, was found in this file but not used, because the compounds around it do not have its shift. It may be another peak. "
            + "It can help to use the anchor mode Hybrid with an anchor library that names a compound that elutes there.</span>");
        Assert.IsFalse(first.Contains("elutes differently"));
    }

    // Most compounds within 3 min of the anchor at 7 min lie 0.2 min late in S3, as the other anchors
    // do, but not those right around it. The page's table gives the same reason.
    [TestMethod]
    public void AnAnchorThePeaksRightAroundItConfirm_IsNoOtherPeak() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.MaximumAnchorCount = 5;
        parameter.LocalSupportRtWindow = 3f;
        var result = BuildBetween(parameter, new[] { 1d, 4d, 7d, 10d, 13d }, (_, rt) => rt is > 5.7d and < 8.3d ? 0d : 0.2d, 3);
        Assert.AreEqual("LocalOutlier", result.Anchors.Single(anchor => anchor.FileId == 3 && anchor.ReferenceRt == 7d).Status);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        StringAssert.Contains(first, "The anchor m/z 300.000 at 7.00 min, which lies in the stretch, was found in this file but not used, because the compounds around it do not share its shift, although the clear peaks closest to it do. ");
        StringAssert.Contains(Between(Render(result, parameter), "Every file and anchor</h2>", "</section>"), "Not used: its shift disagrees with the other compounds near it, which suggest -0.200 min.");
    }

    // Every anchor of S3 lies 0.2 min late, as the peaks near them do. Of the compounds within 3 min of
    // the one at 7 min most do not, so it is refused, though its shift is that of the others.
    [TestMethod]
    public void AnAnchorWithTheShiftOfTheOthers_IsNotSaidToDifferFromThem() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.MaximumAnchorCount = 5;
        parameter.LocalSupportRtWindow = 3f;
        var result = BuildBetween(parameter, new[] { 1d, 3d, 7d, 11d, 13d }, (_, rt) => rt is > 3.3d and < 5.7d or > 8.3d and < 10.7d ? 0d : 0.2d, 3);
        var inS3 = result.Anchors.Where(anchor => anchor.FileId == 3).ToList();
        Assert.AreEqual("LocalOutlier", inS3.Single(anchor => anchor.ReferenceRt == 7d).Status);
        Assert.IsTrue(inS3.All(anchor => Math.Abs(anchor.OriginalRt!.Value - anchor.ReferenceRt - 0.2d) < 1e-9));

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        StringAssert.Contains(first, "The anchor m/z 300.000 at 7.00 min (measured at 7.20 min), which lies after the stretch, was found in this file but not used, because the compounds around it do not share its shift, although the clear peaks closest to it do. ");
        Assert.IsFalse(first.Contains("differs from that at the file"), first);
        Assert.AreEqual(2, Regex.Matches(first, ">Warning<").Count, first);
        foreach (var once in new[] { "The RT in the name of an automatic anchor", "More automatic anchors rarely help" }) {
            Assert.AreEqual(1, Regex.Matches(first, once).Count, first);
        }
    }

    // S3 has the anchor at 10.2 min before the one at 10 min.
    [TestMethod]
    public void AnAnchorOutOfRtOrder_IsSaidToBe() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.IntensityQuantile = 0.95f;
        parameter.OutlierMadThreshold = 0f;
        var result = BuildBetween(parameter, new[] { 1d, 4d, 10d, 10.2d, 13d }, (_, rt) => rt == 10.2d ? -0.2d : BetweenAnchors(rt), 3);
        Assert.AreEqual("NonMonotonic", result.Anchors.Single(anchor => anchor.FileId == 3 && anchor.ReferenceRt == 10.2d).Status);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        StringAssert.Contains(first, "The anchor m/z 400.000 at 10.20 min (measured at 10.00 min), which lies after the stretch, was found in this file but not used, because with it the anchors would no longer be in the RT order of the reference file. It can help to ");
        Assert.IsFalse(first.Contains("is used even when its shift differs"), "a named compound out of RT order can be left out too");
    }

    // S3 and S4 lie 0.1 min late up to 7.3 min and at the end, but not between. S4 lacks the anchor at
    // the end, so that its shift stays as it is at the one at 7 min.
    [TestMethod]
    public void WhereSomeFilesHaveNoAnchorAfterTheStretch_TheyAreNamed() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.IntensityQuantile = 0.95f;
        var result = BuildBetween(parameter, new[] { 1d, 4d, 7d, 13d }, (file, rt) => file == 4 && rt == 13d ? double.NaN : rt is > 7.3d and < 12.5d ? 0d : 0.1d, 3, 4);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        Assert.AreEqual(1, Regex.Matches(first, ">Warning<").Count, first);
        StringAssert.Contains(first, "Between two used anchors the shift is drawn as a straight line; before the first and after the last it stays as it is at that anchor. These peaks do not follow that. "
            + "The stretch ends after the last used anchor in S4. In S4: the anchor m/z 400.000 at 13.00 min, which lies after the stretch, was not found in this file. ");
    }

    // S3 and S4 lack the anchor at 8 min. Their peaks lie off the line from the anchor at 3 min to the
    // one at 10 min, in S3 up to 9.3 min, in S4 up to 6.6 min only.
    [TestMethod]
    public void AnAnchorInTheStretchOfOneFileAndAfterThatOfAnother_IsSaidOfEach() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.IntensityQuantile = 0.95f;
        var result = BuildBetween(parameter, new[] { 1d, 3d, 8d, 10d, 13d }, (file, rt) => rt == 8d ? double.NaN : rt < 3.2d ? 0d : rt < (file == 3 ? 9.3d : 6.6d) ? -0.1d : 0.05d * (Math.Min(rt, 10d) - 3d), 3, 4);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        Assert.AreEqual(1, Regex.Matches(first, ">Warning<").Count, first);
        StringAssert.Contains(first, "The anchor m/z 300.000 at 8.00 min, which lies in the stretch of S3, and after that of S4, was not found in these files. ");
    }

    // Both files lie 0.25 min late from 9.3 min on. S3 has the anchor at 5.2 min, which S4 lacks; both
    // lack the one at 9.7 min, but in S4 the one at 5.2 min lies in the stretch itself.
    [TestMethod]
    public void AnAnchorThatOnlySomeOfTheFilesLack_IsNamedWithThose() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.IntensityQuantile = 0.95f;
        parameter.OutlierMadThreshold = 0f;
        var result = BuildBetween(parameter, new[] { 1d, 4d, 5.2d, 9.7d, 10d, 13d }, (file, rt) => file == 4 && rt == 5.2d || rt == 9.7d ? double.NaN : rt < 9.3d ? 0d : 0.25d, 3, 4);
        Assert.IsTrue(result.Anchors.Single(anchor => anchor.FileId == 3 && anchor.ReferenceRt == 5.2d).Used);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        Assert.AreEqual(1, Regex.Matches(first, ">Warning<").Count, first);
        StringAssert.Contains(first, "the peaks of 2 files away");
        StringAssert.Contains(first, "The anchor m/z 300.000 at 5.20 min, which lies in the stretch of S4, was not found in this file. The anchor m/z 400.000 at 9.70 min, which lies after the stretch of S3, was not found in this file. It can help to ");
    }

    // S3 lacks the anchor at 7 min, in the middle of the stretch; the one at 9.7 min, after it, is
    // found there and refused.
    [TestMethod]
    public void AnAnchorInTheStretch_SaysMoreThanOneNextToIt() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.IntensityQuantile = 0.95f;
        var result = BuildBetween(parameter, new[] { 1d, 4d, 7d, 9.7d, 10d, 13d }, (_, rt) => rt == 7d ? double.NaN : rt == 9.7d ? -0.25d : BetweenAnchors(rt), 3);
        Assert.AreEqual("MadOutlier", result.Anchors.Single(anchor => anchor.FileId == 3 && anchor.ReferenceRt == 9.7d).Status);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        StringAssert.Contains(first, "The anchor m/z 300.000 at 7.00 min, which lies in the stretch, was not found in this file. ");
        Assert.IsFalse(first.Contains("at 9.70 min"), first);
    }

    // Std B is missing in S2, whose peaks lie as in the reference up to Std C, which lies 0.1 min earlier.
    [TestMethod]
    public void ACompoundYouNamedThatIsMissing_CanLieOutsideItsRowsTolerance() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.UserOnly);
        var result = BuildWithPeaks(parameter, (file, rt) => file != 2 ? 0d : rt == 6d ? double.NaN : rt >= 11d ? 0.1d : 0d);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        StringAssert.Contains(first, "Your anchor Std &lt;b&gt;B&lt;/b&gt;, which lies in the stretch, was not found in this file. "
            + "It can help to add to your anchor library a compound that elutes there and is present in this file.</span>");
        StringAssert.Contains(first, ">Note</span><span>A compound that elutes farther from its RT in your library than the RT tolerance of its row is not found either, so a large drift is possible where an anchor was not found.</span>");
    }

    // The file with the most of the person's anchors is chosen, so one more can make it another.
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void NamingACompoundCanChangeTheReferenceFile_IsSaidWhereItWasChosenAutomatically(bool isNamed) {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.UserOnly);
        var result = BuildWithPeaks(parameter, (file, rt) => file is 2 or 3 && rt <= 6d ? 0.1d * (rt - 2d) / 4d : 0d, referenceFileId: isNamed ? 1 : -1);
        var id = result.Correction.ReferenceFileId;

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        StringAssert.Contains(first, "It can help to add to your anchor library a compound that elutes there");
        Assert.AreEqual(isNamed ? 0 : 1, Regex.Matches(first, "A compound you name can change which reference file is chosen automatically, and with it every shift on this page. "
            + $"To keep the present one, set &quot;Reference file&quot; of the automatic RT correction to S{id} \\(in a method file, &quot;Automatic RT correction reference file ID: {id}&quot;\\).").Count, first);
        Assert.IsFalse(Render(Build(), Hybrid()).Contains("A compound you name can change"), "only where the page advises to name one");
    }

    // The first peak of the stretch and the one taken for the anchor at 6.54 min both lie at 6.34 min.
    [TestMethod]
    public void AnAnchorWhereTheStretchBegins_LiesInIt() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.MaximumAnchorCount = 5;
        var result = BuildBetween(parameter, new[] { 1d, 4d, 6.54d, 10d, 13d }, (_, rt) => rt == 6.54d ? -0.2d : BetweenAnchors(rt), 3);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        StringAssert.Contains(first, "from 6.34 to ");
        StringAssert.Contains(first, "The anchor m/z 300.000 at 6.54 min (measured at 6.34 min), which lies in the stretch, was found in this file but not used, because ");
    }

    // The outermost anchors stay where they are when more may be chosen.
    [TestMethod]
    public void BeyondTheOutermostAnchor_MoreAnchorsAreNotAdvised() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.IntensityQuantile = 0.98f;
        parameter.MaximumAnchorCount = 3;
        double Later(int file, double rt) => file == 3 && rt < 9.3d ? 0.06d : 0d;
        var result = BuildAutomatic(
            AutomaticRtCorrectionAnchorMode.Automatic,
            (file, anchor) => file == 3 ? 0.06d : 0d,
            parameter,
            file => Enumerable.Range(0, 60).Select(index => (Mz: 700d + index, Rt: 0.5d + 0.22d * index)).Select(peak => Peak(peak.Mz, peak.Rt + Later(file, peak.Rt), 2000d)),
            1d, 5d, 9d);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        StringAssert.Contains(first, "The stretch lies after the last used anchor, where the shift is taken to be the same as at that anchor. It can help to use the anchor mode Hybrid with an anchor library that names a compound that elutes there.</span>");
    }

    // How much later a file has the peak of an RT: some 0.1 min earlier between 4.5 and 9.3 min,
    // where the anchors at 4 and 10 min draw a line the other way.
    private static double BetweenAnchors(double rt) => rt < 4.5d ? 0d : rt < 9.3d ? -0.1d : rt < 11.5d ? 0.06d : 0d;

    // Automatic anchors at the given RTs, and 60 lower peaks along the run; in the files named, both lie
    // later by what is given, or are missing at NaN.
    private static AutomaticAlignmentRetentionTimeCorrectionResult BuildBetween(AutomaticAlignmentRetentionTimeCorrectionParameter parameter, double[] rts, Func<int, double, double> later, params int[] files) {
        double Later(int file, double rt) => files.Contains(file) ? later(file, rt) : 0d;
        return BuildAutomatic(
            AutomaticRtCorrectionAnchorMode.Automatic,
            (file, anchor) => Later(file, rts[anchor]),
            parameter,
            file => Enumerable.Range(0, 60).Select(index => (Mz: 700d + index, Rt: 0.5d + 0.22d * index)).Select(peak => Peak(peak.Mz, peak.Rt + Later(file, peak.Rt), 2000d)),
            rts);
    }

    [TestMethod]
    public void AnAnchorThePeaksAroundItDoNotConfirm_IsNamedAsTheCause() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.UserOnly);
        // Std B alone lies 0.1 min earlier in S2.
        var result = BuildWithPeaks(parameter, (file, rt) => file == 2 && rt == 6d ? 0.1d : 0d);

        var first = Between(Render(result, parameter), "Check these first", "</section>");

        StringAssert.Contains(first, "the correction moves the peaks of 1 file away from the reference file&#39;s: S2 (");
        StringAssert.Contains(first, "Your anchor Std &lt;b&gt;B&lt;/b&gt; (measured at 5.90 min) lies there. Check in its chromatogram that the right peak was taken in this file.");
    }

    [TestMethod]
    public void PeaksThatFollowTheCorrection_AreNoWarning() {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.UserOnly);
        var html = Render(BuildWithPeaks(parameter, (file, rt) => file == 2 ? rt <= 6d ? 0.1d * (rt - 2d) / 4d : 0.1d * (11d - rt) / 5d : 0d), parameter);

        StringAssert.Contains(html, "Nothing to check: every file was corrected");
        Assert.IsFalse(html.Contains("<path class=\"peaks\""));
    }

    // Lower than the anchors, the peaks near 9 min cannot take part in the correction.
    [TestMethod]
    [DataRow(0.06d, null)]
    [DataRow(0d, "Other peaks near it suggest another shift. Look at its peak in these files; if it is wrong, ")]
    public void AJumpThatOtherPeaksConfirm_IsNotPointedOut(double shiftOfTheOthers, string? said) {
        var parameter = Hybrid(AutomaticRtCorrectionAnchorMode.Automatic);
        parameter.IntensityQuantile = 0.5f;
        var others = Enumerable.Range(0, 6).Select(index => (Mz: 700d + 10d * index, Rt: 8.7d + 0.1d * index)).ToArray();
        var result = BuildAutomatic(AutomaticRtCorrectionAnchorMode.Automatic, (file, anchor) => anchor == 3 && file != 2 ? 0.06d : 0d, parameter,
            file => others.Select(other => Peak(other.Mz, other.Rt + (file is 3 or 4 ? shiftOfTheOthers : 0d), 2000d)), 1d, 4d, 7d, 9d, 11d, 13d);
        Assert.AreEqual(6, result.Anchors.Select(anchor => anchor.AnchorId).Distinct().Count(), "the others are no anchors");

        var html = Render(result, parameter);

        if (said is null) {
            StringAssert.Contains(html, "Nothing to check: every file was corrected.");
            return;
        }
        var first = Between(html, "Check these first", "</section>");
        StringAssert.Contains(first, "The shift jumps at the automatic anchor m/z 400.000 at 9.00 min in 2 files: S3 (-0.060 min from 7.00 to 9.00 min), S4 (-0.060 min from 7.00 to 9.00 min). " + said);
    }

    // The anchors Std A, Std B and Std C at 2, 6 and 11 min, and a peak every 0.2 min from 0.7 to
    // 12.1 min; earlier says how much earlier than in S1, the reference, a file has the peak of an RT;
    // NaN when it lacks the anchor there.
    private static AutomaticAlignmentRetentionTimeCorrectionResult BuildWithPeaks(AutomaticAlignmentRetentionTimeCorrectionParameter parameter, Func<int, double, double> earlier, double firstAnchor = 2d, double lastAnchor = 11d, int referenceFileId = 1) {
        parameter.ReferenceFileId = referenceFileId;
        var library = new[] { Anchor(0, "Std A", 200.1d, firstAnchor), Anchor(1, "Std <b>B</b>", 300.2d, 6d), Anchor(2, "Std C", 400.3d, lastAnchor) };
        return AutomaticAlignmentRetentionTimeCorrection.Build(
            Samples(),
            parameter,
            0.01d,
            // A peak lies at rt when measured, so that the shifts are those at the RTs asked for.
            file => Enumerable.Range(0, 58).Select(index => (Mz: 500d + index, Rt: 0.7d + 0.2d * index))
                .Select(peak => Peak(peak.Mz, file.AnalysisFileId == 1 ? peak.Rt : peak.Rt - earlier(file.AnalysisFileId, peak.Rt))).ToList(),
            library,
            (file, anchors) => new AutomaticRtCorrectionRawFileReading(
                new Ms1CycleProfile(Enumerable.Range(0, 1501).Select(scan => scan * 0.01d)),
                anchors.Select(anchor => (Anchor: anchor, Rt: anchor.ChromXs.RT.Value - (file.AnalysisFileId == 1 ? 0d : earlier(file.AnalysisFileId, anchor.ChromXs.RT.Value))))
                    .Select(item => double.IsNaN(item.Rt) ? null : new AutomaticRtCorrectionUserAnchorObservation(item.Rt, item.Anchor.PrecursorMz, Height)).ToArray(),
                anchors.Select(_ => string.Empty).ToArray(),
                anchors.Select(_ => (AutomaticRtCorrectionAnchorChromatogram?)null).ToArray()));
    }

    private static List<AnalysisFileBean> Samples() => Enumerable.Range(1, 4).Select(id => new AnalysisFileBean {
        AnalysisFileId = id,
        AnalysisFileName = "S" + id.ToString(CultureInfo.InvariantCulture),
        AnalysisFileType = AnalysisFileType.Sample,
        AnalysisBatch = 1,
        AnalysisFileAnalyticalOrder = id,
    }).ToList();

    private static AutomaticAlignmentRetentionTimeCorrectionResult BuildAutomatic(AutomaticRtCorrectionAnchorMode mode, Func<int, int, double> shift, params double[] rts) => BuildAutomatic(mode, shift, Hybrid(mode), _ => Array.Empty<ChromatogramPeakFeature>(), rts);

    // The correction with automatic anchors at 100, 200, ... m/z and the given RTs, one MS1 scan
    // every 0.02 min; S1 is the reference, and shift says how much later a file (2 to 4) has an
    // anchor, or NaN when it lacks it.
    private static AutomaticAlignmentRetentionTimeCorrectionResult BuildAutomatic(AutomaticRtCorrectionAnchorMode mode, Func<int, int, double> shift, AutomaticAlignmentRetentionTimeCorrectionParameter parameter, Func<int, IEnumerable<ChromatogramPeakFeature>> others, params double[] rts) {
        if (rts.Length == 0) {
            rts = new[] { 1d, 4d, 7d, 9d, 12d };
        }
        parameter.MinimumAnchorCount = 3;
        parameter.ReferenceFileId = 1;
        var falseRow = Anchor(0, "Not this", 900d, 14d);
        falseRow.IsTargetMolecule = false;
        return AutomaticAlignmentRetentionTimeCorrection.Build(
            Samples(),
            parameter,
            0.01d,
            file => rts.Select((rt, anchor) => (Mz: 100d * (anchor + 1), Rt: rt + (file.AnalysisFileId == 1 ? 0d : shift(file.AnalysisFileId, anchor))))
                .Where(peak => !double.IsNaN(peak.Rt)).Select(peak => Peak(peak.Mz, peak.Rt)).Concat(others(file.AnalysisFileId)).ToList(),
            mode == AutomaticRtCorrectionAnchorMode.Automatic ? Array.Empty<MoleculeMsReference>() : new[] { falseRow },
            (file, anchors) => new AutomaticRtCorrectionRawFileReading(
                new Ms1CycleProfile(Enumerable.Range(0, 751).Select(scan => scan * 0.02d)),
                Array.Empty<AutomaticRtCorrectionUserAnchorObservation?>(),
                Array.Empty<string>(),
                Array.Empty<AutomaticRtCorrectionAnchorChromatogram?>()));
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
    [DataRow("OffBothSides")]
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

    private static string Render(AutomaticAlignmentRetentionTimeCorrectionResult result, AutomaticAlignmentRetentionTimeCorrectionParameter parameter, string resultName = "Result", double alignmentRtTolerance = 0.1d) {
        return AutomaticRtCorrectionHtmlReport.Render(result, parameter, new AutomaticRtCorrectionReportHeader(resultName, "Run", "anchors.txt", Sha256, alignmentRtTolerance: alignmentRtTolerance));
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

    private static ChromatogramPeakFeature Peak(double mz, double rt, double height = 10000d) {
        return new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
            ChromXsLeft = new ChromXs(rt - 0.05d, ChromXType.RT, ChromXUnit.Min),
            ChromXsTop = new ChromXs(rt, ChromXType.RT, ChromXUnit.Min),
            ChromXsRight = new ChromXs(rt + 0.05d, ChromXType.RT, ChromXUnit.Min),
            PeakHeightTop = height,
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
