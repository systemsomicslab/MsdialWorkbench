using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Property.Tests;
using CompMs.Common.FormulaGenerator.Function;
using CompMs.Common.FormulaGenerator.Parser;
using CompMs.Common.MessagePack;
using CompMs.Common.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.Common.Algorithm.IsotopeCalc.Tests;

/// <summary>The formulas are invented. The expected values are convolutions of the IUPAC isotope abundances, made outside MS-DIAL.</summary>
[TestClass]
public class LibraryIsotopicPeaksTests
{
    [DataTestMethod]
    [DataRow("C30", 32.45, 5.09, DisplayName = "carbon only")]
    [DataRow("C10H16N2O3S", 12.63, 5.83, DisplayName = "sulfur")]
    [DataRow("C9H10ClNO2", 10.29, 32.88, DisplayName = "chlorine")]
    [DataRow("C9H10BrNO2", 10.29, 98.16, DisplayName = "bromine")]
    [DataRow("C10H8Cl2N2O", 11.68, 64.82, DisplayName = "two chlorines")]
    [DataRow("C60H102O6", 66.30, 22.86, DisplayName = "many carbons")]
    [DataRow("C6H12O6_2TMS", 23.69, 10.42, DisplayName = "trimethylsilyl groups")]
    [DataRow("P", 0, 0, DisplayName = "an element without other isotopes")]
    public void ListHoldsTheSummedIntensities(string formula, double m1, double m2) {
        AssertList(LibraryIsotopicPeaks.Create(Read(formula), null), m1, m2);
    }

    [DataTestMethod]
    [DataRow("C9H10ClNO2", "[M+Cl]-", 10.29, 64.88, DisplayName = "[M+Cl]-")]
    [DataRow("C9H10ClNO2", "[M+K]+", 10.30, 40.10, DisplayName = "[M+K]+")]
    [DataRow("C9H10ClNO2", "[M+CH3COO]-", 12.58, 33.54, DisplayName = "[M+CH3COO]-")]
    [DataRow("C9H10ClNO2", "[M+H-H2O]+", 10.24, 32.67, DisplayName = "[M+H-H2O]+")]
    [DataRow("C9H10ClNO2", "[2M+H]+", 20.59, 66.83, DisplayName = "[2M+H]+")]
    [DataRow("C9H10ClNO2", "[M+Na]+", 10.29, 32.88, DisplayName = "[M+Na]+")]
    [DataRow("C9H10ClNO2", "", 10.29, 32.88, DisplayName = "no adduct")]
    public void AtomsOfTheAdductAreCounted(string formula, string adduct, double m1, double m2) {
        AssertList(LibraryIsotopicPeaks.Create(Read(formula), AdductIon.GetAdductIon(adduct)), m1, m2);
    }

    [TestMethod]
    public void LabelledAtomsAddNothing() {
        var labelled = Read("C10H12[2H]7NO3");

        Assert.AreEqual(7, labelled.H2num);
        AssertList(LibraryIsotopicPeaks.Create(labelled, null), Read("C10H12NO3"));
    }

    [DataTestMethod]
    [DataRow("PRECURSORTYPE: [M+Cl]-\nFORMULA: C9H10ClNO2\n", DisplayName = "adduct first")]
    [DataRow("FORMULA: C9H10ClNO2\nPRECURSORTYPE: [M+Cl]-\n", DisplayName = "formula first")]
    public void MspReaderMakesTheListOfTheIon(string fields) {
        // The second record takes its formula from the memo of the reader.
        var records = ReadMsp($"NAME: a\n{fields}Num Peaks: 1\n100 10\n\nNAME: b\n{fields}Num Peaks: 1\n100 10\n\n");

        Assert.AreEqual(2, records.Count);
        AssertList(records[0].IsotopicPeaks, 10.29, 64.88);
        AssertList(records[1].IsotopicPeaks, 10.29, 64.88);
    }

    [TestMethod]
    public void MspReaderKeepsTheMs1PeaksOfTheFile() {
        var record = ReadMsp("NAME: a\nFORMULA: C9H10ClNO2\nMSTYPE: MS1\nNum Peaks: 2\n200 90\n201 7\nPRECURSORTYPE: [M+H]+\nNum Peaks: 1\n100 10\n\n").Single();

        CollectionAssert.AreEqual(new[] { 90d, 7d }, record.IsotopicPeaks.Select(p => p.AbsoluteAbundance).ToArray());
    }

    [TestMethod]
    public void TextReaderMakesTheListOfTheIon() {
        using var reader = new StringReader("Name\tMZ\tRT\tAdduct\tInChIKey\tFormula\na\t234.0094\t1\t[M+Cl]-\t\tC9H10ClNO2\n");

        AssertList(TextLibraryParser.TextLibraryReader(reader, out _).Single().IsotopicPeaks, 10.29, 64.88);
    }

    [TestMethod]
    public void ListDoesNotDependOnTheAdductsOfAFileReadBefore() {
        AdductIonTests.ReadStoredAdduct("[M+Cl]-", 0, 0);

        AssertList(LibraryIsotopicPeaks.Create(Read("C9H10ClNO2"), AdductIon.GetAdductIon("[M+Cl]-")), 10.29, 64.88);
    }

