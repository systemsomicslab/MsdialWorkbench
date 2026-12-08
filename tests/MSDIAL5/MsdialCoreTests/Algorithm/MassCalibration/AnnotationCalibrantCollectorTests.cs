using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.Function;
using CompMs.Common.FormulaGenerator.Parser;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.MassCalibration.Tests;

[TestClass]
public class AnnotationCalibrantCollectorTests
{
    private const double Ms1Shift = 40d;
    private const double Ms2Shift = -25d;

    // Caffeine, [M+H]+, with three fragments whose m/z are taken as computed.
    private static MoleculeMsReference Caffeine(string name = "Caffeine", int id = 1, string inChIKey = "RYYVLZVUVIJVGH-UHFFFAOYSA-N") {
        var formula = FormulaStringParcer.OrganicElementsReader("C8H10N4O2");
        var adduct = AdductIon.GetAdductIon("[M+H]+");
        return new MoleculeMsReference
        {
            ScanID = id,
            Name = name,
            InChIKey = inChIKey,
            Formula = formula,
            AdductType = adduct,
            PrecursorMz = adduct.ConvertToMz(formula.Mass),
            Spectrum = new List<SpectrumPeak>
            {
                new SpectrumPeak(110.07127, 20d),
                new SpectrumPeak(138.06619, 100d),
                new SpectrumPeak(adduct.ConvertToMz(formula.Mass), 40d),
            },
        };
    }

    // PE 16:0_18:2, [M-H]-, with its two fatty acid anions and its lyso fragment, as an LBM generates it.
    private static MoleculeMsReference GeneratedLipid() {
        var formula = FormulaStringParcer.OrganicElementsReader("C39H74NO8P");
        var adduct = AdductIon.GetAdductIon("[M-H]-");
        return new MoleculeMsReference
        {
            ScanID = 11,
            Name = "PE 16:0_18:2",
            CompoundClass = "PE",
            IonMode = IonMode.Negative,
            Formula = formula,
            AdductType = adduct,
            PrecursorMz = adduct.ConvertToMz(formula.Mass),
            Spectrum = new List<SpectrumPeak>
            {
                new SpectrumPeak(255.23295, 100d),
                new SpectrumPeak(279.23295, 80d),
                new SpectrumPeak(452.27826, 30d),
            },
        };
    }

    private static MoleculeMsReference WithoutFormula(string name, double precursorMz, int id) {
        return new MoleculeMsReference
        {
            ScanID = id,
            Name = name,
            InChIKey = "AAAAAAAAAAAAAA-UHFFFAOYSA-N",
            PrecursorMz = precursorMz,
            Spectrum = new List<SpectrumPeak> { new SpectrumPeak(0.5d * precursorMz, 100d) },
        };
    }

    private static ChromatogramPeakFeature Feature(int peakId, double mz, int isotopeWeightNumber = 0) {
        var feature = new ChromatogramPeakFeature { MasterPeakID = peakId, PeakID = peakId };
        feature.PeakFeature.Mass = mz;
        feature.PeakFeature.PeakHeightTop = 2e5;
        feature.PeakFeature.ChromXsTop = new ChromXs(3.2d);
        feature.PeakCharacter.IsotopeWeightNumber = isotopeWeightNumber;
        return feature;
    }

    // The deconvoluted spectrum of a caffeine whose product ions read Ms2Shift off, with a weaker unrelated ion
    // beside one of them.
    private static MSDecResult CaffeineSpectrum(MoleculeMsReference caffeine) {
        var shift = 1d + Ms2Shift * 1e-6;
        var result = new MSDecResult();
        result.Spectrum.Add(new SpectrumPeak(110.07127 * shift, 3000d));
        result.Spectrum.Add(new SpectrumPeak(138.06619 * shift, 15000d));
        result.Spectrum.Add(new SpectrumPeak(138.06619 * (1d + 60e-6), 400d));
        result.Spectrum.Add(new SpectrumPeak(caffeine.PrecursorMz * shift, 6000d));
        return result;
    }

    private static MsScanMatchResult Match(MoleculeMsReference reference, double dotProduct, bool spectrumMatch = true) {
        var squared = (float)(dotProduct * dotProduct);
        return new MsScanMatchResult
        {
            Name = reference.Name,
            LibraryID = reference.ScanID,
            InChIKey = reference.InChIKey,
            SquaredWeightedDotProduct = squared,
            SquaredSimpleDotProduct = squared,
            SquaredReverseDotProduct = squared,
            MatchedPeaksPercentage = (float)dotProduct,
            AcurateMassSimilarity = 0.1f,
            IsSpectrumMatch = spectrumMatch,
        };
    }

    // A library whose records are its candidates.
    private static CalibrationLibrary Library(string id, DataBaseSource source, params (MoleculeMsReference Reference, MsScanMatchResult Result)[] candidates) {
        return LibraryOf(id, source, candidates.Select(candidate => candidate.Reference).ToList(), candidates);
    }

    // A library of the given records, of which the features match the candidates; without records when they are null.
    private static CalibrationLibrary LibraryOf(string id, DataBaseSource source, IReadOnlyList<MoleculeMsReference>? records, params (MoleculeMsReference Reference, MsScanMatchResult Result)[] candidates) {
        return new CalibrationLibrary(new FakeAnnotator(id, candidates), new MsRefSearchParameterBase(), TargetOmics.Metabolomics, source, records);
    }

