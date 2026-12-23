using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests;

[TestClass]
public class DividedRowJoinerTests
{
    // Invented data. The tolerances are 0.1 min and 0.01, so rows join within 0.005 and within half a peak width (0.12 min here).
    // All files are of one sample class unless a test names the classes.
    private const double Mz = 300d;

    [TestMethod]
    public void RowsOfOneIonThatMovedAreJoinedOnlyWhenTheSwitchIsOn() {
        // The ion moves by 0.11 min after the third of six files.
        var files = Enumerable.Range(0, 6).Select(i => new[] { Peak(i, Mz, i < 3 ? 5.00 : 5.11) }).ToArray();

        var divided = Join(files, isOn: false);
        CollectionAssert.AreEqual(new[] { "0 1 2 - - -", "- - - 3 4 5" }, Rows(divided));

        var joined = Join(files, isOn: true);
        CollectionAssert.AreEqual(new[] { "0 1 2 3 4 5" }, Rows(joined));
        for (var i = 0; i < 6; i++) {
            Assert.AreEqual(i, joined[0].AlignedPeakProperties[i].FileID);
        }
    }

    [TestMethod]
    public void TwoCompoundsFoundSideBySideStayApart() {
        var files = Enumerable.Range(0, 6).Select(i => new[] { Peak(i, Mz, 5.00), Peak(10 + i, Mz, 5.11) }).ToArray();
        Assert.AreEqual(2, Join(files, isOn: true).Count);
    }

    [DataTestMethod]
    [DataRow("a a a b b b", 2, DisplayName = "Each compound in one sample group only")]
    [DataRow("a a b a b b", 1, DisplayName = "A group with files of both rows")]
    [DataRow("a b c d e f", 2, DisplayName = "No two files of one class")]
    public void RowsJoinOnlyWhenOneSampleClassHasFilesOfBoth(string classes, int rows) {
        var files = Enumerable.Range(0, 6).Select(i => new[] { Peak(i, Mz, i < 3 ? 5.00 : 5.11) }).ToArray();
        Assert.AreEqual(rows, Join(files, isOn: true, classes.Split(' ')).Count);
    }

    [TestMethod]
    public void AnIonOfTheBlanksStaysApartWithoutClasses() {
        var files = Enumerable.Range(0, 6).Select(i => new[] { Peak(i, Mz, i < 3 ? 5.00 : 5.11) }).ToArray();
        var types = Enumerable.Range(0, 6).Select(i => i < 3 ? AnalysisFileType.Sample : AnalysisFileType.Blank).ToArray();
        Assert.AreEqual(2, Join(files, isOn: true, types: types).Count);
    }

    [TestMethod]
    public void PooledSamplesWithBothCompoundsDoNotJoinTwoGroups() {
        // Ten files each of two groups, and two pools with both compounds. The pools are one sixth of the files of each row.
        var files = Enumerable.Range(0, 22).Select(i => i < 20
            ? new[] { Peak(i, Mz, i < 10 ? 5.00 : 5.11) }
            : new[] { Peak(i, Mz, 5.00), Peak(100 + i, Mz, 5.11) }).ToArray();
        var classes = Enumerable.Range(0, 22).Select(i => i < 10 ? "control" : i < 20 ? "treated" : "pool").ToArray();
        Assert.AreEqual(2, Join(files, isOn: true, classes).Count);
    }

