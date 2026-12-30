using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using Ion = (double Mz, int Carbon);

namespace CompMs.Common.Lipidomics.Tests;

/// <summary>
/// The MS/MS spectrum of the M+2 isotope of a lipid holds the fragments of that lipid with none, one or two 13C. It
/// must not name another lipid, such as the one with one double bond less. All spectra are calculated from elemental compositions.
/// </summary>
[TestClass]
public class IsotopeFragmentTests
{
    private const double C = 12d, H = 1.00782503207, N = 14.0030740048, O = 15.99491461956, P = 30.97376163, Electron = 0.00054857990946;
    private const double C13 = 1.0033548378;

    [DataTestMethod]
    [DataRow("TG 18:0_18:1_18:1", "TG 18:1_18:1_18:1")]
    [DataRow("TG 16:0_18:0_18:1", "TG 16:0_18:1_18:1")]
    [DataRow("TG 16:0_18:1_18:1", "TG 16:0_18:1_18:2")]
    [DataRow("TG 16:0_16:0_18:0", "TG 16:0_16:0_18:1")]
    [DataRow("DG 18:0_18:1", "DG 18:1_18:1")]
    [DataRow("DG 16:0_18:1", "DG 16:0_18:2")]
    public void IsotopesOfTheLipidWithOneMoreDoubleBondDoNotNameALipid(string name, string source) {
        var own = Isolate(Fragments(name), Precursor(name), 0);
        var isotope = Isolate(Fragments(source), Precursor(source), 2);

        Assert.AreEqual(name, Annotate(name, own)?.LipidName, "The spectrum of the lipid itself names it.");
        Assert.IsNull(Annotate(name, isotope), "Isotopes of another lipid.");
    }

    [DataTestMethod]
    [DataRow(.1, false)]
    [DataRow(.5, false)]
    [DataRow(3d, true)]
    public void WeakLinesOfOtherChainsDoNotNameASpectrumOfIsotopes(double height, bool named) {
        // Lines that agree with some chains of the lipid decide only when they are the main lines of the spectrum.
        const string name = "TG 16:0_17:0_21:2", source = "TG 18:0_18:1_18:2";
        var own = Isolate(Fragments(name), Precursor(name), 0);
        var isotope = Isolate(Fragments(source), Precursor(source), 2);
        var weak = own.Select(peak => new SpectrumPeak { Mass = peak.Mass, Intensity = peak.Intensity / own.Max(p => p.Intensity) * isotope.Max(p => p.Intensity) * height });

        Assert.AreEqual(name, Annotate(name, own)?.LipidName);
        Assert.AreEqual(named ? name : null, Annotate(name, Centroid(isotope.Concat(weak)))?.LipidName);
    }

    [TestMethod]
    public void TheUnlabelledFragmentsOfAnotherLipidDoNotNameOneOfItsChains() {
        // The only ion that the name of a cholesteryl ester needs is that of the sterol. It is there as well when the
        // precursor ion is the M+2 isotope of another ester, but then lower than its isotopes with one and two 13C.
        const string name = "CE 20:2";
        var (precursor, sterol) = (Precursor(name), Fragments(name));

        Assert.IsNotNull(Annotate(name, Isolate(sterol, precursor, 0)));
        Assert.IsNotNull(Annotate(name, Enumerable.Range(0, 3).SelectMany(n => Isolate(sterol, precursor, n, natural: true)).ToList()));
        Assert.IsNull(Annotate(name, Isolate(sterol, precursor, 2)));
    }

    [TestMethod]
    public void IsotopesOfAFattyAcidDoNotProveTheSaturatedChain() {
        const string name = "PE 18:0_18:1", source = "PE 18:1_18:1";

        Assert.AreEqual(name, Annotate(name, Isolate(Fragments(name), Precursor(name), 0))?.LipidName);
        Assert.AreNotEqual(name, Annotate(name, Isolate(Fragments(source), Precursor(source), 2))?.LipidName);
    }