    [TestMethod]
    public void TheReferenceIsChosenByItsSpectrumNotByTheNearestPrecursorMz() {
        var caffeine = Caffeine();
        var observed = caffeine.PrecursorMz * (1d + Ms1Shift * 1e-6);
        // Another compound right at the observed m/z, whose spectrum matches less well: the total score would have
        // taken it for its precursor m/z, and read the error as zero.
        var nearer = WithoutFormula("Nearer", observed, 2);
        var collector = new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (caffeine, Match(caffeine, 0.9)), (nearer, Match(nearer, 0.6))) });

        var calibrants = collector.Collect(new[] { Feature(7, observed) }, new[] { CaffeineSpectrum(caffeine) });

        var ms1 = calibrants.Single(c => c.MsLevel == 1);
        Assert.AreEqual("Caffeine", ms1.ReferenceName);
        Assert.AreEqual(Ms1Shift, ms1.ErrorPpm, 1e-6);
        Assert.AreEqual(AnnotationCalibrant.FromFormula, ms1.ReferenceMzSource);
        Assert.AreEqual(7, ms1.PeakId);
        Assert.AreEqual(3.2d, ms1.RetentionTime, 1e-9);
        Assert.AreEqual(2e5, ms1.ObservedIntensity);
        Assert.IsTrue(calibrants.Where(c => c.MsLevel == 2).All(c => c.ReferenceName == "Caffeine" && c.ReferenceMzSource == AnnotationCalibrant.FromFragmentFormula),
            "an acquired library's product ions are measured against their subformulas");
    }

    [TestMethod]
    public void AnAcquiredMatchsFragmentsAreMeasuredAgainstTheirSubformulasNotAgainstTheirLibraryMz() {
        const double H = 1.00782503207, C = 12d, N = 14.0030740048, O = 15.99491461956, Electron = 0.00054857990946;
        var caffeine = Caffeine();
        var exact = new[] { 5 * C + 8 * H + 3 * N - Electron, 6 * C + 8 * H + 3 * N + O - Electron, caffeine.PrecursorMz };
        // The record was measured on another instrument, 2 ppm high; one of its peaks is a 13C isotope of the strongest,
        // and one is explained by no subformula of C8H11N4O2+.
        caffeine.Spectrum = new List<SpectrumPeak>
        {
            new SpectrumPeak(exact[0] * (1d + 2e-6), 20d),
            new SpectrumPeak(exact[1] * (1d + 2e-6), 100d),
            new SpectrumPeak(exact[1] + 1.0033548378d, 8d),
            new SpectrumPeak(150.5d, 10d),
            new SpectrumPeak(exact[2] * (1d + 2e-6), 40d),
        };
        var spectrum = new MSDecResult();
        foreach (var peak in caffeine.Spectrum) {
            spectrum.Spectrum.Add(new SpectrumPeak(peak.Mass * (1d + (Ms2Shift - 2d) * 1e-6), 100d * peak.Intensity));
        }
        var observed = caffeine.PrecursorMz * (1d + Ms1Shift * 1e-6);
        var collector = new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (caffeine, Match(caffeine, 0.9))) });

        var ms2 = collector.Collect(new[] { Feature(1, observed) }, new[] { spectrum }).Where(c => c.MsLevel == 2).OrderBy(c => c.ReferenceMz).ToList();

        Assert.AreEqual(3, ms2.Count, "the isotope and the unexplained peak are left out");
        for (var i = 0; i < exact.Length; i++) {
            Assert.AreEqual(exact[i], ms2[i].ReferenceMz, 1e-6);
            Assert.AreEqual(Ms2Shift, ms2[i].ErrorPpm, 0.01);
        }
        Assert.IsTrue(ms2.All(c => c.ReferenceMzSource == AnnotationCalibrant.FromFragmentFormula && c.DataBaseSource == DataBaseSource.Msp));
        CollectionAssert.AreEqual(new[] { false, false, true }, ms2.Select(c => c.IsPrecursorIon).ToArray());
    }

    [TestMethod]
    public void AnAcquiredRecordWithoutAFormulaGivesNoProductIons() {
        var record = WithoutFormula("No formula", 250d, 4);
        var spectrum = new MSDecResult();
        spectrum.Spectrum.Add(new SpectrumPeak(125d * (1d + Ms2Shift * 1e-6), 1e4));
        var collector = new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (record, Match(record, 0.9))) });

        var calibrants = collector.Collect(new[] { Feature(1, 250d) }, new[] { spectrum });

        Assert.AreEqual(1, calibrants.Count(c => c.MsLevel == 1));
        Assert.AreEqual(0, calibrants.Count(c => c.MsLevel == 2));
    }

    [TestMethod]
    public void ACandidateWhoseSpectrumDoesNotMatchIsNotTaken() {
        var caffeine = Caffeine();
        var observed = caffeine.PrecursorMz * (1d + Ms1Shift * 1e-6);
        var collector = new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (caffeine, Match(caffeine, 0.95, spectrumMatch: false))) });

        Assert.AreEqual(0, collector.Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(caffeine) }).Count);
    }

    [TestMethod]
    public void ProductIonsAreMeasuredAgainstAnInSilicoLibrary() {
        var caffeine = Caffeine();
        var observed = caffeine.PrecursorMz * (1d + Ms1Shift * 1e-6);
        var collector = new AnnotationCalibrantCollector(new[] { Library("insilico", DataBaseSource.PredictedMsp, (caffeine, Match(caffeine, 0.9))) });

        var calibrants = collector.Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(caffeine) });

        var ms2 = calibrants.Where(c => c.MsLevel == 2).OrderBy(c => c.ReferenceMz).ToList();
        Assert.AreEqual(3, ms2.Count);
        Assert.IsTrue(ms2.All(c => Math.Abs(c.ErrorPpm - Ms2Shift) < 1e-6), "the strongest ion in each window, not the weaker one beside it");
        CollectionAssert.AreEqual(new[] { false, false, true }, ms2.Select(c => c.IsPrecursorIon).ToArray());
        Assert.IsTrue(ms2.All(c => c.ReferenceMzSource == AnnotationCalibrant.FromLibraryFragment && c.DataBaseSource == DataBaseSource.PredictedMsp && c.PrecursorMz == observed));
        Assert.AreEqual(15000d, ms2[1].ObservedIntensity);
        Assert.AreEqual(Ms1Shift, calibrants.Single(c => c.MsLevel == 1).ErrorPpm, 1e-6);
    }

    [TestMethod]
    public void OfAnLbmTheGeneratedLipidsGiveTheirComputedFragmentsAndTheAcquiredRecordsTheirSubformulas() {
        var lipid = GeneratedLipid();
        var lipidMz = lipid.PrecursorMz * (1d + Ms1Shift * 1e-6);
        var lipidSpectrum = new MSDecResult();
        foreach (var fragment in lipid.Spectrum) {
            lipidSpectrum.Spectrum.Add(new SpectrumPeak(fragment.Mass * (1d + Ms2Shift * 1e-6), 100d * fragment.Intensity));
        }
        // An acquired spectrum that an LBM converted from an MSP carries: its fragment m/z were measured.
        var caffeine = Caffeine();
        var caffeineMz = caffeine.PrecursorMz * (1d + Ms1Shift * 1e-6);
        var collector = new AnnotationCalibrantCollector(new[] { Library("lbm", DataBaseSource.Lbm, (lipid, Match(lipid, 0.9)), (caffeine, Match(caffeine, 0.9))) });

        var calibrants = collector.Collect(new[] { Feature(1, lipidMz), Feature(2, caffeineMz) }, new[] { lipidSpectrum, CaffeineSpectrum(caffeine) });

        Assert.IsTrue(CalibrationLibraryIsGeneratedLipid(lipid));
        Assert.IsFalse(CalibrationLibraryIsGeneratedLipid(caffeine));
        Assert.AreEqual(2, calibrants.Count(c => c.MsLevel == 1), "both precursors are measured");
        var ms2 = calibrants.Where(c => c.MsLevel == 2).ToList();
        Assert.AreEqual(6, ms2.Count);
        Assert.IsTrue(ms2.All(c => Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05), "the record's m/z are written to 5 decimals, 0.03 ppm from their subformulas");
        Assert.IsTrue(ms2.Where(c => c.PeakId == 1).All(c => c.ReferenceMzSource == AnnotationCalibrant.FromLibraryFragment), "the lipid's fragments as generated");
        Assert.IsTrue(ms2.Where(c => c.PeakId == 2).All(c => c.ReferenceMzSource == AnnotationCalibrant.FromFragmentFormula), "the acquired record's as subformulas");
        Assert.AreEqual(3, ms2.Count(c => c.PeakId == 2));
        var verdict = collector.JudgeAcquiredLibraries().Single();
        Assert.AreEqual(1, verdict.SampledRecordCount, "of an LBM only the acquired records are judged");
        Assert.AreEqual(2, verdict.LibraryRecordCount);
        Assert.IsFalse(verdict.IsJudged);
        Assert.AreEqual(0, new AnnotationCalibrantCollector(new[] { Library("lbm", DataBaseSource.Lbm, (lipid, Match(lipid, 0.9))) }).JudgeAcquiredLibraries().Count,
            "an LBM of generated lipids has nothing to judge");
        Assert.AreEqual(0, new AnnotationCalibrantCollector(new[] { Library("insilico", DataBaseSource.PredictedMsp, (caffeine, Match(caffeine, 0.9))) }).JudgeAcquiredLibraries().Count,
            "nor has a library of predicted spectra");
    }

    private static bool CalibrationLibraryIsGeneratedLipid(MoleculeMsReference reference) => CalibrationLibrary.IsGeneratedLipid(reference);

    [TestMethod]
    public void TheProductIonsComeFromTheBestComputedLibraryMatchEvenWhenAnAcquiredOneMatchesBetter() {
        var caffeine = Caffeine();
        var inSilico = Caffeine("Caffeine (LBM-like)", id: 5);
        var observed = caffeine.PrecursorMz * (1d + Ms1Shift * 1e-6);
        var collector = new AnnotationCalibrantCollector(new[]
        {
            Library("msp", DataBaseSource.Msp, (caffeine, Match(caffeine, 0.95))),
            Library("insilico", DataBaseSource.PredictedMsp, (inSilico, Match(inSilico, 0.7))),
        });

        var calibrants = collector.Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(caffeine) });

        Assert.AreEqual("msp", calibrants.Single(c => c.MsLevel == 1).AnnotatorId);
        Assert.IsTrue(calibrants.Where(c => c.MsLevel == 2).All(c => c.AnnotatorId == "insilico"));
        Assert.AreEqual(3, calibrants.Count(c => c.MsLevel == 2));
    }

    [TestMethod]
    public void TiedCandidatesGiveAPrecursorOnlyWhenTheyShareItsMzAndNoProductIons() {
        var caffeine = Caffeine();
        var observed = caffeine.PrecursorMz * (1d + Ms1Shift * 1e-6);
        var isomer = Caffeine("Isomer of caffeine", id: 2, inChIKey: "BBBBBBBBBBBBBB-UHFFFAOYSA-N");
        var other = WithoutFormula("Other formula", caffeine.PrecursorMz * (1d + 70e-6), 3);

        var isomers = new AnnotationCalibrantCollector(new[] { Library("insilico", DataBaseSource.PredictedMsp, (caffeine, Match(caffeine, 0.8)), (isomer, Match(isomer, 0.8))) })
            .Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(caffeine) });
        var formulas = new AnnotationCalibrantCollector(new[] { Library("insilico", DataBaseSource.PredictedMsp, (caffeine, Match(caffeine, 0.8)), (other, Match(other, 0.8))) })
            .Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(caffeine) });

        Assert.AreEqual(1, isomers.Count(c => c.MsLevel == 1), "an isomer has the same m/z");
        Assert.AreEqual(0, isomers.Count(c => c.MsLevel == 2), "but not necessarily the same fragments");
        Assert.AreEqual(0, formulas.Count);
    }

    [TestMethod]
    public void IsotopePeaksAndFeaturesWithoutASpectrumAreNotSearched() {
        var caffeine = Caffeine();
        var annotator = new FakeAnnotator("lbm", new[] { (caffeine, Match(caffeine, 0.9)) });
        var collector = new AnnotationCalibrantCollector(new[] { new CalibrationLibrary(annotator, new MsRefSearchParameterBase(), TargetOmics.Metabolomics, DataBaseSource.Lbm) });

        var calibrants = collector.Collect(
            new[] { Feature(1, caffeine.PrecursorMz, isotopeWeightNumber: 1), Feature(2, caffeine.PrecursorMz) },
            new[] { CaffeineSpectrum(caffeine), new MSDecResult() });

        Assert.AreEqual(0, calibrants.Count);
        Assert.AreEqual(0, annotator.Queries.Count);
    }

    [TestMethod]
    [DataRow(150d, 0.025d)]
    [DataRow(300d, 0.03d)]
    [DataRow(800d, 0.08d)]
    public void TheSearchWindowIsTheSamePpmAtEveryMzAndTheMs2ToleranceIsNeverNarrowed(double mz, double ms2Tolerance) {
        var library = new MsRefSearchParameterBase { Ms1Tolerance = 0.01f, Ms2Tolerance = 0.025f, SquaredWeightedDotProductCutOff = 0.3f };

        var wide = AnnotationCalibrantCollector.Widen(library, mz, 100d);

        Assert.AreEqual(100e-6 * mz, MolecularFormulaUtility.FixMassTolerance(wide.Ms1Tolerance, mz), 1e-6);
        Assert.AreEqual(ms2Tolerance, wide.Ms2Tolerance, 1e-6);
        Assert.AreEqual(0.3f, wide.SquaredWeightedDotProductCutOff, "the spectrum cut-offs are the library's own");
        Assert.AreEqual(0.01f, library.Ms1Tolerance, "the library's settings are left alone");
    }

    [TestMethod]
    public void TheCollectorSearchesWithTheWidenedWindow() {
        var caffeine = Caffeine();
        // 80 ppm off: outside the library's own 0.01 Da, inside the ±100 ppm search.
        var observed = caffeine.PrecursorMz * (1d + 80e-6);
        var annotator = new FakeAnnotator("msp", new[] { (caffeine, Match(caffeine, 0.9)) });
        var collector = new AnnotationCalibrantCollector(new[] { new CalibrationLibrary(annotator, new MsRefSearchParameterBase { Ms1Tolerance = 0.01f }, TargetOmics.Metabolomics, DataBaseSource.Msp) });

        var calibrants = collector.Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(caffeine) });

        Assert.AreEqual(80d, calibrants.Single(c => c.MsLevel == 1).ErrorPpm, 1e-6);
        Assert.IsTrue(annotator.Queries.Single().Parameter.Ms1Tolerance > 0.01f, "the query carried the wider window");
    }

    [TestMethod]
    public void TheScoreLeavesOutThePrecursorMzAndKeepsTheRestOfTheTotalScore() {
        var caffeine = Caffeine();
        var near = Match(caffeine, 0.8);
        near.AcurateMassSimilarity = 1f;
        var far = Match(caffeine, 0.8);
        far.AcurateMassSimilarity = 0f;
        var noInChIKey = Match(caffeine, 0.8);
        noInChIKey.InChIKey = string.Empty;
        var withRt = Match(caffeine, 0.8);
        withRt.RtSimilarity = 0f;

        var score = AnnotationCalibrantCollector.ScoreWithoutPrecursorMz(near, TargetOmics.Metabolomics, useRetentionTime: false);

        Assert.AreEqual(score, AnnotationCalibrantCollector.ScoreWithoutPrecursorMz(far, TargetOmics.Metabolomics, useRetentionTime: false));
        Assert.AreEqual(0.9d * score, AnnotationCalibrantCollector.ScoreWithoutPrecursorMz(noInChIKey, TargetOmics.Metabolomics, useRetentionTime: false), 1e-6);
        Assert.IsTrue(AnnotationCalibrantCollector.ScoreWithoutPrecursorMz(withRt, TargetOmics.Metabolomics, useRetentionTime: true) < score, "a retention time the library scores still counts");
    }

    [TestMethod]
    public void ThePrecursorMzIsTheFormulasThroughTheAdductUnlessTheRecordContradictsIt() {
        var caffeine = Caffeine();
        var computed = AnnotationCalibrantCollector.TheoreticalPrecursorMz(caffeine, out var source);
        Assert.AreEqual(195.08765d, computed, 1e-4);
        Assert.AreEqual(AnnotationCalibrant.FromFormula, source);

        var contradicted = Caffeine();
        contradicted.PrecursorMz += 0.01d;
        Assert.IsTrue(double.IsNaN(AnnotationCalibrantCollector.TheoreticalPrecursorMz(contradicted, out _)), "51 ppm between the formula and the record");

        var roundedRecord = Caffeine();
        roundedRecord.PrecursorMz = Math.Round(roundedRecord.PrecursorMz, 3);
        Assert.AreEqual(computed, AnnotationCalibrantCollector.TheoreticalPrecursorMz(roundedRecord, out _), 1e-9, "a record rounded to 3 decimals still agrees, and the formula's m/z is used");

        var noFormula = WithoutFormula("x", 300.1234d, 9);
        Assert.AreEqual(300.1234d, AnnotationCalibrantCollector.TheoreticalPrecursorMz(noFormula, out var librarySource));
        Assert.AreEqual(AnnotationCalibrant.FromLibraryPrecursor, librarySource);
    }

    [TestMethod]
    public void AFragmentIsPairedWithTheStrongestPeakInItsWindowAndCrowdedFragmentsAreLeftOut() {
        var observed = new[] { new SpectrumPeak(99.9950, 10d), new SpectrumPeak(100.0020, 500d), new SpectrumPeak(100.0200, 900d), new SpectrumPeak(250.0000, 40d) };
        var reference = new List<SpectrumPeak>
        {
            new SpectrumPeak(100.0000, 100d),
            new SpectrumPeak(180.0000, 50d),
            new SpectrumPeak(250.0100, 30d),
            new SpectrumPeak(250.0300, 30d),
        };

        var pairs = AnnotationCalibrantCollector.PairFragments(observed, reference, 100d);

        Assert.AreEqual(1, pairs.Count, "180 has no peak; 250.01 and 250.03 lie within two windows of each other");
        Assert.AreEqual(100.0000d, pairs[0].Reference.Mass);
        Assert.AreEqual(100.0020d, pairs[0].Observed.Mass, "100.0200 is 200 ppm away, outside the window");
    }

    [TestMethod]
    public void APeakThatMayBeTheM2IsotopeOfAnIonWithOneMoreDoubleBondIsLeftOut() {
        // LPE 18:3 and LPE 18:2 fragments, 2H apart. The M+2 of 474.2626 lies 0.0089 Da below 476.2783.
        var reference = new List<SpectrumPeak> { new SpectrumPeak(476.27826, 100d) };
        var isotopeOnly = new[] { new SpectrumPeak(474.26261, 10000d), new SpectrumPeak(476.26932, 400d) };
        var weakerParent = new[] { new SpectrumPeak(474.26261, 1000d), new SpectrumPeak(476.27826, 5000d) };

        Assert.AreEqual(0, AnnotationCalibrantCollector.PairFragments(isotopeOnly, reference, 100d).Count, "the peak in the window is the other ion's M+2");
        var pair = AnnotationCalibrantCollector.PairFragments(weakerParent, reference, 100d).Single();
        Assert.AreEqual(476.27826d, pair.Observed.Mass, "an ion five times stronger than the one 2H below keeps its pair");
    }

    [TestMethod]
    public void TheLighterIonIsLookedForInTheRawScanWhereDeconvolutionMayHaveLeftItOut() {
        // The neighbouring lipid's 474.2626 went to its own deconvoluted spectrum; its M+2 stayed in this one.
        var reference = new List<SpectrumPeak> { new SpectrumPeak(476.27826, 100d) };
        var deconvoluted = new[] { new SpectrumPeak(476.26932, 400d) };
        var raw = new[] { new RawPeakElement { Mz = 474.26261, Intensity = 9000d }, new RawPeakElement { Mz = 476.26932, Intensity = 450d } };
        var rawWithoutIt = new[] { new RawPeakElement { Mz = 476.26932, Intensity = 450d } };

        Assert.AreEqual(1, AnnotationCalibrantCollector.PairFragments(deconvoluted, reference, 100d).Count, "the deconvoluted spectrum alone does not show it");
        Assert.AreEqual(0, AnnotationCalibrantCollector.PairFragments(deconvoluted, reference, 100d, raw).Count);
        Assert.AreEqual(1, AnnotationCalibrantCollector.PairFragments(deconvoluted, reference, 100d, rawWithoutIt).Count);
    }

    [TestMethod]
    public void TheCollectorReadsTheRawScanTheSpectrumWasDeconvolutedAt() {
        var lipid = GeneratedLipid();
        var observedMz = lipid.PrecursorMz;
        var spectrum = new MSDecResult { RawSpectrumID = 1 };
        foreach (var fragment in lipid.Spectrum) {
            spectrum.Spectrum.Add(new SpectrumPeak(fragment.Mass, 100d * fragment.Intensity));
        }
        // An ion 2H below the lyso fragment, ten times stronger, in the raw scan only.
        var rawSpectra = new List<RawSpectrum>
        {
            new RawSpectrum { Index = 0, MsLevel = 1, Spectrum = new[] { new RawPeakElement { Mz = observedMz, Intensity = 1e5 } } },
            new RawSpectrum
            {
                Index = 1,
                MsLevel = 2,
                Spectrum = lipid.Spectrum.Select(fragment => new RawPeakElement { Mz = fragment.Mass, Intensity = 100d * fragment.Intensity })
                    .Append(new RawPeakElement { Mz = 452.27826 - 2.01565, Intensity = 30000d })
                    .OrderBy(peak => peak.Mz).ToArray(),
            },
        };
        var collector = new AnnotationCalibrantCollector(new[] { Library("lbm", DataBaseSource.Lbm, (lipid, Match(lipid, 0.9))) });

        var withRaw = collector.Collect(new[] { Feature(1, observedMz) }, new[] { spectrum }, rawSpectra);
        var withoutRaw = collector.Collect(new[] { Feature(1, observedMz) }, new[] { spectrum });

        CollectionAssert.AreEquivalent(new[] { 255.23295, 279.23295 }, withRaw.Where(c => c.MsLevel == 2).Select(c => c.ReferenceMz).ToArray());
        Assert.AreEqual(3, withoutRaw.Count(c => c.MsLevel == 2));
    }

    private const double H = 1.00782503207, C = 12d, N = 14.0030740048, O = 15.99491461956, Electron = 0.00054857990946;

    // Twelve compounds, [M+H]+, whose fragments are the precursor ion and its losses of small neutrals: every fragment is
    // a subformula of the precursor ion.
    private static readonly string[] Formulas =
    {
        "C27H30O16", "C21H20O11", "C16H18O9", "C24H40O5", "C42H82NO8P", "C41H78NO8P",
        "C10H13N5O4", "C10H17N3O6S", "C33H40N2O9", "C37H67NO13", "C27H32O14", "C26H43NO6",
    };

    private static readonly double[] Losses =
    {
        2 * H + O, C + O, C + 2 * O, N + 3 * H, C + 2 * H + 2 * O, 2 * C + 4 * H + 2 * O, 4 * H + 2 * O, 6 * C + 10 * H + 5 * O, C + 4 * H + O, 3 * C + 6 * H + O,
    };

    private static double ProtonatedMz(string formula) => AdductIon.GetAdductIon("[M+H]+").ConvertToMz(FormulaStringParcer.OrganicElementsReader(formula).Mass);

    private static List<double> ExactFragments(double precursorMz) => Losses.Select(loss => precursorMz - loss).Append(precursorMz).ToList();

    // A record of one of the compounds whose fragment m/z were measured libraryShiftPpm off and written to five decimals;
    // its precursor m/z is exact, as an accurate MS1 gives it. Its last fragment is the precursor ion itself, unless it
    // is recorded without it.
    private static MoleculeMsReference Measured(string formula, int id, double libraryShiftPpm, bool withPrecursorIonPeak = true) {
        var parsed = FormulaStringParcer.OrganicElementsReader(formula);
        var adduct = AdductIon.GetAdductIon("[M+H]+");
        var precursorMz = adduct.ConvertToMz(parsed.Mass);
        var fragments = ExactFragments(precursorMz);
        if (!withPrecursorIonPeak) {
            fragments.RemoveAt(fragments.Count - 1);
        }
        return new MoleculeMsReference
        {
            ScanID = id,
            Name = formula,
            InChIKey = $"{id:D14}-UHFFFAOYSA-N",
            Formula = parsed,
            AdductType = adduct,
            PrecursorMz = precursorMz,
            Spectrum = fragments.Select((mz, i) => new SpectrumPeak(Math.Round(mz * (1d + libraryShiftPpm * 1e-6), 5), 100d - 5d * i)).ToList(),
        };
    }

    // The deconvoluted spectrum of a compound whose product ions read shiftPpm off, read from raw scan rawSpectrumId.
    private static MSDecResult MeasuredSpectrum(string formula, double shiftPpm, int rawSpectrumId) {
        var result = new MSDecResult { RawSpectrumID = rawSpectrumId };
        foreach (var (mz, i) in ExactFragments(ProtonatedMz(formula)).Select((mz, i) => (mz, i))) {
            result.Spectrum.Add(new SpectrumPeak(mz * (1d + shiftPpm * 1e-6), 1000d * (100d - 5d * i)));
        }
        return result;
    }

    // How many records of each compound a library of measured records holds, as a library holds a compound's spectra at
    // several collision energies: enough for the library to be judged.
    private static readonly int Copies = AnnotationCalibrantCollector.MinimumLibraryRecords / Formulas.Length + 1;

    // A library of Copies records of each compound measured libraryShiftPpm off (or, by compound, as libraryShiftOf gives);
    // the copies for which withoutPrecursorIonPeak is true are recorded without the precursor ion among their fragments.
    private static List<MoleculeMsReference> MeasuredLibrary(Func<int, double> libraryShiftOf, Func<int, bool>? withoutPrecursorIonPeak = null, int copies = 0) {
        return Enumerable.Range(0, copies > 0 ? copies : Copies)
            .SelectMany(copy => Formulas.Select((formula, i) => Measured(formula, copy * Formulas.Length + i + 1, libraryShiftOf(i), !(withoutPrecursorIonPeak?.Invoke(copy) ?? false))))
            .ToList();
    }

    // One feature for each compound, each read sampleShiftPpm off in its product ions, matched to the first record of its
    // compound in such a library; the library is built without its records when withRecords is false.
    private static (List<AnnotationCalibrant> Calibrants, AcquiredLibraryAccuracy? Library) CollectMeasured(Func<int, double> libraryShiftOf, double sampleShiftPpm, bool withRecords = true, Func<int, bool>? withoutPrecursorIonPeak = null) {
        var records = MeasuredLibrary(libraryShiftOf, withoutPrecursorIonPeak);
        var offered = records.Take(Formulas.Length).Select(record => (record, Match(record, 0.9))).ToArray();
        var collector = new AnnotationCalibrantCollector(new[] { LibraryOf("inhouse", DataBaseSource.Msp, withRecords ? records : null, offered) });
        var features = Formulas.Select((formula, i) => Feature(i + 1, ProtonatedMz(formula))).ToArray();
        var spectra = Formulas.Select((formula, i) => MeasuredSpectrum(formula, sampleShiftPpm, i)).ToArray();
        var calibrants = collector.Collect(features, spectra);
        return (calibrants, collector.JudgeAcquiredLibraries().SingleOrDefault());
    }

    private static AnnotationCalibrantCollector.AcquiredRecord Assess(MoleculeMsReference reference) => AnnotationCalibrantCollector.AcquiredRecord.Assess(reference)!;

    [TestMethod]
    public void TheSameRecordLoadedFromTwoLibrariesIsNotATieAndTheFirstLibraryGivesTheProductIons() {
        // One MassBank record carried by two MSPs: two records, one spectrum, one score.
        var first = Caffeine();
        var second = Caffeine();
        var observed = first.PrecursorMz * (1d + Ms1Shift * 1e-6);

        var calibrants = new AnnotationCalibrantCollector(new[]
        {
            Library("first", DataBaseSource.Msp, (first, Match(first, 0.9))),
            Library("second", DataBaseSource.Msp, (second, Match(second, 0.9))),
        }).Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(first) });
        var reversed = new AnnotationCalibrantCollector(new[]
        {
            Library("second", DataBaseSource.Msp, (second, Match(second, 0.9))),
            Library("first", DataBaseSource.Msp, (first, Match(first, 0.9))),
        }).Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(first) });

        Assert.AreEqual(1, calibrants.Count(c => c.MsLevel == 1));
        var ms2 = calibrants.Where(c => c.MsLevel == 2).ToList();
        Assert.AreEqual(3, ms2.Count, "the product ions are measured against the subformulas the two share");
        Assert.IsTrue(ms2.All(c => c.AnnotatorId == "first" && Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05));
        Assert.IsTrue(reversed.Where(c => c.MsLevel == 2).All(c => c.AnnotatorId == "second"), "the first in library order");
        Assert.AreEqual(3, reversed.Count(c => c.MsLevel == 2));
    }

    [TestMethod]
    public void AcquiredMatchesOfDifferentElementsThatTieGiveNoProductIons() {
        var caffeine = Caffeine();
        // C9H10N2O3, [M+H]+ 58 ppm below caffeine's, with a spectrum that scores the same.
        var other = new MoleculeMsReference
        {
            ScanID = 2,
            Name = "C9H10N2O3",
            InChIKey = "CCCCCCCCCCCCCC-UHFFFAOYSA-N",
            Formula = FormulaStringParcer.OrganicElementsReader("C9H10N2O3"),
            AdductType = AdductIon.GetAdductIon("[M+H]+"),
            PrecursorMz = ProtonatedMz("C9H10N2O3"),
            Spectrum = new List<SpectrumPeak> { new SpectrumPeak(ProtonatedMz("C9H10N2O3") - 2 * H - O, 100d), new SpectrumPeak(ProtonatedMz("C9H10N2O3"), 50d) },
        };
        var isomer = Caffeine("Isomer of caffeine", id: 3, inChIKey: "BBBBBBBBBBBBBB-UHFFFAOYSA-N");

        var differentElements = new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (caffeine, Match(caffeine, 0.9)), (other, Match(other, 0.9))) })
            .Collect(new[] { Feature(1, caffeine.PrecursorMz) }, new[] { CaffeineSpectrum(caffeine) });
        var sameElements = new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (caffeine, Match(caffeine, 0.9)), (isomer, Match(isomer, 0.9))) })
            .Collect(new[] { Feature(1, caffeine.PrecursorMz) }, new[] { CaffeineSpectrum(caffeine) });

        Assert.IsTrue(Assess(other).IsAccurate, "the other record would itself give product ions");
        Assert.AreEqual(0, differentElements.Count);
        Assert.AreEqual(3, sameElements.Count(c => c.MsLevel == 2), "an isomer's subformulas are caffeine's");
        Assert.IsTrue(sameElements.Where(c => c.MsLevel == 2).All(c => c.ReferenceName == "Caffeine"));
    }

    [TestMethod]
    public void ARecordWhoseFragmentsAreWrittenToTwoDecimalsGivesNoProductIons() {
        var caffeine = Caffeine();
        var twoDecimals = Caffeine("Two decimals", id: 2);
        twoDecimals.Spectrum = caffeine.Spectrum.Select(peak => new SpectrumPeak(Math.Round(peak.Mass, 2), peak.Intensity)).ToList();
        var threeDecimals = Caffeine("Three decimals", id: 3);
        threeDecimals.Spectrum = caffeine.Spectrum.Select(peak => new SpectrumPeak(Math.Round(peak.Mass, 3), peak.Intensity)).ToList();
        // As an MSP is read: in single precision.
        var twoDecimalsAsRead = Caffeine("Two decimals, as read", id: 4);
        twoDecimalsAsRead.Spectrum = twoDecimals.Spectrum.Select(peak => new SpectrumPeak((float)peak.Mass, peak.Intensity)).ToList();
        var observed = caffeine.PrecursorMz * (1d + Ms1Shift * 1e-6);

        List<AnnotationCalibrant> Of(MoleculeMsReference record)
            => new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (record, Match(record, 0.9))) }).Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(caffeine) });

        Assert.IsTrue(Assess(twoDecimals).IsWrittenToTwoDecimals);
        Assert.IsTrue(Assess(twoDecimalsAsRead).IsWrittenToTwoDecimals);
        Assert.AreEqual(0, Assess(twoDecimals).DeviationsPpm.Count, "its fragments are not even assigned");
        Assert.IsFalse(Assess(threeDecimals).IsWrittenToTwoDecimals);
        Assert.AreEqual(1, Of(twoDecimals).Count(c => c.MsLevel == 1), "its precursor comes from its formula and still counts");
        Assert.AreEqual(0, Of(twoDecimals).Count(c => c.MsLevel == 2));
        Assert.AreEqual(0, Of(twoDecimalsAsRead).Count(c => c.MsLevel == 2));
        var ms2 = Of(threeDecimals).Where(c => c.MsLevel == 2).ToList();
        Assert.AreEqual(3, ms2.Count, "three decimals lie within 2.5 ppm of caffeine's fragments here");
        Assert.IsTrue(ms2.All(c => Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05), "measured against the subformulas, not the rounded m/z");
    }

    [TestMethod]
    public void ARecordOfTwoDecimalFragmentsWithAPrecisePrecursorIonPeakGivesNoProductIons() {
        // As a library writes the precursor ion with the precursor m/z's decimals and its fragments with two.
        var caffeine = Caffeine();
        var mixed = Caffeine("Two-decimal fragments, precise precursor ion", id: 2);
        mixed.Spectrum = caffeine.Spectrum
            .Select(peak => Math.Abs(peak.Mass - caffeine.PrecursorMz) < 1e-6 ? new SpectrumPeak(peak.Mass, peak.Intensity) : new SpectrumPeak((float)Math.Round(peak.Mass, 2), peak.Intensity))
            .ToList();
        // Its only fragment is its precursor-ion peak, written precisely: judged on that peak.
        var precursorOnly = Caffeine("Precursor ion only", id: 3);
        precursorOnly.Spectrum = new List<SpectrumPeak> { new SpectrumPeak(caffeine.PrecursorMz, 100d) };
        var observed = caffeine.PrecursorMz * (1d + Ms1Shift * 1e-6);

        var mixedRecord = Assess(mixed);
        var calibrants = new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (mixed, Match(mixed, 0.9))) })
            .Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(caffeine) });

        Assert.IsTrue(mixedRecord.IsWrittenToTwoDecimals, "the precise precursor-ion peak does not make the other fragments precise");
        Assert.AreEqual(0, mixedRecord.DeviationsPpm.Count);
        Assert.IsFalse(mixedRecord.IsAccurate);
        Assert.AreEqual(1, calibrants.Count(c => c.MsLevel == 1));
        Assert.AreEqual(0, calibrants.Count(c => c.MsLevel == 2));
        Assert.IsFalse(Assess(precursorOnly).IsWrittenToTwoDecimals);
    }

    [TestMethod]
    public void ARecordMeasuredSevenPpmOffGivesNoProductIons() {
        var formula = Formulas[0];
        var off = Measured(formula, 1, -7d);
        var near = Measured(formula, 2, -2d);

        var offRecord = Assess(off);
        Assert.IsTrue(offRecord.DeviationsPpm.Count >= 8, "its fragments are still given their subformulas");
        Assert.IsTrue(offRecord.DeviationsPpm.All(deviation => Math.Abs(deviation + 7d) < 0.05));
        Assert.AreEqual(7d, offRecord.MedianAbsoluteDeviationPpm, 0.05);
        Assert.IsFalse(offRecord.IsAccurate);
        Assert.IsTrue(Assess(near).IsAccurate);

        List<AnnotationCalibrant> Of(MoleculeMsReference record)
            => new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (record, Match(record, 0.9))) })
                .Collect(new[] { Feature(1, ProtonatedMz(formula)) }, new[] { MeasuredSpectrum(formula, Ms2Shift, 0) });
        Assert.AreEqual(1, Of(off).Count(c => c.MsLevel == 1));
        Assert.AreEqual(0, Of(off).Count(c => c.MsLevel == 2));
        var ms2 = Of(near).Where(c => c.MsLevel == 2).ToList();
        Assert.IsTrue(ms2.Count >= 8, $"{ms2.Count}");
        Assert.IsTrue(ms2.All(c => Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05));
    }

    [TestMethod]
    public void ARecordsOwnPrecursorIonPeakIsMeasuredAgainstThePrecursorIonsMzBeyondTheSubformulaTolerance() {
        var formula = Formulas[0];
        var thirty = Assess(Measured(formula, 1, 30d));
        var withoutIt = Measured(formula, 2, 0d);
        withoutIt.Spectrum.RemoveAt(withoutIt.Spectrum.Count - 1);
        var tooFar = Measured(formula, 3, 1.2d * AnnotationCalibrantCollector.PrecursorPeakSearchPpm);

        Assert.AreEqual(30d, thirty.PrecursorPeakDeviationPpm, 0.05, "30 ppm off, beyond the 10 ppm of the subformulas");
        Assert.IsFalse(thirty.Subformulas.Keys.Any(mz => Math.Abs(mz - ProtonatedMz(formula)) < 0.1d), "the precursor ion itself is given no subformula");
        Assert.IsTrue(double.IsNaN(Assess(withoutIt).PrecursorPeakDeviationPpm));
        Assert.IsTrue(double.IsNaN(Assess(tooFar).PrecursorPeakDeviationPpm));
        Assert.AreEqual(0d, Assess(Measured(formula, 4, 0d)).PrecursorPeakDeviationPpm, 0.05);
    }

    // Of a library's copies of each compound, those recorded without their precursor-ion peak: every other one, starting
    // with the first, which the features of CollectMeasured match.
    private static bool EveryOtherWithoutItsPrecursorIonPeak(int copy) => copy % 2 == 0;

    [TestMethod]
    public void ALibraryRecordedOnTheSameMiscalibratedInstrumentGivesNoProductIons() {
        // The library and the sample both read their product ions 25 ppm high. The true subformulas lie beyond the
        // 10 ppm tolerance, so the fragments that are assigned one are given a wrong one. A record that carries its own
        // precursor-ion peak shows the 25 ppm and fails the record gate; of those that do not, a few pass it by chance,
        // and against their subformulas the error would read near zero instead of +25 ppm. The precursor-ion peaks of
        // the library's other records refuse the library, and with it those few.
        var (sameInstrument, library) = CollectMeasured(_ => 25d, 25d, withoutPrecursorIonPeak: EveryOtherWithoutItsPrecursorIonPeak);
        var (calibrated, calibratedLibrary) = CollectMeasured(_ => 0d, 25d);

        Assert.IsNotNull(library);
        var offered = MeasuredLibrary(_ => 25d, EveryOtherWithoutItsPrecursorIonPeak).Take(Formulas.Length).ToList();
        Assert.IsTrue(offered.Any(record => Assess(record).IsAccurate), "the record gate alone lets some of the matched records through");
        Assert.IsTrue(library.AccurateRecordCount > 0);
        Assert.IsTrue(library.IsJudged);
        Assert.AreEqual(Formulas.Length * (Copies / 2), library.PrecursorPeakRecordCount);
        Assert.AreEqual(25d, library.PrecursorPeakMedianPpm, 0.05);
        Assert.IsTrue(Math.Abs(library.MedianPpm) < 25d - FragmentFormulaAssigner.DefaultTolerancePpm, $"the wrong subformulas hide the error: {library.MedianPpm}");
        Assert.IsTrue(library.IsRefused);
        Assert.AreEqual("Refused", library.Verdict);
        StringAssert.Contains(library.Reason, "precursor-ion peaks more than 5.0 ppm from zero");
        Assert.AreEqual(0, sameInstrument.Count(c => c.MsLevel == 2));
        Assert.AreEqual(Formulas.Length, sameInstrument.Count(c => c.MsLevel == 1), "the precursors come from the formulas");

        Assert.IsNotNull(calibratedLibrary);
        Assert.IsFalse(calibratedLibrary.IsRefused);
        Assert.AreEqual("Kept", calibratedLibrary.Verdict);
        Assert.AreEqual(Formulas.Length * Copies, calibratedLibrary.AccurateRecordCount);
        Assert.AreEqual(0d, calibratedLibrary.MedianPpm, 0.05);
        Assert.AreEqual(0d, calibratedLibrary.PrecursorPeakMedianPpm, 0.05);
        var ms2 = calibrated.Where(c => c.MsLevel == 2).ToList();
        Assert.IsTrue(ms2.Count >= Formulas.Length * Losses.Length * 3 / 4, $"{ms2.Count}");
        Assert.IsTrue(ms2.All(c => Math.Abs(c.ErrorPpm - 25d) < 0.05));
    }

    [TestMethod]
    public void ALibraryBuiltWithoutItsRecordsIsNotJudged() {
        // The same miscalibrated library, its records without their precursor-ion peaks, built without its records:
        // nothing judges it, and the records that pass the record gate by chance give product ions against wrong
        // subformulas.
        var (unjudged, library) = CollectMeasured(_ => 25d, 25d, withRecords: false, withoutPrecursorIonPeak: _ => true);

        Assert.IsNull(library);
        var ms2 = unjudged.Where(c => c.MsLevel == 2).ToList();
        Assert.IsTrue(ms2.Count > 0);
        Assert.IsTrue(ms2.All(c => Math.Abs(c.ErrorPpm - 25d) > 10d), "the error read against wrong subformulas is far from the true 25 ppm");
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void ASmallLibraryRecordedOnTheSameMiscalibratedInstrumentWithItsPrecursorIonPeaksGivesNoProductIons(int copies) {
        // An in-house library of 12 or 24 records recorded on the instrument being calibrated, 25 ppm high: too few
        // records to judge it by, so each record is taken or refused on its own. Some pass the subformula part of the
        // record gate by chance; their own precursor-ion peaks, 25 ppm off, refuse them.
        var records = MeasuredLibrary(_ => 25d, copies: copies);
        var collector = new AnnotationCalibrantCollector(new[] { LibraryOf("inhouse", DataBaseSource.Msp, records, records.Select(record => (record, Match(record, 0.9))).ToArray()) });
        var features = Formulas.Select((formula, i) => Feature(i + 1, ProtonatedMz(formula))).ToArray();
        var spectra = Formulas.Select((formula, i) => MeasuredSpectrum(formula, 25d, i)).ToArray();

        var calibrants = collector.Collect(features, spectra);

        Assert.IsTrue(records.Any(record => Assess(record) is { DeviationsPpm.Count: > 0, MedianAbsoluteDeviationPpm: <= AnnotationCalibrantCollector.RecordAccuracyPpm }),
            "some records' fragments lie near wrong subformulas by chance");
        Assert.IsTrue(records.All(record => Math.Abs(Assess(record).PrecursorPeakDeviationPpm - 25d) < 0.05));
        Assert.IsFalse(records.Any(record => Assess(record).IsAccurate));
        var verdict = collector.JudgeAcquiredLibraries().Single();
        Assert.AreEqual("Not judged", verdict.Verdict);
        Assert.AreEqual(0, verdict.AccurateRecordCount);
        Assert.AreEqual(0, calibrants.Count(c => c.MsLevel == 2));
        Assert.AreEqual(Formulas.Length, calibrants.Count(c => c.MsLevel == 1));
    }

    [TestMethod]
    public void ARecordWhoseOwnPrecursorIonPeakLiesOffIsRefused() {
        var formula = Formulas[0];
        MoleculeMsReference WithPrecursorIonPeakAt(double ppm) {
            var record = Measured(formula, 1, 0d);
            var last = record.Spectrum.Count - 1;
            record.Spectrum[last] = new SpectrumPeak(ProtonatedMz(formula) * (1d + ppm * 1e-6), record.Spectrum[last].Intensity);
            return record;
        }

        var within = Assess(WithPrecursorIonPeakAt(AnnotationCalibrantCollector.RecordPrecursorPeakPpm - 0.5d));
        var beyond = Assess(WithPrecursorIonPeakAt(AnnotationCalibrantCollector.RecordPrecursorPeakPpm + 0.5d));
        var below = Assess(WithPrecursorIonPeakAt(-AnnotationCalibrantCollector.RecordPrecursorPeakPpm - 0.5d));

        Assert.AreEqual(0d, beyond.MedianAbsoluteDeviationPpm, 0.05, "its other fragments lie on their subformulas");
        Assert.IsTrue(within.IsAccurate);
        Assert.IsFalse(beyond.IsAccurate);
        Assert.IsFalse(below.IsAccurate);
        Assert.IsTrue(Assess(Measured(formula, 2, 0d, withPrecursorIonPeak: false)).IsAccurate, "a record without the peak is judged by its fragments alone");
    }

    [TestMethod]
    public void TheLibraryIsJudgedOnceFromItsOwnRecordsAndEveryFileSeesTheSameVerdict() {
        // The miscalibrated library, of which one file offers a single record that passes the record gate by chance, and
        // another file nothing at all.
        var records = MeasuredLibrary(_ => 25d, EveryOtherWithoutItsPrecursorIonPeak);
        var lucky = records.First(record => Assess(record).IsAccurate);
        var formula = Formulas[records.IndexOf(lucky) % Formulas.Length];
        var collector = new AnnotationCalibrantCollector(new[] { LibraryOf("inhouse", DataBaseSource.Msp, records, (lucky, Match(lucky, 0.9))) });

        var first = collector.Collect(new[] { Feature(1, ProtonatedMz(formula)) }, new[] { MeasuredSpectrum(formula, 25d, 0) });
        var verdict = collector.JudgeAcquiredLibraries().Single();
        var second = collector.Collect(new[] { Feature(1, ProtonatedMz(Formulas[0]) * 1.01d) }, new[] { MeasuredSpectrum(Formulas[0], 25d, 0) });

        Assert.AreEqual(0, first.Count(c => c.MsLevel == 2), "the library is refused though the file offered one accurate record");
        Assert.AreEqual(0, second.Count);
        Assert.AreSame(verdict, collector.JudgeAcquiredLibraries().Single(), "judged once");
        Assert.AreEqual(1, collector.AssessmentCount);
        Assert.AreEqual(records.Count, verdict.SampledRecordCount, "from every record of the library, not from the one the file offered");
        Assert.AreEqual(records.Count, verdict.LibraryRecordCount);
        Assert.IsTrue(verdict.IsRefused);

        // Files read in parallel that ask for the verdict at once share one, reached once.
        var shared = new AnnotationCalibrantCollector(new[] { LibraryOf("inhouse", DataBaseSource.Msp, records, (lucky, Match(lucky, 0.9))) });
        var verdicts = new AcquiredLibraryAccuracy[16];
        var results = new List<AnnotationCalibrant>[16];
        System.Threading.Tasks.Parallel.For(0, verdicts.Length, i => {
            results[i] = shared.Collect(new[] { Feature(1, ProtonatedMz(formula)) }, new[] { MeasuredSpectrum(formula, 25d, 0) });
            verdicts[i] = shared.JudgeAcquiredLibraries().Single();
        });
        Assert.AreEqual(1, shared.AssessmentCount, "the library's records are assessed once");
        Assert.IsTrue(verdicts.All(each => ReferenceEquals(each, verdicts[0])));
        Assert.IsTrue(results.All(each => each.Count(c => c.MsLevel == 2) == 0));
    }

    [TestMethod]
    public void LibrariesOverTheSameRecordsShareOneAssessmentAndKeepTheirOwnRows() {
        // One database searched with two annotator settings is two libraries over one list of records.
        var records = MeasuredLibrary(_ => 0d);
        var collector = new AnnotationCalibrantCollector(new[]
        {
            LibraryOf("first setting", DataBaseSource.Msp, records),
            LibraryOf("second setting", DataBaseSource.Msp, records),
            LibraryOf("another database", DataBaseSource.Msp, records.ToList()),
        });

        var verdicts = collector.JudgeAcquiredLibraries();

        CollectionAssert.AreEqual(new[] { "first setting", "second setting", "another database" }, verdicts.Select(verdict => verdict.AnnotatorId).ToArray());
        Assert.AreEqual(2, collector.AssessmentCount, "once for the shared records and once for the other list");
        Assert.IsTrue(verdicts.All(verdict => verdict.Verdict == "Kept" && verdict.SampledRecordCount == records.Count && verdict.MedianPpm == verdicts[0].MedianPpm));
    }

    [TestMethod]
    public void ALibraryWhoseJudgingFailsIsNotJudgedAndTheRunGoesOn() {
        var caffeine = Caffeine();
        var library = LibraryOf("broken", DataBaseSource.Msp, new FailingList(caffeine), (caffeine, Match(caffeine, 0.9)));
        var collector = new AnnotationCalibrantCollector(new[] { library });
        var observed = caffeine.PrecursorMz * (1d + Ms1Shift * 1e-6);

        var calibrants = collector.Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(caffeine) });
        var verdict = collector.JudgeAcquiredLibraries().Single();

        Assert.AreEqual(3, calibrants.Count(c => c.MsLevel == 2), "the record is taken on its own accuracy");
        Assert.AreEqual("Not judged", verdict.Verdict);
        Assert.IsTrue(verdict.HasFailed);
        Assert.IsFalse(verdict.IsRefused);
        StringAssert.Contains(verdict.Reason, "judging it failed (InvalidOperationException: the record cannot be read)");
        StringAssert.Contains(verdict.Describe(), "broken: 2 records, not judged (judging it failed");
        Assert.AreSame(verdict, collector.VerdictsReached().Single());
        Assert.AreSame(verdict, collector.JudgeAcquiredLibraries().Single(), "the failure is reached once");
        Assert.AreEqual(1, collector.AssessmentCount);
    }

    [TestMethod]
    public void TheVerdictsReachedAreReportedWithoutJudgingALibraryNoFileNeeded() {
        var caffeine = Caffeine();
        var lipid = GeneratedLipid();
        var observed = caffeine.PrecursorMz * (1d + Ms1Shift * 1e-6);
        var collector = new AnnotationCalibrantCollector(new[]
        {
            Library("needed", DataBaseSource.Msp, (caffeine, Match(caffeine, 0.9))),
            LibraryOf("unneeded", DataBaseSource.Msp, MeasuredLibrary(_ => 0d)),
            LibraryOf("lbm", DataBaseSource.Lbm, new[] { lipid }),
        });

        collector.Collect(new[] { Feature(1, observed) }, new[] { CaffeineSpectrum(caffeine) });
        var reached = collector.VerdictsReached();

        Assert.AreEqual(1, collector.AssessmentCount, "only the library a file needed was judged");
        CollectionAssert.AreEqual(new[] { "needed", "unneeded" }, reached.Select(verdict => verdict.AnnotatorId).ToArray(), "an LBM no file needed is left out");
        Assert.IsFalse(reached[0].IsNotNeeded);
        Assert.AreEqual(1, reached[0].SampledRecordCount);
        Assert.IsTrue(reached[1].IsNotNeeded);
        Assert.AreEqual("Not judged", reached[1].Verdict);
        Assert.AreEqual(AcquiredLibraryAccuracy.NotNeededReason, reached[1].Reason);
        Assert.AreEqual(Formulas.Length * Copies, reached[1].LibraryRecordCount);
        Assert.AreEqual(0, reached[1].SampledRecordCount);

        var judged = collector.JudgeAcquiredLibraries();
        Assert.AreEqual(3, collector.AssessmentCount);
        CollectionAssert.AreEqual(new[] { "needed", "unneeded" }, judged.Select(verdict => verdict.AnnotatorId).ToArray(), "an LBM of generated lipids has no verdict");
        Assert.AreEqual("Kept", collector.VerdictsReached()[1].Verdict, "once judged, the verdict is reported");
    }

    [TestMethod]
    public void ALibraryOfMoreRecordsThanAreExaminedIsLookedAtInEvenlySpacedRecords() {
        // Ten times as many records as are examined: every tenth is looked at, and of those every other one has a
        // precursor ion.
        var measured = Measured(Formulas[6], 1, 0d);
        var noFormula = WithoutFormula("x", 300d, 2);
        var records = new CountingList(10 * AnnotationCalibrantCollector.MaximumExaminedRecords, index => index % 20 == 0 ? measured : noFormula);
        var collector = new AnnotationCalibrantCollector(new[] { LibraryOf("large", DataBaseSource.Msp, records) });

        var verdict = collector.JudgeAcquiredLibraries().Single();

        Assert.AreEqual(AnnotationCalibrantCollector.MaximumExaminedRecords, records.Reads, "each examined record is read once, and no other");
        Assert.AreEqual(records.Count, verdict.LibraryRecordCount);
        Assert.AreEqual(AnnotationCalibrantCollector.MaximumSampledRecords, verdict.SampledRecordCount, "of the 50,000 with a precursor ion");
        Assert.AreEqual("Kept", verdict.Verdict);
    }

    // A list of records of which reading any fails.
    private sealed class FailingList : IReadOnlyList<MoleculeMsReference>
    {
        private readonly MoleculeMsReference _record;

        public FailingList(MoleculeMsReference record) {
            _record = record;
        }

        public MoleculeMsReference this[int index] => throw new InvalidOperationException("the record cannot be read");

        public int Count => 2;

        public IEnumerator<MoleculeMsReference> GetEnumerator() {
            yield return _record;
            throw new InvalidOperationException("the record cannot be read");
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // A list of records given by their position, which counts how many times a record is read.
    private sealed class CountingList : IReadOnlyList<MoleculeMsReference>
    {
        private readonly Func<int, MoleculeMsReference> _recordAt;
        private int _reads;

        public CountingList(int count, Func<int, MoleculeMsReference> recordAt) {
            Count = count;
            _recordAt = recordAt;
        }

        public int Reads => _reads;

        public MoleculeMsReference this[int index] {
            get {
                System.Threading.Interlocked.Increment(ref _reads);
                return _recordAt(index);
            }
        }

        public int Count { get; }

        public IEnumerator<MoleculeMsReference> GetEnumerator() {
            for (var i = 0; i < Count; i++) {
                yield return this[i];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Records measured this many ppm off are beyond the library's offset limit and the record gate.
    private static readonly double OffAsAWhole = Math.Max(AnnotationCalibrantCollector.LibraryOffsetPpm, AnnotationCalibrantCollector.LibraryPrecursorOffsetPpm) + 1d;

    [TestMethod]
    public void ALibraryWhoseFragmentsReadOffAsAWholeIsRefusedWithItsAccurateRecords() {
        // A third of the records 2.5 ppm off pass the record gate; the others, farther off, do not, but they show the
        // library's median deviation beyond its limit.
        var (offAsAWhole, library) = CollectMeasured(i => i < 4 ? 2.5d : OffAsAWhole, Ms2Shift);
        var (slightlyOff, slightLibrary) = CollectMeasured(_ => 2.5d, Ms2Shift);

        Assert.IsNotNull(library);
        Assert.AreEqual(4 * Copies, library.AccurateRecordCount);
        Assert.AreEqual(Formulas.Length * Copies, library.SampledRecordCount);
        Assert.AreEqual(OffAsAWhole, library.MedianPpm, 0.05);
        Assert.IsTrue(library.IsRefused);
        StringAssert.Contains(library.Reason, "median more than 5.0 ppm from zero");
        Assert.AreEqual(0, offAsAWhole.Count(c => c.MsLevel == 2));

        Assert.IsNotNull(slightLibrary);
        Assert.AreEqual(2.5d, slightLibrary.MedianPpm, 0.05);
        Assert.IsFalse(slightLibrary.IsRefused);
        Assert.IsTrue(slightlyOff.Count(c => c.MsLevel == 2) >= Formulas.Length * Losses.Length * 3 / 4);
        Assert.IsTrue(slightlyOff.Where(c => c.MsLevel == 2).All(c => Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05), "measured against the subformulas, not the library m/z");
    }

    [TestMethod]
    public void ALibraryWithFewerRecordsThanTheMinimumIsNotJudged() {
        // Two records beyond the library's offset limit and caffeine 2.8 ppm off: the median of their deviations lies
        // beyond the limit, but there are too few records to judge the library by.
        var off = Measured(Formulas[0], 1, OffAsAWhole);
        var alsoOff = Measured(Formulas[1], 2, OffAsAWhole);
        var caffeine = Caffeine();
        caffeine.Spectrum = caffeine.Spectrum.Select(peak => new SpectrumPeak(peak.Mass * (1d + 2.8e-6), peak.Intensity)).ToList();
        var collector = new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (off, Match(off, 0.9)), (alsoOff, Match(alsoOff, 0.9)), (caffeine, Match(caffeine, 0.9))) });

        var calibrants = collector.Collect(
            new[] { Feature(1, ProtonatedMz(Formulas[0])), Feature(2, caffeine.PrecursorMz) },
            new[] { MeasuredSpectrum(Formulas[0], Ms2Shift, 0), CaffeineSpectrum(Caffeine()) });

        var library = collector.JudgeAcquiredLibraries().Single();
        Assert.AreEqual(3, library.AssignedRecordCount);
        Assert.IsTrue(library.MedianPpm > AnnotationCalibrantCollector.LibraryOffsetPpm, $"{library.MedianPpm}");
        Assert.IsTrue(library.PrecursorPeakMedianPpm > AnnotationCalibrantCollector.LibraryPrecursorOffsetPpm, $"{library.PrecursorPeakMedianPpm}");
        Assert.IsFalse(library.IsJudged);
        Assert.IsFalse(library.IsRefused);
        Assert.AreEqual("Not judged", library.Verdict);
        Assert.AreEqual(3, library.SampledRecordCount);
        Assert.AreEqual(1, library.AccurateRecordCount);
        var ms2 = calibrants.Where(c => c.MsLevel == 2).ToList();
        // At 2.8 ppm high, caffeine's 138.0662 lies within 5 ppm of the nearest of the other subformulas and is not assigned.
        Assert.AreEqual(Assess(caffeine).Subformulas.Count, ms2.Count, "the record off gives none; caffeine gives each fragment it was assigned");
        Assert.IsTrue(ms2.Count >= 2);
        Assert.IsTrue(ms2.All(c => c.PeakId == 2 && Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05));
    }

    [TestMethod]
    public void EachRecordWeighsTheSameInTheLibrarysPool() {
        // Thirty records of ten fragments about 0 ppm, and one of 500 fragments 4.5 ppm off: pooled fragment by fragment,
        // the one record would set the median.
        var records = Enumerable.Range(0, 30).Select(i => (IReadOnlyList<double>)Enumerable.Range(0, 10).Select(j => 0.2d * (j - 4.5d) + 0.01d * i).ToList()).ToList();
        records.Add(Enumerable.Repeat(4.5d, 500).ToList());

        var (median, robustSd) = AnnotationCalibrantCollector.PoolByRecord(records);

        Assert.AreEqual(0.15d, median, 0.2d);
        Assert.IsTrue(robustSd < 2d, $"{robustSd}");
        Assert.AreEqual(2d, AnnotationCalibrantCollector.PoolByRecord(new[] { (IReadOnlyList<double>)new[] { 1d }, new[] { 3d, 3d, 3d } }).MedianPpm, 1e-9,
            "two records meet halfway, however many fragments each has");
        Assert.IsTrue(double.IsNaN(AnnotationCalibrantCollector.PoolByRecord(new List<IReadOnlyList<double>>()).MedianPpm));
    }

    [TestMethod]
    public void ALargeLibraryIsJudgedFromAnEvenlySpacedSampleOfItsRecordsWithAPrecursorIon() {
        CollectionAssert.AreEqual(new[] { 0, 3, 6 }, AnnotationCalibrantCollector.EvenlySpaced(10, 3).ToArray());
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, AnnotationCalibrantCollector.EvenlySpaced(4, 10).ToArray());
        Assert.AreEqual(0, AnnotationCalibrantCollector.EvenlySpaced(0, 10).Count());

        // One record in eight has no formula and cannot be sampled.
        var records = Enumerable.Range(0, AnnotationCalibrantCollector.MaximumSampledRecords + 600)
            .Select(i => i % 8 == 7 ? WithoutFormula($"x{i}", 300d, i) : Measured(Formulas[6], i, 0d))
            .ToList();
        var collector = new AnnotationCalibrantCollector(new[] { LibraryOf("large", DataBaseSource.Msp, records) });

        var verdict = collector.JudgeAcquiredLibraries().Single();

        Assert.AreEqual(records.Count, verdict.LibraryRecordCount);
        Assert.AreEqual(AnnotationCalibrantCollector.MaximumSampledRecords, verdict.SampledRecordCount);
        Assert.AreEqual(verdict.SampledRecordCount, verdict.AccurateRecordCount);
        Assert.AreEqual("Kept", verdict.Verdict);
    }

    // Rutin, C27H30O16, and hesperidin, C28H34O15, whose [M+H]+ lies 59 ppm above rutin's, inside the window.
    private const string Rutin = "C27H30O16";
    private const string Hesperidin = "C28H34O15";

    // The deconvoluted spectrum of rutin, its product ions Ms2Shift off, with hesperidin co-eluting in the isolation
    // window and giving weaker product ions of its own.
    private static MSDecResult RutinWithHesperidin() {
        var spectrum = MeasuredSpectrum(Rutin, Ms2Shift, 0);
        foreach (var mz in ExactFragments(ProtonatedMz(Hesperidin))) {
            spectrum.Spectrum.Add(new SpectrumPeak(mz * (1d + Ms2Shift * 1e-6), 5000d));
        }
        return spectrum;
    }

    private static List<AnnotationCalibrant> CollectRutin(params CalibrationLibrary[] libraries) {
        return new AnnotationCalibrantCollector(libraries).Collect(new[] { Feature(1, ProtonatedMz(Rutin)) }, new[] { RutinWithHesperidin() });
    }

    [TestMethod]
    public void TheBestAcquiredMatchIsChosenBeforeTheGatesAndNoMatchOfOtherElementsStandsInForIt() {
        // Rutin matches best, but its record was measured 7 ppm off. Hesperidin co-elutes in the isolation window, and its
        // accurate record matches less well.
        var inaccurate = Measured(Rutin, 1, -7d);
        var other = Measured(Hesperidin, 2, 0d);
        var records = new[] { inaccurate, other };

        var calibrants = CollectRutin(LibraryOf("msp", DataBaseSource.Msp, records, (inaccurate, Match(inaccurate, 0.9)), (other, Match(other, 0.8))));
        // The same library and hesperidin's record, when hesperidin is the only match: they pass the gates, so what
        // keeps hesperidin's subformulas out above is that rutin was chosen.
        var hesperidinAlone = CollectRutin(LibraryOf("msp", DataBaseSource.Msp, records, (other, Match(other, 0.8))));

        Assert.IsFalse(Assess(inaccurate).IsAccurate);
        Assert.IsTrue(Assess(other).IsAccurate);
        Assert.AreEqual(Rutin, calibrants.Single(c => c.MsLevel == 1).ReferenceName);
        Assert.AreEqual(0, calibrants.Count(c => c.MsLevel == 2), "hesperidin's subformulas are not rutin's");
        Assert.IsTrue(hesperidinAlone.Count(c => c.MsLevel == 2 && c.ReferenceName == Hesperidin) >= Losses.Length * 3 / 4, "the library is not refused");

        // An accurate record of rutin in another library, matching less well than either, stands in for the first.
        var accurate = Measured(Rutin, 3, 0d);
        var standIn = CollectRutin(
            Library("first", DataBaseSource.Msp, (inaccurate, Match(inaccurate, 0.9)), (other, Match(other, 0.8))),
            Library("second", DataBaseSource.Msp, (accurate, Match(accurate, 0.7)))).Where(c => c.MsLevel == 2).ToList();

        Assert.IsTrue(standIn.Count >= Losses.Length * 3 / 4, $"{standIn.Count}");
        Assert.IsTrue(standIn.All(c => c.AnnotatorId == "second" && c.ReferenceName == Rutin && Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05));
    }

    [TestMethod]
    public void ABestMatchWithoutAFormulaGivesNoProductIonsAndNoMatchOfAnotherCompoundStandsInForIt() {
        // Rutin's record has no formula, so its precursor ion's elements are unknown; it matches best. Hesperidin's
        // accurate record matches less well.
        var noFormula = Measured(Rutin, 1, 0d);
        noFormula.Formula = null;
        noFormula.AdductType = null;
        var other = Measured(Hesperidin, 2, 0d);
        var accurate = Measured(Rutin, 3, 0d);

        var calibrants = CollectRutin(Library("msp", DataBaseSource.Msp, (noFormula, Match(noFormula, 0.9)), (other, Match(other, 0.8))));
        // An accurate record of rutin cannot stand in either: the record chosen gives no composition to compare it with.
        var withAccurateRutin = CollectRutin(
            Library("msp", DataBaseSource.Msp, (noFormula, Match(noFormula, 0.9)), (other, Match(other, 0.8))),
            Library("second", DataBaseSource.Msp, (accurate, Match(accurate, 0.7))));
        // A record without a formula that ties with an accurate one is a tie of an unknown composition.
        var tied = CollectRutin(Library("msp", DataBaseSource.Msp, (accurate, Match(accurate, 0.9)), (noFormula, Match(noFormula, 0.9))));
        var alone = CollectRutin(Library("msp", DataBaseSource.Msp, (accurate, Match(accurate, 0.9))));

        var ms1 = calibrants.Single(c => c.MsLevel == 1);
        Assert.AreEqual(Rutin, ms1.ReferenceName, "the precursor is still rutin's");
        Assert.AreEqual(AnnotationCalibrant.FromLibraryPrecursor, ms1.ReferenceMzSource);
        Assert.AreEqual(0, calibrants.Count(c => c.MsLevel == 2), "hesperidin's subformulas are not rutin's");
        Assert.AreEqual(0, withAccurateRutin.Count(c => c.MsLevel == 2));
        Assert.AreEqual(0, tied.Count(c => c.MsLevel == 2));
        Assert.IsTrue(alone.Count(c => c.MsLevel == 2) >= Losses.Length * 3 / 4, "without the tie, the accurate record gives them");
    }

    [TestMethod]
    public void ABestMatchWhosePrecursorMzContradictsItsFormulaFailsTheGatesAndOnlyAnAccurateRecordOfItsCompositionStandsIn() {
        // Rutin's record gives a precursor m/z 15 ppm from its formula's [M+H]+: it has no precursor ion to assign its
        // fragments from, but its formula and adduct still give the composition.
        var contradicted = Measured(Rutin, 1, 0d);
        contradicted.PrecursorMz *= 1d + 15e-6;
        var other = Measured(Hesperidin, 2, 0d);
        var accurate = Measured(Rutin, 3, 0d);

        var calibrants = CollectRutin(Library("msp", DataBaseSource.Msp, (contradicted, Match(contradicted, 0.9)), (other, Match(other, 0.8))));
        var standIn = CollectRutin(
            Library("first", DataBaseSource.Msp, (contradicted, Match(contradicted, 0.9)), (other, Match(other, 0.8))),
            Library("second", DataBaseSource.Msp, (accurate, Match(accurate, 0.7)))).Where(c => c.MsLevel == 2).ToList();

        Assert.IsNull(AnnotationCalibrantCollector.AcquiredRecord.Assess(contradicted));
        Assert.AreEqual(0, calibrants.Count(c => c.MsLevel == 2), "hesperidin's subformulas are not rutin's");
        Assert.IsFalse(calibrants.Any(c => c.ReferenceName == Hesperidin));
        Assert.IsTrue(standIn.Count >= Losses.Length * 3 / 4, $"{standIn.Count}");
        Assert.IsTrue(standIn.All(c => c.AnnotatorId == "second" && c.ReferenceName == Rutin && Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05), "at the true error");
    }

    [TestMethod]
    public void ARecordOfARefusedLibraryIsStoodInForByOneOfTheSameElementsFromAnotherLibrary() {
        // The first library reads off as a whole and is refused, though its record of rutin, 2 ppm off, is accurate and
        // matches best; the second library's record of rutin gives the product ions, and its record of hesperidin, which
        // matches better, does not.
        const string rutin = Rutin;
        const string hesperidin = Hesperidin;
        var refusedRecords = MeasuredLibrary(_ => OffAsAWhole);
        var nearRutin = Measured(rutin, 1001, 2d);
        refusedRecords.Add(nearRutin);
        var other = Measured(hesperidin, 1002, 0d);
        var soundRutin = Measured(rutin, 1003, 0d);
        var collector = new AnnotationCalibrantCollector(new[]
        {
            LibraryOf("refused", DataBaseSource.Msp, refusedRecords, (nearRutin, Match(nearRutin, 0.9))),
            Library("sound", DataBaseSource.Msp, (other, Match(other, 0.8)), (soundRutin, Match(soundRutin, 0.7))),
        });

        var ms2 = collector.Collect(new[] { Feature(1, ProtonatedMz(rutin)) }, new[] { MeasuredSpectrum(rutin, Ms2Shift, 0) }).Where(c => c.MsLevel == 2).ToList();

        Assert.IsTrue(Assess(nearRutin).IsAccurate);
        Assert.IsTrue(collector.JudgeAcquiredLibraries().Single(library => library.AnnotatorId == "refused").IsRefused);
        Assert.IsTrue(ms2.Count >= Losses.Length * 3 / 4, $"{ms2.Count}");
        Assert.IsTrue(ms2.All(c => c.AnnotatorId == "sound" && c.ReferenceName == rutin && Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05));
    }

    // A record of a compound measured as its anion, [M-H]-, its fragment m/z exact for the anion.
    private static MoleculeMsReference MeasuredAsAnion(string formula, int id) {
        var parsed = FormulaStringParcer.OrganicElementsReader(formula);
        var adduct = AdductIon.GetAdductIon("[M-H]-");
        var precursorMz = adduct.ConvertToMz(parsed.Mass);
        return new MoleculeMsReference
        {
            ScanID = id,
            Name = formula,
            InChIKey = $"{id:D14}-UHFFFAOYSA-N",
            Formula = parsed,
            AdductType = adduct,
            PrecursorMz = precursorMz,
            Spectrum = ExactFragments(precursorMz).Select((mz, i) => new SpectrumPeak(Math.Round(mz, 5), 100d - 5d * i)).ToList(),
        };
    }

    [TestMethod]
    public void AnAnionOfTheCationsElementsIsAnotherCompositionAndNeitherStandsInNorTies() {
        // Adenosine [M+H]+ is C10H14N5O4+. Its best record was measured 7 ppm off. The [M-H]- record of C10H15N5O4 has the
        // same elements, C10H14N5O4-, but its subformulas are anions', two electron masses (8 ppm at m/z 136) above the
        // cation's, and would read the product ions 8 ppm low.
        const string adenosine = "C10H13N5O4";
        var inaccurate = Measured(adenosine, 1, -7d);
        var anion = MeasuredAsAnion("C10H15N5O4", 2);
        var accurate = Measured(adenosine, 3, 0d);
        var features = new[] { Feature(1, ProtonatedMz(adenosine)) };
        var spectra = new[] { MeasuredSpectrum(adenosine, Ms2Shift, 0) };

        var standIn = new AnnotationCalibrantCollector(new[]
        {
            Library("positive", DataBaseSource.Msp, (inaccurate, Match(inaccurate, 0.9))),
            Library("negative", DataBaseSource.Msp, (anion, Match(anion, 0.7))),
        }).Collect(features, spectra);
        var tie = new AnnotationCalibrantCollector(new[]
        {
            Library("negative", DataBaseSource.Msp, (anion, Match(anion, 0.9))),
            Library("positive", DataBaseSource.Msp, (accurate, Match(accurate, 0.9))),
        }).Collect(features, spectra);
        var control = new AnnotationCalibrantCollector(new[] { Library("positive", DataBaseSource.Msp, (accurate, Match(accurate, 0.9))) }).Collect(features, spectra);

        Assert.IsTrue(Assess(anion).IsAccurate);
        Assert.IsFalse(Assess(inaccurate).IsAccurate);
        Assert.AreEqual(0, standIn.Count(c => c.MsLevel == 2), "the anion does not stand in for the cation");
        Assert.AreEqual(0, tie.Count(c => c.MsLevel == 2), "an anion and a cation of the same elements tie as different compositions");
        Assert.IsTrue(control.Where(c => c.MsLevel == 2).All(c => Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05) && control.Any(c => c.MsLevel == 2));
    }

    [TestMethod]
    public void ARecordWhoseAdductCannotBeReadGivesNoProductIonsAndTheRestOfItsLibraryIsJudged() {
        // The library is recorded 25 ppm off, with its precursor-ion peaks, so it is refused. One record's adduct holds a
        // count beyond the range of an integer.
        var unreadable = Measured(Formulas[0], 1, 0d);
        unreadable.AdductType = AdductIon.GetAdductIon("[M+99999999999H]+");
        var records = MeasuredLibrary(_ => 25d);
        records.Insert(0, unreadable);
        var collector = new AnnotationCalibrantCollector(new[] { LibraryOf("inhouse", DataBaseSource.Msp, records, (unreadable, Match(unreadable, 0.9))) });

        var calibrants = collector.Collect(new[] { Feature(1, ProtonatedMz(Formulas[0])) }, new[] { MeasuredSpectrum(Formulas[0], Ms2Shift, 0) });
        var verdict = collector.JudgeAcquiredLibraries().Single();

        Assert.AreEqual(0, calibrants.Count(c => c.MsLevel == 2));
        Assert.AreEqual("Refused", verdict.Verdict, verdict.Reason);
        Assert.AreEqual(records.Count - 1, verdict.SampledRecordCount, "the unreadable record is left out of the sample");
    }

    [TestMethod]
    public void ALibraryIsJudgedByItsOffsetsAndNotByTheScatterOfItsFragments() {
        // A sound Q-TOF library is unbiased, but its fragments scatter by more than 5 ppm (robust SD); libraries 4 ppm off
        // give few wrong subformulas, and libraries 6 ppm off more.
        static AcquiredLibraryAccuracy Verdict(double medianPpm, double robustSdPpm, double precursorPeakMedianPpm) =>
            new AcquiredLibraryAccuracy("library", DataBaseSource.Msp, 10000, 2000, 1500, 800, 20000, medianPpm, robustSdPpm, 500, precursorPeakMedianPpm);

        Assert.AreEqual("Kept", Verdict(-0.2d, 8d, 0.2d).Verdict, "the scatter is reported, not judged");
        Assert.AreEqual("Kept", Verdict(4d, 4d, 4d).Verdict);
        Assert.AreEqual("Kept", Verdict(-4d, 4d, -4d).Verdict);
        Assert.AreEqual("Refused", Verdict(6d, 4d, 0d).Verdict);
        Assert.AreEqual("Refused", Verdict(0d, 4d, -6d).Verdict);
    }

    [TestMethod]
    public void ARecordOfTensOfThousandsOfPeaksIsAssessedQuickly() {
        // Some records of the public MS-DIAL MS/MS libraries hold about 20,000 peaks, most of them noise, and this one twice
        // as many; looking for each one's 13C parent among all the others would take seconds a record.
        var record = Measured(Formulas[6], 1, 0d);
        var random = new Random(1);
        record.Spectrum.AddRange(Enumerable.Range(0, 40000).Select(_ => new SpectrumPeak(50d + 300d * random.NextDouble(), 1d + random.NextDouble())));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var assessed = Assess(record);

        Assert.IsTrue(watch.Elapsed.TotalSeconds < 5d, $"{watch.Elapsed.TotalSeconds} s");
        Assert.IsTrue(assessed.Subformulas.Count > 0);
    }

    [TestMethod]
    public void AProductIonThatSeveralFeaturesShareInOneRawScanIsKeptOnceWithTheHighestScore() {
        // PE 16:0_18:2 and PE 16:0_18:1 in one SWATH window: both deconvoluted spectra carry the raw scan's palmitate ion.
        var pe182 = GeneratedLipid();
        var pe181Formula = FormulaStringParcer.OrganicElementsReader("C39H76NO8P");
        var adduct = AdductIon.GetAdductIon("[M-H]-");
        var pe181 = new MoleculeMsReference
        {
            ScanID = 12,
            Name = "PE 16:0_18:1",
            CompoundClass = "PE",
            IonMode = IonMode.Negative,
            Formula = pe181Formula,
            AdductType = adduct,
            PrecursorMz = adduct.ConvertToMz(pe181Formula.Mass),
            Spectrum = new List<SpectrumPeak> { new SpectrumPeak(255.23295, 100d), new SpectrumPeak(281.24860, 80d) },
        };
        MSDecResult SpectrumOf(MoleculeMsReference lipid, int rawSpectrumId) {
            var result = new MSDecResult { RawSpectrumID = rawSpectrumId };
            foreach (var fragment in lipid.Spectrum) {
                result.Spectrum.Add(new SpectrumPeak(fragment.Mass * (1d + Ms2Shift * 1e-6), 100d * fragment.Intensity));
            }
            return result;
        }
        var collector = new AnnotationCalibrantCollector(new[] { Library("insilico", DataBaseSource.PredictedMsp, (pe182, Match(pe182, 0.9)), (pe181, Match(pe181, 0.8))) });

        var calibrants = collector.Collect(
            new[] { Feature(1, pe181.PrecursorMz), Feature(2, pe182.PrecursorMz), Feature(3, pe182.PrecursorMz) },
            new[] { SpectrumOf(pe181, 5), SpectrumOf(pe182, 5), SpectrumOf(pe182, 6) });

        var palmitate = calibrants.Where(c => c.MsLevel == 2 && Math.Abs(c.ReferenceMz - 255.23295) < 1e-6).ToList();
        CollectionAssert.AreEquivalent(new[] { 2, 3 }, palmitate.Select(c => c.PeakId).ToArray(), "once in scan 5, for the better match, and once in scan 6");
        Assert.AreEqual(1, calibrants.Count(c => c.MsLevel == 2 && c.PeakId == 1), "PE 16:0_18:1 keeps its own oleate ion");
        Assert.AreEqual(2, calibrants.Count(c => c.MsLevel == 2 && c.ReferenceMz > 400d), "the lyso ion of the two features read from two scans");
        Assert.AreEqual(3, calibrants.Count(c => c.MsLevel == 1), "precursors are not merged");
    }

    [TestMethod]
    public void AProductIonThatSeveralFeaturesShareInOneRawScanIsKeptOnceAgainstSubformulasToo() {
        // Kaempferol 3-rutinoside and 3-glucoside in one window share the aglycone ion and the ion of the glucoside.
        var aglycone = 15 * C + 11 * H + 6 * O - Electron;
        var glucoside = 21 * C + 21 * H + 11 * O - Electron;
        var rutinoside = 27 * C + 31 * H + 15 * O - Electron;
        MoleculeMsReference Record(string name, string formula, int id, params double[] fragments) {
            var parsed = FormulaStringParcer.OrganicElementsReader(formula);
            return new MoleculeMsReference
            {
                ScanID = id,
                Name = name,
                InChIKey = $"{id:D14}-UHFFFAOYSA-N",
                Formula = parsed,
                AdductType = AdductIon.GetAdductIon("[M+H]+"),
                PrecursorMz = ProtonatedMz(formula),
                Spectrum = fragments.Select((mz, i) => new SpectrumPeak(Math.Round(mz, 5), 100d - 10d * i)).ToList(),
            };
        }
        var k3r = Record("Kaempferol 3-rutinoside", "C27H30O15", 1, aglycone, glucoside, rutinoside);
        var k3g = Record("Kaempferol 3-glucoside", "C21H20O11", 2, aglycone, glucoside);
        MSDecResult SpectrumOf(params double[] fragments) {
            var result = new MSDecResult { RawSpectrumID = 5 };
            foreach (var (mz, i) in fragments.Select((mz, i) => (mz, i))) {
                result.Spectrum.Add(new SpectrumPeak(mz * (1d + Ms2Shift * 1e-6), 1e4 * (10 - i)));
            }
            return result;
        }
        var collector = new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (k3r, Match(k3r, 0.8)), (k3g, Match(k3g, 0.9))) });

        var ms2 = collector.Collect(new[] { Feature(1, rutinoside), Feature(2, glucoside) }, new[] { SpectrumOf(aglycone, glucoside, rutinoside), SpectrumOf(aglycone, glucoside) })
            .Where(c => c.MsLevel == 2).ToList();

        Assert.IsTrue(ms2.All(c => c.ReferenceMzSource == AnnotationCalibrant.FromFragmentFormula));
        Assert.AreEqual(1, ms2.Count(c => Math.Abs(c.ReferenceMz - aglycone) < 1e-6));
        Assert.AreEqual(1, ms2.Count(c => Math.Abs(c.ReferenceMz - glucoside) < 1e-6));
        Assert.IsTrue(ms2.Where(c => c.ReferenceMz < 500d).All(c => c.PeakId == 2), "the glucoside's spectrum scored higher");
        Assert.AreEqual(1, ms2.Count(c => c.PeakId == 1), "the rutinoside keeps its own precursor ion");
        Assert.IsTrue(ms2.All(c => Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05));
    }

    // Kaempferol 3-glucoside, [M-H]-: the aglycone ion Y0- and the radical ion one hydrogen lighter that flavonol
    // glycosides give beside it.
    private const double Y0 = 15 * C + 9 * H + 6 * O + Electron;
    private const double Radical = 15 * C + 8 * H + 6 * O + Electron;
    private const double B = 13 * C + 7 * H + 4 * O + Electron;
    private const double DeprotonatedGlucoside = 21 * C + 19 * H + 11 * O + Electron;

    private static MoleculeMsReference KaempferolGlucoside(params (double Mz, double Intensity)[] fragments) {
        var formula = FormulaStringParcer.OrganicElementsReader("C21H20O11");
        var adduct = AdductIon.GetAdductIon("[M-H]-");
        return new MoleculeMsReference
        {
            ScanID = 21,
            Name = "Kaempferol 3-glucoside",
            InChIKey = "JPUKWEQWGBDDQB-QSOFNFLRSA-N",
            IonMode = IonMode.Negative,
            Formula = formula,
            AdductType = adduct,
            PrecursorMz = adduct.ConvertToMz(formula.Mass),
            Spectrum = fragments.Select(fragment => new SpectrumPeak(Math.Round(fragment.Mz, 5), fragment.Intensity)).ToList(),
        };
    }

    [TestMethod]
    public void ALibraryFragmentOneHydrogenAboveAStrongerOneIsAssignedButOneCarbon13AboveIsNot() {
        var isotopeOfTheRadical = Radical + 1.0033548378d;
        var record = Assess(KaempferolGlucoside((Radical, 100d), (Y0, 40d), (isotopeOfTheRadical, 15d), (DeprotonatedGlucoside, 30d)));

        Assert.IsTrue(record.Subformulas.ContainsKey(Math.Round(Y0, 5)), "0.0045 Da from one 13C above the radical: a fragment of its own");
        Assert.AreEqual(Y0, record.Subformulas[Math.Round(Y0, 5)], 1e-6);
        Assert.IsTrue(record.Subformulas.ContainsKey(Math.Round(Radical, 5)));
        Assert.IsFalse(record.Subformulas.ContainsKey(Math.Round(isotopeOfTheRadical, 5)), "the radical's isotope");
    }

    [TestMethod]
    public void APeakNearTheM1IsotopeOfAnIonOneHydrogenLighterIsLeftOutAgainstASubformula() {
        var record = KaempferolGlucoside((Y0, 100d), (B, 40d), (DeprotonatedGlucoside, 30d));
        var shift = 1d + Ms2Shift * 1e-6;
        var spectrum = new MSDecResult { RawSpectrumID = 1 };
        spectrum.Spectrum.Add(new SpectrumPeak(B * shift, 400d));
        spectrum.Spectrum.Add(new SpectrumPeak(Y0 * shift, 1000d));
        spectrum.Spectrum.Add(new SpectrumPeak(DeprotonatedGlucoside * shift, 300d));
        // The raw scan, where the radical ion is as strong as it was in this sample, or weak.
        List<RawSpectrum> RawScans(double radicalIntensity) => new List<RawSpectrum>
        {
            new RawSpectrum { Index = 0, MsLevel = 1, Spectrum = new[] { new RawPeakElement { Mz = DeprotonatedGlucoside, Intensity = 1e5 } } },
            new RawSpectrum
            {
                Index = 1,
                MsLevel = 2,
                Spectrum = spectrum.Spectrum.Select(peak => new RawPeakElement { Mz = peak.Mass, Intensity = peak.Intensity })
                    .Append(new RawPeakElement { Mz = Radical * shift, Intensity = radicalIntensity })
                    .OrderBy(peak => peak.Mz).ToArray(),
            },
        };
        var collector = new AnnotationCalibrantCollector(new[] { Library("msp", DataBaseSource.Msp, (record, Match(record, 0.9))) });
        var feature = Feature(1, record.PrecursorMz);

        var strongRadical = collector.Collect(new[] { feature }, new[] { spectrum }, RawScans(800d)).Where(c => c.MsLevel == 2).ToList();
        var weakRadical = collector.Collect(new[] { feature }, new[] { spectrum }, RawScans(300d)).Where(c => c.MsLevel == 2).ToList();
        var noRawScan = collector.Collect(new[] { feature }, new[] { spectrum }).Where(c => c.MsLevel == 2).ToList();

        Assert.AreEqual(2, strongRadical.Count);
        Assert.IsFalse(strongRadical.Any(c => Math.Abs(c.ReferenceMz - Y0) < 1e-6), "the radical's 13C isotope, 16 ppm below, is not resolved from it");
        Assert.AreEqual(3, weakRadical.Count);
        Assert.AreEqual(3, noRawScan.Count, "the deconvoluted spectrum has no ion below it");
        Assert.IsTrue(weakRadical.All(c => Math.Abs(c.ErrorPpm - Ms2Shift) < 0.05));
        // A library with computed fragments is paired as before.
        var raw = RawScans(800d)[1].Spectrum;
        Assert.AreEqual(3, AnnotationCalibrantCollector.PairFragments(spectrum.Spectrum.OrderBy(peak => peak.Mass).ToArray(), record.Spectrum, 100d, raw).Count);
    }

    [TestMethod]
    public void TheM1CheckLooksOneCarbon13ToOneHydrogenBelowForAnIonHalfAsIntense() {
        var peak = new SpectrumPeak(Y0, 1000d);
        SpectrumPeak[] With(double distance, double intensity) => new[] { new SpectrumPeak(Y0 - distance, intensity), peak };

        Assert.IsTrue(AnnotationCalibrantCollector.MayHoldTheM1IsotopeOfALighterIon(peak, With(1.0078250, 500d), null), "one hydrogen lighter, half as intense");
        Assert.IsFalse(AnnotationCalibrantCollector.MayHoldTheM1IsotopeOfALighterIon(peak, With(1.0078250, 490d), null));
        Assert.IsTrue(AnnotationCalibrantCollector.MayHoldTheM1IsotopeOfALighterIon(peak, With(1.0033548, 600d), null), "one 13C lighter: the peak may be its isotope");
        Assert.IsFalse(AnnotationCalibrantCollector.MayHoldTheM1IsotopeOfALighterIon(peak, With(1.0025, 5000d), null));
        Assert.IsFalse(AnnotationCalibrantCollector.MayHoldTheM1IsotopeOfALighterIon(peak, With(1.0090, 5000d), null));
        Assert.IsFalse(AnnotationCalibrantCollector.MayHoldTheM1IsotopeOfALighterIon(peak, new[] { peak }, null));

        var raw = new[] { new RawPeakElement { Mz = Y0 - 1.0078250, Intensity = 600d }, new RawPeakElement { Mz = Y0, Intensity = 1000d } };
        Assert.IsTrue(AnnotationCalibrantCollector.MayHoldTheM1IsotopeOfALighterIon(peak, new[] { peak }, raw), "the raw scan is read when it is given");
        Assert.IsFalse(AnnotationCalibrantCollector.MayHoldTheM1IsotopeOfALighterIon(peak, With(1.0078250, 5000d), new[] { new RawPeakElement { Mz = Y0, Intensity = 1000d } }));
    }

    private sealed class FakeAnnotator : IAnnotator<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult>
    {
        private readonly (MoleculeMsReference Reference, MsScanMatchResult Result)[] _candidates;

        public FakeAnnotator(string id, IEnumerable<(MoleculeMsReference, MsScanMatchResult)> candidates) {
            Id = id;
            _candidates = candidates.ToArray();
        }

        public List<IAnnotationQuery<MsScanMatchResult>> Queries { get; } = new List<IAnnotationQuery<MsScanMatchResult>>();

        public string Id { get; }

        public int Priority => 1;

        public string Key => Id;

        // As LcmsMspAnnotator searches: the records within the query's MS1 tolerance of the feature.
        public List<MsScanMatchResult> FindCandidates(IAnnotationQuery<MsScanMatchResult> query) {
            Queries.Add(query);
            var tolerance = MolecularFormulaUtility.FixMassTolerance(query.Parameter.Ms1Tolerance, query.Property.PrecursorMz);
            return _candidates.Where(candidate => Math.Abs(candidate.Reference.PrecursorMz - query.Property.PrecursorMz) <= tolerance).Select(candidate => candidate.Result).ToList();
        }

        public MoleculeMsReference Refer(MsScanMatchResult result) => _candidates.First(candidate => ReferenceEquals(candidate.Result, result)).Reference;

        public MsScanMatchResult SelectTopHit(IEnumerable<MsScanMatchResult> results) => throw new NotSupportedException();

        public List<MsScanMatchResult> FilterByThreshold(IEnumerable<MsScanMatchResult> results) => throw new NotSupportedException();

        public List<MsScanMatchResult> SelectReferenceMatchResults(IEnumerable<MsScanMatchResult> results) => throw new NotSupportedException();

        public bool IsReferenceMatched(MsScanMatchResult result) => throw new NotSupportedException();

        public bool IsAnnotationSuggested(MsScanMatchResult result) => throw new NotSupportedException();
    }
}
