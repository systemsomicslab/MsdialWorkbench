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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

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
        // The m/z scatters by 3 ppm, as in the data of a TOF. That alone would allow 36 ppm, which are 0.0108 here.
        var files = MovedIon(6, mzDifference / Mz * 1e6, scatter: 3, rtDifference: rtDifference);
        Assert.AreEqual(rows, RowsOfTheMovedIon(Join(files, isOn: true)));
    }

    // Each case has one ion that moved and, instead of it, two ions at nearly the same time. The limit is twelve times the
    // scatter of the data. All m/z differences are in ppm and lie within half the MS1 tolerance.
    [DataTestMethod]
    [DataRow(6, 0.4, 3.0, 8.0, 300d, DisplayName = "An Orbitrap")]
    [DataRow(30, 0.4, 3.0, 8.0, 300d, DisplayName = "An Orbitrap, many files")]
    [DataRow(4, 0.4, 1.5, 8.0, 300d, DisplayName = "Four files")]
    [DataRow(3, 0.4, 1.5, 8.0, 300d, DisplayName = "Three files, one row with a single peak")]
    [DataRow(2, 0.4, 1.5, 8.0, 300d, DisplayName = "Two files, both rows with a single peak")]
    [DataRow(6, 0.0, 0.0, 0.5, 300d, DisplayName = "All values equal, no scatter")]
    [DataRow(6, 3.0, 15.0, 45.0, 100d, DisplayName = "A TOF")]
    [DataRow(6, 3.0, 31.0, 45.0, 100d, DisplayName = "A TOF, the ion saturated in the later files")]
    public void RowsJoinOnlyWhenTheirMassesAgreeAsWellAsThoseOfTheData(int files, double scatter, double oneIon, double twoIons, double mz) {
        Assert.AreEqual(1, RowsOfTheMovedIon(Join(MovedIon(files, oneIon, scatter, mz), isOn: true)), "one ion that moved");
        Assert.AreEqual(2, RowsOfTheMovedIon(Join(MovedIon(files, twoIons, scatter, mz), isOn: true)), "two ions");
    }

    [TestMethod]
    public void TheScatterIsThatOfTheDetectedPeaksOnly() {
        // Three of nine files have a peak of the ions that stay. The other six cells are filled gaps, 12 ppm off, and would
        // make the limit wide enough for the two ions. Four ions of every file are found in no other one: a single peak shows
        // no scatter, and to count it as none would refuse the one ion.
        static int Rows(double difference) {
            var files = Enumerable.Range(0, 9).Select(i => MovedIon(9, difference, scatter: 0.4)[i].Where((_, ion) => ion == 0 || i < 3)
                .Concat(Enumerable.Range(0, 4).Select(ion => Peak(1000 + 10 * i + ion, 800d + 10 * i + ion, 12.00))).ToArray()).ToArray();
            var spots = Join(files, isOn: false);
            foreach (var gap in spots.SelectMany(spot => spot.AlignedPeakProperties.Where(peak => peak.PeakID < 0).Select(peak => (Spot: spot, Peak: peak)))) {
                gap.Peak.PeakID = -2;
                gap.Peak.Mass = gap.Spot.MassCenter * (1 + (gap.Peak.FileID % 2 == 0 ? 12e-6 : -12e-6));
            }
            return RowsOfTheMovedIon(new DividedRowJoiner(Parameter(isOn: true), Files(files.Length), new ReferenceEvaluator()).Join(spots));
        }
        Assert.AreEqual(1, Rows(3), "one ion that moved");
        Assert.AreEqual(2, Rows(8), "two ions");
    }

    [DataTestMethod]
    [DataRow(0.4, 2d, 4d, DisplayName = "An Orbitrap: the scatter allows 4.8 ppm")]
    [DataRow(3.0, 6d, 10d, DisplayName = "A TOF: the scatter allows 36 ppm, half the MS1 tolerance 16.7")]
    public void TheMassesOfARowDoNotDriftFromPartToPart(double scatter, double near, double far) {
        // Three parts of two, five and two files, 0.11 min apart. The middle part sets the median of the row that it makes
        // with an outer one, so the other outer part is always about one step away from that median.
        int Rows(double step) => RowsOfTheMovedIon(Join(Enumerable.Range(0, 9).Select(i => {
            var part = i < 2 ? 0 : i < 7 ? 1 : 2;
            return MovedIon(9, 0, scatter)[i]
                .Select((peak, ion) => ion == 0 ? Peak(i, Mz * (1 + ((i % 3 - 1) * scatter + part * step) * 1e-6), 5.00 + 0.11 * part) : peak).ToArray();
        }).ToArray(), isOn: true));
        Assert.AreEqual(1, Rows(near), "the outer parts are within the limit");
        Assert.AreEqual(2, Rows(far), "each step is within the limit, the outer parts are not");
    }

    [TestMethod]
    public void APeakOfAnotherIonInARowDoesNotMoveItsMass() {
        // One of three peaks of each row is 9 mDa off, to the other side in the other row. The means are 6 mDa apart, the medians are equal.
        var files = MovedIon(6, 0, scatter: 0.4);
        files[1][0] = Peak(1, Mz - 0.009, 5.00);
        files[4][0] = Peak(4, Mz + 0.009, 5.11);
        Assert.AreEqual(1, RowsOfTheMovedIon(Join(files, isOn: true)));
    }

    [TestMethod]
    public void TheListOfJoinsNamesTheRowsAndTheEvidenceAndChangesNothing() {
        // Three parts of an ion of a sample group and the pools. The ion stays behind in the last file, so the second row has two peaks.
        var files = Enumerable.Range(0, 7).Select(i => new[] {
            Peak(10 + i, 200d * (1 + 0.5e-6 * (i % 3 - 1)), 3.00), Peak(i, Mz * (1 + 0.5e-6 * (i % 3 - 1)), i is 3 or 4 ? 5.11 : 5.00),
        }).ToArray();
        var classes = new[] { "a", "pool", "pool", "pool", "a", "b", "b" };
        var culture = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try {
            using var writer = new StringWriter();
            using var log = new DividedRowJoinLog(writer, TextWriter.Null);
            var joiner = new DividedRowJoiner(Parameter(isOn: true), Files(7, classes), new ReferenceEvaluator(), log);

            CollectionAssert.AreEqual(Rows(Join(files, isOn: true, classes)), Rows(joiner.Join(Join(files, isOn: false, classes))));

            var lines = writer.ToString().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('\t')).ToArray();
            Assert.AreEqual(2, lines.Length);
            Assert.AreEqual(lines[0].Length, lines[1].Length);
            var join = lines[0].Zip(lines[1], (name, value) => (name, value)).ToDictionary(pair => pair.name, pair => pair.value);
            CollectionAssert.AreEqual(new[] { "1", "1", "2", "5", "2", "0" },
                new[] { join["join"], join["kept_row"], join["given_row"], join["kept_files"], join["given_files"], join["shared_files"] });
            Assert.AreEqual("a/Sample:1+1;pool/Sample:2+1", join["classes"]);
            Assert.AreEqual("0:0 1:1 2:2 5:5 6:6", join["kept_peaks"]);
            Assert.AreEqual("3:3 4:4", join["given_peaks"]);
            double Number(string name) => double.Parse(join[name], CultureInfo.InvariantCulture);
            Assert.AreEqual(Mz, Number("kept_mz"), 1e-9);
            Assert.AreEqual(Mz * (1 - 0.25e-6), Number("given_mz"), 1e-9);
            Assert.AreEqual(0.25, Number("mz_difference_ppm"), 1e-4);
            Assert.AreEqual(0.5, Number("data_mz_distance_ppm"), 1e-4);
            Assert.AreEqual(6.0, Number("mz_limit_ppm"), 1e-3);
            Assert.AreEqual(0.11, Number("nearest_rt_distance"), 1e-9);
        }
        finally {
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }

    [TestMethod]
    public void AnAlignmentWritesTheListOfItsJoinsWhereTheEnvironmentVariableSays() {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
        var path = Path.Combine(folder.FullName, "joins.tsv");
        var files = Enumerable.Range(0, 6).Select(i => new[] { Peak(i, Mz, i < 3 ? 5.00 : 5.11) }).ToArray();
        Environment.SetEnvironmentVariable(DividedRowJoinLog.EnvironmentVariable, path);
        try {
            Join(files, isOn: false);
            Assert.IsFalse(File.Exists(path));
            Join(files, isOn: true);
            Join(files, isOn: true);
            var lines = File.ReadAllLines(path);
            Assert.AreEqual(2, lines.Length);
            Assert.AreEqual(DividedRowJoinLog.Header, lines[0]);
        }
        finally {
            Environment.SetEnvironmentVariable(DividedRowJoinLog.EnvironmentVariable, null);
            folder.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void TheListOfJoinsIsOffWithoutAFileAndNeverStopsTheAlignment() {
        using var warnings = new StringWriter();
        Assert.IsNull(DividedRowJoinLog.Open(null, warnings));
        Assert.IsNull(DividedRowJoinLog.Open(" ", warnings));
        Assert.AreEqual(string.Empty, warnings.ToString());
        Assert.IsNull(DividedRowJoinLog.Open(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "joins.tsv"), warnings));
        StringAssert.Contains(warnings.ToString(), "Warning");

        var closed = new StringWriter();
        closed.Dispose();
        using var log = new DividedRowJoinLog(closed, warnings);
        var files = Enumerable.Range(0, 6).Select(i => new[] { Peak(i, Mz, i < 3 ? 5.00 : 5.11) }).ToArray();
        Assert.AreEqual(1, new DividedRowJoiner(Parameter(isOn: true), Files(6), new ReferenceEvaluator(), log).Join(Join(files, isOn: false)).Count);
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
        var row = Join(MovedIonWithAGapInTheLastFile(last), isOn: true).Single();

        FillLastFile(row, last, place, isOn: true, isForceInsert);

        var filled = row.AlignedPeakProperties[last];
        Assert.AreEqual(place, filled.ChromXsTop.RT.Value, 0.006);
        Assert.IsTrue(filled.PeakHeightTop > 850d, $"height {filled.PeakHeightTop}");
    }

    [TestMethod]
    public void SwitchedOffAGapIsFilledWithinTheToleranceOnly() {
        // The same row and the same signal, 0.14 min from the center of the row. The tolerance is 0.1 min.
        const int last = 12;
        var row = Join(MovedIonWithAGapInTheLastFile(last), isOn: true).Single();

        FillLastFile(row, last, place: 5.00, isOn: false, isForceInsert: false);

        Assert.AreEqual(0d, row.AlignedPeakProperties[last].PeakHeightTop);
    }

    private static ChromatogramPeakFeature[][] MovedIonWithAGapInTheLastFile(int last) =>
        Enumerable.Range(0, last + 1).Select(i => i == last ? [] : new[] { Peak(i, Mz, i < 3 ? 5.00 : 5.19, halfWidth: 0.2) }).ToArray();

    private static void FillLastFile(AlignmentSpotProperty row, int last, double place, bool isOn, bool isForceInsert) {
        var spectra = Enumerable.Range(0, 400).Select(i => 4d + 0.005 * i).Select((time, i) => new RawSpectrum {
            Index = i, ScanNumber = i, ScanStartTime = time, MsLevel = 1, ScanPolarity = ScanPolarity.Positive,
            Spectrum = [new RawPeakElement { Mz = Mz, Intensity = Math.Round(900d * Math.Exp(-Math.Pow((time - place) / 0.05, 2) / 2d)) }],
        }).ToArray();
        var parameter = new MsdialLcmsParameter { AlignmentBaseParam = Parameter(isOn) };
        parameter.IsForceInsertForGapFilling = isForceInsert;

        new LcmsGapFiller(parameter).GapFill(new Ms1Spectra(spectra, IonMode.Positive, AcquisitionType.DDA), row, last);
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

    /// <summary>
    /// Files with one ion that moves after the first half of them, and its m/z with it by <paramref name="difference"/> ppm,
    /// and three ions that stay. The m/z of all ions scatters by <paramref name="scatter"/> ppm in turn: below, none, above.
    /// </summary>
    private static ChromatogramPeakFeature[][] MovedIon(int files, double difference, double scatter, double mz = Mz, double rtDifference = 0.11) =>
        Enumerable.Range(0, files).Select(i => {
            var error = 1 + (i % 3 - 1) * scatter * 1e-6;
            var isLater = i >= files / 2;
            return new[] {
                Peak(i, mz * error * (isLater ? 1 + difference * 1e-6 : 1), isLater ? 5.00 + rtDifference : 5.00),
                Peak(100 + i, 200d * error, 3.00), Peak(200 + i, 450d * error, 7.00), Peak(300 + i, 700d * error, 9.00),
            };
        }).ToArray();

    // The other ions are at 3, 7 and 9 min.
    private static int RowsOfTheMovedIon(List<AlignmentSpotProperty> spots) =>
        spots.Count(spot => spot.AlignedPeakProperties.Any(peak => peak.PeakID >= 0 && peak.ChromXsTop.RT.Value is > 4 and < 6));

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