    [DataTestMethod]
    [DataRow(-5d)]
    [DataRow(-3d)]
    [DataRow(3d)]
    public void ACommonMassErrorOfTheSpectrumDoesNotHideTheIsotopes(double ppm) {
        const string name = "TG 18:0_18:1_18:1", source = "TG 18:1_18:1_18:1";

        Assert.AreEqual(name, Annotate(name, Shift(Isolate(Fragments(name), Precursor(name), 0), ppm))?.LipidName);
        Assert.IsNull(Annotate(name, Shift(Isolate(Fragments(source), Precursor(source), 2), ppm)));
    }

    [DataTestMethod]
    [DataRow(-20d)]
    [DataRow(-15d)]
    [DataRow(-10d)]
    [DataRow(-5d)]
    [DataRow(0d)]
    [DataRow(5d)]
    [DataRow(10d)]
    [DataRow(20d)]
    public void AWideIsolationWindowDoesNotTakeTheNameAway(double ppm) {
        // The window lets the ion through with all its isotopes and, just as strong, those of the lipid with one more
        // double bond, whose M+1 fragments are the lines one unit below the fragments of the named lipid.
        const string name = "TG 18:0_18:1_18:1", neighbor = "TG 18:1_18:1_18:1";
        var spectrum = Enumerable.Range(0, 3).SelectMany(n => Isolate(Fragments(name), Precursor(name), n, natural: true))
            .Concat(Enumerable.Range(0, 3).SelectMany(n => Isolate(Fragments(neighbor), Precursor(neighbor), n, natural: true)));

        Assert.AreEqual(name, Annotate(name, Shift(Centroid(spectrum), ppm))?.LipidName);
    }

    [TestMethod]
    public void SpectraWithLargeMassErrorsAreJudgedAsBefore() {
        // With errors far above the 8.9 mDa between both readings the spectrum cannot tell them apart.
        const string name = "TG 18:0_18:1_18:1", source = "TG 18:1_18:1_18:1";
        var isotope = Isolate(Fragments(source), Precursor(source), 2);
        var errors = new[] { 90d, -80d, 70d, -100d, 60d, -90d };
        var spectrum = isotope.Select((peak, i) => new SpectrumPeak { Mass = peak.Mass + errors[i % errors.Length] / 1000d, Intensity = peak.Intensity }).ToList();

        Assert.AreEqual(name, Annotate(name, spectrum, tolerance: .25)?.LipidName);
    }

    [TestMethod]
    public void AnIsotopeNeedsTheLineWithASingleC13() {
        const string name = "TG 18:0_18:1_18:1", source = "TG 18:1_18:1_18:1";
        var fragments = Fragments(source);
        var withoutSingle = Isolate(fragments, Precursor(source), 2)
            .Where(peak => !fragments.Any(fragment => Math.Abs(peak.Mass - fragment.Mz - C13) < .001)).ToList();

        Assert.AreEqual(name, Annotate(name, withoutSingle)?.LipidName);
    }

    private static LipidMolecule Annotate(string name, List<SpectrumPeak> spectrum, double tolerance = .025) {
        var lipidClass = name.Substring(0, 2);
        var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(name, lipidClass);
        molecule.Adduct = AdductIon.GetAdductIon(lipidClass == "PE" ? "[M-H]-" : "[M+NH4]+");
        molecule.Mz = (float)Precursor(name).Mz;
        var highest = spectrum.Max(peak => peak.Intensity);
        var scan = new MSScanProperty {
            PrecursorMz = molecule.Mz,
            IonMode = lipidClass == "PE" ? IonMode.Negative : IonMode.Positive,
            Spectrum = spectrum.Select(peak => new SpectrumPeak { Mass = peak.Mass, Intensity = peak.Intensity / highest * 100 }).ToList(),
        };
        return MsScanMatching.GetLipidMoleculeAnnotationResult(scan, molecule, tolerance);
    }

