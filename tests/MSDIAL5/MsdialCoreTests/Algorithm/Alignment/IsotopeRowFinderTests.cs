using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Parser;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Alignment.Tests;

[TestClass]
public class IsotopeRowFinderTests
{
    private const double MonoisotopicMz = 874.79; // A triacylglycerol with 52 carbons has an M + 2 of about 0.24 times M.
    private const double M2 = 2 * 1.003354838;
    private const double TwoHydrogens = 2.01565;
    private const double Time = 5.26;

    [TestMethod]
    public void ARowOfIsotopesThatOneFileNamesIsFound() {
        // The small ion of file 0 (the blank) lies in the row of the M + 2 of the other files.
        var ion = Row(File(0, 1, MonoisotopicMz, 1e4), File(1, 1, MonoisotopicMz, 4e8), File(2, 1, MonoisotopicMz, 3e8), File(3, 1, MonoisotopicMz, 3e8));
        var isotopes = Row(File(0, 2, MonoisotopicMz + TwoHydrogens, 1e6), Isotope(1, 2, 8e7), Isotope(2, 2, 9e7), Isotope(3, 2, 7e7));

        var found = Find(ion, isotopes);

        Assert.AreEqual(1, found.Count);
        Assert.AreSame(isotopes.AlignedPeakProperties[2], found[isotopes], "the highest isotope stands for the row");
    }

    [TestMethod]
    public void AnIonThatIsAnIsotopeInHalfOfTheFilesStays() {
        var ion = Row(File(0, 1, MonoisotopicMz, 4e8), File(1, 1, MonoisotopicMz, 4e8), File(2, 1, MonoisotopicMz, 4e8), File(3, 1, MonoisotopicMz, 4e8));
        var other = Row(File(0, 2, MonoisotopicMz + M2, 5e7), File(1, 2, MonoisotopicMz + M2, 5e7), Isotope(2, 2, 8e7), Isotope(3, 2, 8e7));

        Assert.AreEqual(0, Find(ion, other).Count);
    }

    [TestMethod]
    public void AnIonThatIsHigherThanTheIsotopesStays() {
        // The row holds the isotopes of three files, but what a user reads in it is the ion of file 0.
        var ion = Row(File(1, 1, MonoisotopicMz, 4e8), File(2, 1, MonoisotopicMz, 4e8), File(3, 1, MonoisotopicMz, 4e8));
        var other = Row(File(0, 2, MonoisotopicMz + M2, 1e9), Isotope(1, 2, 8e7), Isotope(2, 2, 8e7), Isotope(3, 2, 8e7));

        Assert.AreEqual(0, Find(ion, other).Count);
    }

    [DataTestMethod]
    [DataRow(M2, 8e7, true, DisplayName = "an isotope")]
    [DataRow(TwoHydrogens, 8e7, false, DisplayName = "an ion with two hydrogens more, within the m/z tolerance")]
    [DataRow(M2 + 0.004, 8e7, true, DisplayName = "nearer to the isotope than to the ion with two hydrogens more")]
    [DataRow(M2 + 0.005, 8e7, false, DisplayName = "nearer to the ion with two hydrogens more")]
    [DataRow(M2 - 0.005, 8e7, false, DisplayName = "too far below the isotope")]
    [DataRow(M2, 1.35e8, true, DisplayName = "less than 1.5 times as high as expected")]
    [DataRow(M2, 1.55e8, false, DisplayName = "more than 1.5 times as high as expected")]
    [DataRow(M2, 8e7, true, 0.02, DisplayName = "about the time of M")]
    [DataRow(M2, 8e7, false, 0.05, DisplayName = "another time than M, later")]
    [DataRow(M2, 8e7, false, -0.05, DisplayName = "another time than M, earlier")]
    public void TheLabelsAloneDoNotRemoveARow(double distance, double height, bool expected, double later = 0d) {
        var ion = Row(File(0, 1, MonoisotopicMz, 4e8), File(1, 1, MonoisotopicMz, 4e8), File(2, 1, MonoisotopicMz, 4e8));
        var labelled = Row(File(0, 2, MonoisotopicMz + distance, 1e6), Isotope(1, 2, height, distance), Isotope(2, 2, height, distance));
        foreach (var peak in labelled.AlignedPeakProperties) {
            peak.ChromXsTop = new ChromXs(Time + later);
        }

        Assert.AreEqual(expected ? 1 : 0, Find(ion, labelled).Count);
    }

    [TestMethod]
    public void ASmallerToleranceOfTheMethodIsKept() {
        var ion = Row(File(0, 1, MonoisotopicMz, 4e8), File(1, 1, MonoisotopicMz, 4e8), File(2, 1, MonoisotopicMz, 4e8));
        var isotopes = Row(File(0, 2, MonoisotopicMz + M2, 1e6), Isotope(1, 2, 8e7, M2 + 0.003), Isotope(2, 2, 8e7, M2 + 0.003));

        Assert.AreEqual(1, Finder(ion, isotopes).Find([ion, isotopes], Evaluator).Count);
        Assert.AreEqual(0, Finder(0.002, ion, isotopes).Find([ion, isotopes], Evaluator).Count);
    }

    [TestMethod]
    public void TheIsotopesOfADoublyChargedIonAreFound() {
        const double half = 1.003354838 / 2;
        var ion = Row(File(0, 1, 437.4, 4e8), File(1, 1, 437.4, 4e8), File(2, 1, 437.4, 4e8));
        var isotopes = Row(File(0, 2, 437.4 + half, 1e6), Isotope(1, 2, 2e8, half, number: 1, charge: 2, parentMz: 437.4), Isotope(2, 2, 2e8, half, number: 1, charge: 2, parentMz: 437.4));

        CollectionAssert.AreEqual(new[] { isotopes }, Find(ion, isotopes).Keys.ToArray());
    }