    [TestMethod]
    public void OfTwoPeaksInOneFileTheHigherOneStays() {
        // One of the five files of the smaller row has a peak in both: a fifth, which is still allowed.
        var files = new[] {
            new[] { Peak(0, Mz, 5.00) }, new[] { Peak(1, Mz, 5.00) }, new[] { Peak(2, Mz, 5.00) }, new[] { Peak(3, Mz, 5.00) }, new[] { Peak(4, Mz, 5.00) },
            new[] { Peak(5, Mz, 5.00, height: 1000), Peak(15, Mz, 5.11, height: 9000) },
            new[] { Peak(6, Mz, 5.11) }, new[] { Peak(7, Mz, 5.11) }, new[] { Peak(8, Mz, 5.11) }, new[] { Peak(9, Mz, 5.11) },
        };
        CollectionAssert.AreEqual(new[] { "0 1 2 3 4 15 6 7 8 9" }, Rows(Join(files, isOn: true)));

        var joiner = new DividedRowJoiner(Parameter(isOn: true), Files(files.Length), new ReferenceEvaluator());
        joiner.Join(Join(files, isOn: false));
        Assert.AreEqual((1, 1), (joiner.JoinedRows, joiner.LeftOutPeaks));

        // Two of six are too many.
        files[4] = new[] { Peak(4, Mz, 5.00), Peak(14, Mz, 5.11) };
        Assert.AreEqual(2, Join(files, isOn: true).Count);
    }

    [DataTestMethod]
    [DataRow(0.004, 0.11, 1, DisplayName = "Near in m/z and retention time")]
    [DataRow(0.006, 0.11, 2, DisplayName = "More than half the MS1 tolerance apart")]
    [DataRow(0.000, 0.13, 2, DisplayName = "More than half a peak width apart")]
    public void RowsJoinOnlyWhenTheyAreNear(double mzDifference, double rtDifference, int rows) {
        var files = Enumerable.Range(0, 6).Select(i => new[] { i < 3 ? Peak(i, Mz, 5.00) : Peak(i, Mz + mzDifference, 5.00 + rtDifference) }).ToArray();
        Assert.AreEqual(rows, Join(files, isOn: true).Count);
    }

    [TestMethod]
    public void WidePeaksDoNotJoinBeyondTwiceTheTolerance() {
        static ChromatogramPeakFeature[][] Files(double difference) =>
            Enumerable.Range(0, 6).Select(i => new[] { Peak(i, Mz, i < 3 ? 5.00 : 5.00 + difference, halfWidth: 0.5) }).ToArray();
        Assert.AreEqual(1, Join(Files(0.19), isOn: true).Count);
        Assert.AreEqual(2, Join(Files(0.21), isOn: true).Count);
    }

    [TestMethod]
    public void RowsMatchedToDifferentReferencesStayApart() {
        static ChromatogramPeakFeature[][] Files(string? first, string? second) =>
            Enumerable.Range(0, 6).Select(i => new[] { Named(Peak(i, Mz, i < 3 ? 5.00 : 5.11), i < 3 ? first : second) }).ToArray();
        Assert.AreEqual(2, Join(Files("Compound A", "Compound B"), isOn: true).Count);
        Assert.AreEqual(1, Join(Files("Compound A", "Compound A"), isOn: true).Count);
        Assert.AreEqual(1, Join(Files("Compound A", null), isOn: true).Count);
    }

    [TestMethod]
    public void RowsMatchedToStereoisomersStayApart() {
        // The keys differ after the first block, which leaves out the stereochemistry.
        static ChromatogramPeakFeature[][] Files(string first, string second) =>
            Enumerable.Range(0, 6).Select(i => new[] { Named(Peak(i, Mz, i < 3 ? 5.00 : 5.11), i < 3 ? "Sugar A" : "Sugar B", i < 3 ? first : second) }).ToArray();
        Assert.AreEqual(2, Join(Files("AAAAAAAAAAAAAA-BBBBBBBBSA-N", "AAAAAAAAAAAAAA-CCCCCCCCSA-N"), isOn: true).Count);
        Assert.AreEqual(1, Join(Files("AAAAAAAAAAAAAA-BBBBBBBBSA-N", "AAAAAAAAAAAAAA-BBBBBBBBSA-N"), isOn: true).Count);
    }

    [TestMethod]
    public void IonsOfDifferentChargeStayApart() {
        var files = Enumerable.Range(0, 6).Select(i => new[] { Peak(i, Mz, i < 3 ? 5.00 : 5.11) }).ToArray();
        foreach (var file in files.Take(3)) {
            file[0].PeakCharacter.Charge = 2;
        }
        Assert.AreEqual(2, Join(files, isOn: true).Count);
    }