    private static (int Carbon, int DoubleBond)[] Chains(string name) =>
        name.Substring(3).Split('_').Select(chain => chain.Split(':')).Select(pair => (int.Parse(pair[0]), int.Parse(pair[1]))).ToArray();

    private static double FattyAcid((int Carbon, int DoubleBond) chain) =>
        chain.Carbon * C + 2 * (chain.Carbon - chain.DoubleBond) * H + 2 * O;

    private static Ion Precursor(string name) {
        var chains = Chains(name);
        if (name.StartsWith("CE")) {
            return (27 * C + 46 * H + O + chains.Sum(FattyAcid) - 2 * H - O + N + 4 * H - Electron, 27 + chains[0].Carbon);
        }
        var carbon = chains.Sum(chain => chain.Carbon) + (name.StartsWith("PE") ? 5 : 3);
        var esters = chains.Sum(FattyAcid) - chains.Length * (2 * H + O);
        return name.StartsWith("PE")
            ? (5 * C + 14 * H + N + 6 * O + P + esters - H + Electron, carbon)
            : (3 * C + 8 * H + 3 * O + esters + N + 4 * H - Electron, carbon);
    }

    // The sterol of a CE; the fatty acids of a PE in the negative mode; the ions that remain after the loss of NH3 and a fatty acid of a DG or
    // a TG in the positive mode.
    private static Ion[] Fragments(string name) {
        var chains = Chains(name).Distinct();
        var precursor = Precursor(name);
        if (name.StartsWith("CE")) {
            return new Ion[] { (27 * C + 45 * H - Electron, 27) };
        }
        if (name.StartsWith("PE")) {
            return chains.Select(chain => (FattyAcid(chain) - H + Electron, chain.Carbon)).ToArray();
        }
        return chains.Select(chain => (precursor.Mz - N - 3 * H - FattyAcid(chain), precursor.Carbon - chain.Carbon)).ToArray();
    }

    // Fragments of the isotope of the precursor ion with the given number of 13C atoms, spread at random.
    private static List<SpectrumPeak> Isolate(Ion[] fragments, Ion precursor, int heavy, bool natural = false) {
        var share = natural ? Binomial(precursor.Carbon, heavy) * Math.Pow(.0107 / .9893, heavy) : 1d;
        return fragments.SelectMany(fragment => Enumerable.Range(0, heavy + 1).Select(n => new SpectrumPeak {
            Mass = fragment.Mz + n * C13,
            Intensity = 1000 * share * Binomial(fragment.Carbon, n) * Binomial(precursor.Carbon - fragment.Carbon, heavy - n) / Binomial(precursor.Carbon, heavy),
        })).OrderBy(peak => peak.Mass).ToList();
    }

    // Lines that lie closer together than 15 mDa are not resolved and give one line at their center of gravity.
    private static List<SpectrumPeak> Centroid(IEnumerable<SpectrumPeak> peaks) {
        var merged = new List<SpectrumPeak>();
        foreach (var peak in peaks.OrderBy(peak => peak.Mass)) {
            var last = merged.LastOrDefault();
            if (last != null && peak.Mass - last.Mass < .015) {
                last.Mass = (last.Mass * last.Intensity + peak.Mass * peak.Intensity) / (last.Intensity + peak.Intensity);
                last.Intensity += peak.Intensity;
            }
            else {
                merged.Add(new SpectrumPeak { Mass = peak.Mass, Intensity = peak.Intensity });
            }
        }
        return merged;
    }

    private static List<SpectrumPeak> Shift(List<SpectrumPeak> spectrum, double ppm) =>
        spectrum.Select(peak => new SpectrumPeak { Mass = peak.Mass * (1 + ppm / 1e6), Intensity = peak.Intensity }).ToList();

    private static double Binomial(int n, int k) =>
        Enumerable.Range(1, k).Aggregate(1d, (product, i) => product * (n - k + i) / i);
}