    [TestMethod]
    public void IsotopesOfDifferentRowsAreNotCountedTogether() {
        var first = Row(File(1, 1, MonoisotopicMz, 4e8));
        var second = Row(File(0, 1, MonoisotopicMz, 5e6), File(2, 1, MonoisotopicMz, 4e8));
        var row = Row(File(0, 2, MonoisotopicMz + M2, 1e6), Isotope(1, 2, 8e7), Isotope(2, 2, 8e7));

        Assert.AreEqual(0, Find(first, second, row).Count);
    }

    [TestMethod]
    public void ARowStaysWithoutTheRowOfItsMonoisotopicIon() {
        var ion = Row(File(0, 1, MonoisotopicMz, 4e8), File(1, 1, MonoisotopicMz, 4e8), File(2, 1, MonoisotopicMz, 4e8));
        var isotopes = Row(File(0, 2, MonoisotopicMz + M2, 1e6), Isotope(1, 2, 8e7), Isotope(2, 2, 8e7));
        var finder = Finder(ion, isotopes);

        Assert.AreEqual(1, finder.Find([ion, isotopes], Evaluator).Count);
        Assert.AreEqual(0, finder.Find([isotopes], Evaluator).Count, "a filter took the row of the ion");

        ion.PeakCharacter.IsotopeWeightNumber = 1;
        Assert.AreEqual(0, finder.Find([ion, isotopes], Evaluator).Count, "the row of the ion leaves the alignment as an isotope");
    }

    [TestMethod]
    public void ARowOfWhichTheIonIsAnIsotopeItselfStays() {
        // Row b holds isotopes of row a, and row c holds isotopes of row b. b goes, so c must not go with it.
        var a = Row(File(0, 1, 500, 1e9), File(1, 1, 500, 1e9), File(2, 1, 500, 1e9));
        var b = Row(File(0, 2, 500 + M2, 4e7), Isotope(1, 2, 5e7, parentMz: 500), Isotope(2, 2, 5e7, parentMz: 500));
        var c = Row(File(0, 3, 500 + 2 * M2, 1e6, 2, 2), File(1, 3, 500 + 2 * M2, 1e5, 2, 2), File(2, 3, 500 + 2 * M2, 1e3));

        CollectionAssert.AreEqual(new[] { b }, Find(a, b, c).Keys.ToArray());
        CollectionAssert.AreEqual(new[] { c }, Find(b, c).Keys.ToArray(), "c alone is a row of isotopes");
    }

    [TestMethod]
    public void ARowThatAPersonNamedStays() {
        var ion = Row(File(0, 1, MonoisotopicMz, 4e8), File(1, 1, MonoisotopicMz, 4e8), File(2, 1, MonoisotopicMz, 4e8));
        var isotopes = Row(File(0, 2, MonoisotopicMz + M2, 1e6), Isotope(1, 2, 8e7), Isotope(2, 2, 8e7));
        isotopes.MatchResults.AddResult(new MsScanMatchResult { Name = "TG 52:1", Source = SourceType.MspDB, IsReferenceMatched = true });
        Assert.AreEqual(1, Find(ion, isotopes).Count, "a name from a library does not keep the row");

        isotopes.MatchResults.AddResult(new MsScanMatchResult { Name = "TG 52:1", Source = SourceType.Manual | SourceType.MspDB });
        Assert.AreEqual(0, Find(ion, isotopes).Count);
    }

    [TestMethod]
    public void ARowThatIsRemovedAnywayIsNotReported() {
        var ion = Row(File(0, 1, MonoisotopicMz, 4e8), File(1, 1, MonoisotopicMz, 4e8));
        var isotopes = Row(Isotope(0, 2, 8e7), Isotope(1, 2, 8e7));
        isotopes.PeakCharacter.IsotopeWeightNumber = 2;

        Assert.AreEqual(0, Find(ion, isotopes).Count);
    }

    private static readonly IMatchResultEvaluator<MsScanMatchResult> Evaluator = new MsScanMatchResultEvaluator(null);

    private static IReadOnlyDictionary<AlignmentSpotProperty, AlignmentChromPeakFeature> Find(params AlignmentSpotProperty[] rows) => Finder(rows).Find(rows, Evaluator);

    private static IsotopeRowFinder Finder(params AlignmentSpotProperty[] rows) => Finder(0.01, rows);

    private static IsotopeRowFinder Finder(double mzTolerance, params AlignmentSpotProperty[] rows) {
        var finder = new IsotopeRowFinder(mzTolerance, IupacResourceParser.GetIUPACDatabase());
        foreach (var file in rows.SelectMany(row => row.AlignedPeakProperties.Select(peak => (row, peak))).GroupBy(pair => pair.peak.FileID)) {
            finder.AddFile(file.ToList());
        }
        return finder;
    }

    private static AlignmentSpotProperty Row(params AlignmentChromPeakFeature[] peaks) => new() {
        AlignedPeakProperties = peaks.ToList(),
        PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = 0 },
    };

    /// <summary>The M + n of peak 1 of the same file.</summary>
    private static AlignmentChromPeakFeature Isotope(int file, int peakId, double height, double distance = M2, int number = 2, int charge = 1, double parentMz = MonoisotopicMz) =>
        File(file, peakId, parentMz + distance, height, number, 1, charge);

    private static AlignmentChromPeakFeature File(int file, int peakId, double mz, double height, int number = 0, int? parentId = null, int charge = 1) => new() {
        FileID = file, PeakID = peakId, Mass = mz, PeakHeightTop = height, ChromXsTop = new ChromXs(Time),
        PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = number, IsotopeParentPeakID = parentId ?? peakId, Charge = charge },
    };
}