    [TestMethod]
    public void AnIsotopeDoesNotJoinAMonoisotopicIon() {
        var files = Enumerable.Range(0, 6).Select(i => new[] { Peak(i, Mz, i < 3 ? 5.00 : 5.11) }).ToArray();
        foreach (var file in files.Take(3)) {
            file[0].PeakCharacter.IsotopeWeightNumber = 1;
        }
        Assert.AreEqual(2, Join(files, isOn: true).Count);
    }

    [TestMethod]
    public void ThreePartsOfOneIonBecomeOneRowAndOtherRowsStayAsTheyAre() {
        // 5.00, 5.11 and 5.22: the outer two are too far apart for each other, and meet through the middle one.
        var files = Enumerable.Range(0, 9).Select(i => new[] {
            Peak(20 + i, 200d, 3.00), Peak(i, Mz, i < 2 ? 5.00 : i < 7 ? 5.11 : 5.22, halfWidth: 0.15), Peak(40 + i, 400d, 7.00),
        }).ToArray();
        CollectionAssert.AreEqual(
            new[] { "20 21 22 23 24 25 26 27 28", "0 1 2 3 4 5 6 7 8", "40 41 42 43 44 45 46 47 48" },
            Rows(Join(files, isOn: true)));
    }

    [TestMethod]
    public void ThreeEqualPartsOfOneIonBecomeOneRow() {
        // After the first join the center of the row is 0.165 min from the third part, but its nearest part is 0.11 min away.
        var files = Enumerable.Range(0, 9).Select(i => new[] { Peak(i, Mz, 5.00 + 0.11 * (i / 3)) }).ToArray();
        CollectionAssert.AreEqual(new[] { "0 1 2 3 4 5 6 7 8" }, Rows(Join(files, isOn: true)));
    }

    [TestMethod]
    public void AChainOfRowsDoesNotGrowBeyondOnePeakWidth() {
        // Eight parts of 0.11 min each. The peaks are 0.24 min wide, so at most three parts come together.
        var files = Enumerable.Range(0, 24).Select(i => new[] { Peak(i, Mz, 5.00 + 0.11 * (i / 3)) }).ToArray();
        foreach (var row in Join(files, isOn: true)) {
            var times = row.AlignedPeakProperties.Where(peak => peak.PeakID >= 0).Select(peak => peak.ChromXsTop.RT.Value).ToArray();
            Assert.IsTrue(times.Max() - times.Min() < 0.24, $"{times.Min()} to {times.Max()}");
        }
    }

    [DataTestMethod]
    [DataRow(true, true)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(false, false)]
    public void AGapOfAJoinedRowIsFilledAsFarAwayAsItsPeaksLie(bool isForceInsert, bool isInFirstPart) {
        // The ion moved from 5.00 to 5.19 min. In the last file it is at one of the two places, too low for a detected peak,
        // and more than the tolerance from the center of the joined row when it is at the first one.
        const int last = 12;
        var place = isInFirstPart ? 5.00 : 5.19;
        var files = Enumerable.Range(0, last + 1).Select(i => i == last ? [] : new[] { Peak(i, Mz, i < 3 ? 5.00 : 5.19, halfWidth: 0.2) }).ToArray();
        var row = Join(files, isOn: true).Single();
        var spectra = Enumerable.Range(0, 400).Select(i => 4d + 0.005 * i).Select((time, i) => new RawSpectrum {
            Index = i, ScanNumber = i, ScanStartTime = time, MsLevel = 1, ScanPolarity = ScanPolarity.Positive,
            Spectrum = [new RawPeakElement { Mz = Mz, Intensity = Math.Round(900d * Math.Exp(-Math.Pow((time - place) / 0.05, 2) / 2d)) }],
        }).ToArray();
        var parameter = new MsdialLcmsParameter { AlignmentBaseParam = Parameter(isOn: true) };
        parameter.IsForceInsertForGapFilling = isForceInsert;

        new LcmsGapFiller(parameter).GapFill(new Ms1Spectra(spectra, IonMode.Positive, AcquisitionType.DDA), row, last);

        var filled = row.AlignedPeakProperties[last];
        Assert.AreEqual(place, filled.ChromXsTop.RT.Value, 0.006);
        Assert.IsTrue(filled.PeakHeightTop > 850d, $"height {filled.PeakHeightTop}");
    }

