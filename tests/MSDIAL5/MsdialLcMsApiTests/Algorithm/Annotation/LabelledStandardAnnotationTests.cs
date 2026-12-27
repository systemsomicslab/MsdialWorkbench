using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Annotation.Tests;

/// <summary>
/// A labelled standard against a natural lipid in the same precursor window.
/// </summary>
/// <remarks>
/// PG 15:0_18:1(d7) and PE O-22:3_15:0 are 13.5 mDa (18 ppm) apart as [M-H]- and share the fatty acid 15:0. The
/// default window is 20 ppm at this m/z, and the ether PE rule asks only for the fatty acid ion and for the ion left
/// when that acyl chain is lost, so it accepts the spectrum of the PG. Which name is given is then a matter of score.
/// All masses here are calculated from the formulas.
/// </remarks>
[TestClass()]
public class LabelledStandardAnnotationTests
{
    private const double C = 12d, H = 1.00782503207, D = 2.01410177785, N = 14.0030740048, O = 15.99491461956, P = 30.97376163, Electron = 0.00054857991;

    private static readonly double LabelledPG = Ion(c: 39, h: 67, d: 7, o: 10, p: 1);
    private static readonly double EtherPE = Ion(c: 42, h: 79, n: 1, o: 7, p: 1);
    private static readonly double FattyAcid15_0 = Ion(c: 15, h: 29, o: 2);
    private static readonly double Ketene15_0 = 15 * C + 28 * H + O;
    private static readonly double Acid15_0 = 15 * C + 30 * H + 2 * O;

    [TestMethod()]
    public void ALabelledPGIsNotNamedAsAnEtherPE() {
        var annotator = CreateAnnotator(out var parameter);

        var candidates = Find(annotator, parameter, LabelledPG, LabelledPGProductIons());

        CollectionAssert.AreEquivalent(
            new[] { "PG 33:1(d7)|PG 15:0_18:1(d7)", "PE O-37:3|PE O-22:3_15:0" },
            candidates.Where(annotator.IsReferenceMatched).Select(r => r.Name).ToArray(),
            "both must be reference matched, or the score does not decide and this test says nothing");
        Assert.AreEqual("PG 33:1(d7)|PG 15:0_18:1(d7)", annotator.SelectTopHit(candidates).Name);
    }

    [TestMethod()]
    public void AnEtherPEKeepsItsNameBesideTheLabelledPG() {
        var annotator = CreateAnnotator(out var parameter);

        var candidates = Find(annotator, parameter, EtherPE, EtherPEProductIons());

        Assert.AreEqual("PE O-37:3|PE O-22:3_15:0", annotator.SelectTopHit(candidates).Name);
    }

    private static LcmsMspAnnotator CreateAnnotator(out MsRefSearchParameterBase parameter) {
        var database = new MoleculeDataBase(new List<MoleculeMsReference>
        {
            new() {
                ScanID = 0,
                Name = "PG 33:1(d7)|PG 15:0_18:1(d7)",
                CompoundClass = "PG",
                Comment = "SPLASH",
                InChIKey = "LABELLED",
                AdductType = AdductIon.GetAdductIon("[M-H]-"),
                IonMode = IonMode.Negative,
                PrecursorMz = LabelledPG,
                Spectrum = LabelledPGProductIons(),
            },
            new() {
                ScanID = 1,
                Name = "PE O-22:3_15:0",
                CompoundClass = "EtherPE",
                InChIKey = "ETHER",
                AdductType = AdductIon.GetAdductIon("[M-H]-"),
                IonMode = IonMode.Negative,
                PrecursorMz = EtherPE,
                Spectrum = EtherPEProductIons(),
            },
        }, "LBM", DataBaseSource.Lbm, SourceType.MspDB, "LBM");
        parameter = new MsRefSearchParameterBase();
        return new LcmsMspAnnotator(database, parameter, TargetOmics.Lipidomics, "LBM", 1);
    }

    private static List<MsScanMatchResult> Find(LcmsMspAnnotator annotator, MsRefSearchParameterBase parameter, double precursorMz, List<SpectrumPeak> productIons) {
        var peak = new ChromatogramPeakFeature
        {
            PrecursorMz = precursorMz,
            IonMode = IonMode.Negative,
            ChromXs = new ChromXs(5, ChromXType.RT, ChromXUnit.Min),
            Spectrum = productIons,
        };
        return annotator.FindCandidates(new AnnotationQuery(peak, peak, null, null, parameter, annotator, ignoreIsotopicPeak: false));
    }

    private static List<SpectrumPeak> LabelledPGProductIons() => Spectrum(
        (Ion(c: 3, h: 6, o: 5, p: 1), 40),          // glycerol phosphate less water
        (Ion(c: 3, h: 8, o: 6, p: 1), 20),          // glycerol phosphate
        (Ion(c: 6, h: 12, o: 7, p: 1), 10),         // head group with the glycerol of both chains
        (FattyAcid15_0, 400),
        (Ion(c: 18, h: 26, d: 7, o: 2), 1000),      // fatty acid 18:1(d7)
        (LabelledPG - Acid15_0, 10),
        (LabelledPG - Ketene15_0, 10),
        (LabelledPG, 500));

    private static List<SpectrumPeak> EtherPEProductIons() => Spectrum(
        (Ion(c: 2, h: 7, n: 1, o: 4, p: 1), 20),    // phosphoethanolamine
        (Ion(c: 5, h: 11, n: 1, o: 5, p: 1), 50),   // glycerophosphoethanolamine less water
        (FattyAcid15_0, 1000),
        (EtherPE - Acid15_0, 100),
        (EtherPE - Ketene15_0, 200),
        (EtherPE, 500));

    private static double Ion(int c, int h, int o, int d = 0, int n = 0, int p = 0)
        => c * C + h * H + d * D + n * N + o * O + p * P + Electron;

    private static List<SpectrumPeak> Spectrum(params (double Mz, double Intensity)[] peaks)
        => peaks.OrderBy(peak => peak.Mz).Select(peak => new SpectrumPeak { Mass = peak.Mz, Intensity = peak.Intensity }).ToList();
}