    [TestMethod]
    public void ListsStoredByAnEarlierVersionAreCorrectedWhenTheFileIsRead() {
        var path = Path.GetTempFileName();
        try {
            MoleculeMsRefMethods.SaveMspToFile(new List<MoleculeMsReference> { Stored("C10H16N2O3S", "[M+H]+"), Stored("C9H10ClNO2", "[M+H]+"), }, path);
            var stored = MoleculeMsRefMethods.LoadMspFromFile(path);
            Assert.AreEqual(.79, stored[0].IsotopicPeaks[2].RelativeAbundance, .01, "33S, as an earlier version stored it");
            Assert.AreEqual(2, stored[1].IsotopicPeaks.Count, "no 37Cl, as an earlier version stored it");

            var read = MspFileParser.ReadSerializedMspObject(path);

            AssertList(read[0].IsotopicPeaks, 12.65, 5.83);
            AssertList(read[1].IsotopicPeaks, 10.30, 32.88);
        }
        finally {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void StoredListsOfEqualIonsAreOneObject() {
        var references = new[] { Stored("C10H16N2O3S", "[M+H]+"), Stored("C10H16N2O3S", "[M+H]+"), Stored("C10H16N2O3S", "[M+Cl]-"), };

        LibraryIsotopicPeaks.CorrectStored(references);

        Assert.AreSame(references[0].IsotopicPeaks, references[1].IsotopicPeaks);
        Assert.AreNotSame(references[0].IsotopicPeaks, references[2].IsotopicPeaks);
    }

    [TestMethod]
    public void CorrectingTwiceChangesNothing() {
        var reference = Stored("C9H10ClNO2", "[M+Cl]-");
        LibraryIsotopicPeaks.CorrectStored(new[] { reference });
        var first = reference.IsotopicPeaks.Select(p => p.RelativeAbundance).ToArray();

        LibraryIsotopicPeaks.CorrectStored(new[] { reference });

        CollectionAssert.AreEqual(first, reference.IsotopicPeaks.Select(p => p.RelativeAbundance).ToArray());
    }

    [TestMethod]
    public void AbundancesMissingFromAStoredFormulaAreCalculated() {
        var reference = Stored("C9H10ClNO2", string.Empty);
        reference.Formula.M1IsotopicAbundance = 0;
        reference.Formula.M2IsotopicAbundance = 0;

        LibraryIsotopicPeaks.CorrectStored(new[] { reference });

        AssertList(reference.IsotopicPeaks, 10.29, 32.88);
    }

    [TestMethod]
    public void ListsThatWereNotCalculatedStayAsTheyAre() {
        var measured = new List<IsotopicPeak> { new() { Mass = 200, AbsoluteAbundance = 90, }, new() { Mass = 201, AbsoluteAbundance = 7, }, };
        var empty = new List<IsotopicPeak>();
        var withoutFormula = new List<IsotopicPeak> { new() { RelativeAbundance = 100, }, };
        var references = new[] {
            new MoleculeMsReference { Formula = Read("C9H10ClNO2"), IsotopicPeaks = measured, },
            new MoleculeMsReference { Formula = Read("C9H10ClNO2"), IsotopicPeaks = empty, },
            new MoleculeMsReference { Formula = Read("C9H10ClNO2"), IsotopicPeaks = null, },
            new MoleculeMsReference { Formula = null, IsotopicPeaks = withoutFormula, },
            null,
        };

        LibraryIsotopicPeaks.CorrectStored(references);
        LibraryIsotopicPeaks.CorrectStored(null);

        Assert.AreSame(measured, references[0].IsotopicPeaks);
        Assert.AreEqual(2, measured.Count);
        Assert.AreSame(empty, references[1].IsotopicPeaks);
        Assert.IsNull(references[2].IsotopicPeaks);
        Assert.AreSame(withoutFormula, references[3].IsotopicPeaks);
    }

    private static void AssertList(List<IsotopicPeak> peaks, double m1, double m2) {
        Assert.AreEqual(3, peaks.Count);
        Assert.AreEqual(100, peaks[0].RelativeAbundance);
        Assert.AreEqual(m1, peaks[1].RelativeAbundance, .05, "M+1");
        Assert.AreEqual(m2, peaks[2].RelativeAbundance, .05, "M+2");
        Assert.AreEqual(0, peaks[0].MassDifferenceFromMonoisotopicIon);
        Assert.AreEqual(1.003, peaks[1].MassDifferenceFromMonoisotopicIon, .01);
        Assert.AreEqual(2.006, peaks[2].MassDifferenceFromMonoisotopicIon, .01);
    }

    private static void AssertList(List<IsotopicPeak> peaks, Formula formula) {
        AssertList(peaks, 100 * formula.M1IsotopicAbundance, 100 * formula.M2IsotopicAbundance);
    }

    private static Formula Read(string text) {
        var formula = FormulaStringParcer.OrganicElementsReader(text);
        formula.M1IsotopicAbundance = SevenGoldenRulesCheck.GetM1IsotopicAbundance(formula);
        formula.M2IsotopicAbundance = SevenGoldenRulesCheck.GetM2IsotopicAbundance(formula);
        return formula;
    }

    /// <summary>A record with the list that the readers made before: single isotopes no farther than 1 Da from the last one.</summary>
    private static MoleculeMsReference Stored(string formula, string adduct) {
        return new MoleculeMsReference {
            Name = formula, Formula = Read(formula), AdductType = AdductIon.GetAdductIon(adduct),
            IsotopicPeaks = IsotopeCalculator.GetAccurateIsotopeProperty(formula, 2, IupacResourceParser.GetIUPACDatabase()).IsotopeProfile,
        };
    }

    private static List<MoleculeMsReference> ReadMsp(string text) {
        var path = Path.GetTempFileName();
        try {
            File.WriteAllText(path, text);
            return MspFileParser.MspFileReader(path);
        }
        finally {
            File.Delete(path);
        }
    }
}