    [TestMethod]
    public void WithoutADividedRowNothingChanges() {
        var files = Enumerable.Range(0, 4).Select(i => new[] { Peak(i, Mz, 5.00), Peak(10 + i, Mz, 6.00), Peak(20 + i, 350d, 5.00) }).ToArray();
        CollectionAssert.AreEqual(Rows(Join(files, isOn: false)), Rows(Join(files, isOn: true)));
    }

    private static AlignmentBaseParameter Parameter(bool isOn) =>
        new() { RetentionTimeAlignmentTolerance = 0.1f, Ms1AlignmentTolerance = 0.01f, JoinDividedRows = isOn };

    private static List<AnalysisFileBean> Files(int count, string[]? classes = null, AnalysisFileType[]? types = null) =>
        Enumerable.Range(0, count).Select(i => new AnalysisFileBean {
            AnalysisFileId = i, AnalysisFileClass = classes?[i] ?? "1", AnalysisFileType = types?[i] ?? AnalysisFileType.Sample,
        }).ToList();

    private static List<AlignmentSpotProperty> Join(ChromatogramPeakFeature[][] peaks, bool isOn, string[]? classes = null, AnalysisFileType[]? types = null) {
        var accessor = new StubAccessor(peaks.Select(file => file.ToList()).ToList());
        return new LcmsPeakJoiner(Parameter(isOn), accessor, new ReferenceEvaluator()).Join(Files(peaks.Length, classes, types), 0, accessor);
    }

    // The peak of each file in each row, by its ID; a dash where there is none.
    private static string[] Rows(List<AlignmentSpotProperty> spots) =>
        spots.Select(spot => string.Join(" ", spot.AlignedPeakProperties.Select(peak => peak.PeakID < 0 ? "-" : peak.PeakID.ToString()))).ToArray();

    private static ChromatogramPeakFeature Peak(int id, double mz, double rt, double height = 5000, double halfWidth = 0.12) {
        static ChromXs Time(double value) => new(value, ChromXType.RT, ChromXUnit.Min);
        return new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
            ChromXsLeft = Time(rt - halfWidth), ChromXsTop = Time(rt), ChromXsRight = Time(rt + halfWidth), Mass = mz, PeakHeightTop = height,
        }) {
            PeakID = id,
            MasterPeakID = id,
            PeakCharacter = new IonFeatureCharacter { AdductType = AdductIon.GetAdductIon("[M+H]+") },
        };
    }

    private static ChromatogramPeakFeature Named(ChromatogramPeakFeature peak, string? name, string? key = null) {
        if (name is not null) {
            peak.Name = name;
            peak.InChIKey = key;
            peak.MatchResults.AddResult(new MsScanMatchResult { Name = name, Source = SourceType.MspDB, IsReferenceMatched = true, TotalScore = 1f });
        }
        return peak;
    }

    private sealed class ReferenceEvaluator : IMatchResultEvaluator<MsScanMatchResult>
    {
        public List<MsScanMatchResult> FilterByThreshold(IEnumerable<MsScanMatchResult> results) => results.ToList();
        public bool IsAnnotationSuggested(MsScanMatchResult result) => false;
        public bool IsReferenceMatched(MsScanMatchResult result) => result is { IsReferenceMatched: true };
        public List<MsScanMatchResult> SelectReferenceMatchResults(IEnumerable<MsScanMatchResult> results) => results.Where(IsReferenceMatched).ToList();
        public MsScanMatchResult SelectTopHit(IEnumerable<MsScanMatchResult> results) => results.First();
    }
}
