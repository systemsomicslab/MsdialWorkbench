using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm;

/// <summary>The thresholds of <see cref="InSourceFragmentDetector"/>. The reasons for the defaults are in docs/in-source-fragment-tag.md.</summary>
public sealed class InSourceFragmentCriteria
{
    /// <summary>Tolerance (Da) of an adduct or multimer relation between two MS1 ions; 5 ppm where that is wider.</summary>
    public double IonRelationTolerance { get; set; } = 0.005;
    /// <summary>Tolerance (Da) of a neutral loss between two MS1 ions; 5 ppm where that is wider.</summary>
    public double NeutralLossTolerance { get; set; } = 0.003;
    /// <summary>Tolerance (Da) between the ion and the product ion it is compared with; 15 ppm where that is wider.</summary>
    public double ProductIonTolerance { get; set; } = 0.005;
    /// <summary>The smallest Pearson correlation of two chromatographic peaks that are taken as coeluting.</summary>
    public double MinimumPeakShapeCorrelation { get; set; } = 0.8;
    /// <summary>
    /// The smallest correlation of an ion and its parent for a loss that is not a common one. Nearly every mass difference
    /// above 60 Da has a formula, so that it says little about the relation of the two ions, and the peaks have to say more.
    /// </summary>
    public double MinimumPeakShapeCorrelationOfUncommonLoss { get; set; } = 0.9;
    /// <summary>
    /// The largest mean height of the two peak edges, relative to the top, for a loss that is not a common one. Ripples of
    /// a background, which rise and fall together, have higher edges.
    /// </summary>
    public double MaximumEdgeHeightRatioOfUncommonLoss { get; set; } = 0.6;
    /// <summary>How many times as high as its parent the ion may be. The parent of a higher ion is a cluster or another compound.</summary>
    public double MaximumHeightRatio { get; set; } = 10d;
    /// <summary>
    /// How many times more intense the ion may be, relative to its parent in MS1, than the product ion is relative to
    /// the precursor in the MS/MS spectrum. A more intense ion has another origin than the parent.
    /// </summary>
    public double MaximumIntensityExcess { get; set; } = 10d;
    /// <summary>The same for a loss that is not a common one.</summary>
    public double MaximumIntensityExcessOfUncommonLoss { get; set; } = 2d;
    /// <summary>The same for an ion that is higher than its parent, if the correlation is below <see cref="MinimumPeakShapeCorrelationOfExcess"/>.</summary>
    public double MaximumIntensityExcessOfHigherIon { get; set; } = 3d;
    /// <summary>The correlation from which an ion that is higher than its parent may be as intense as a lower one.</summary>
    public double MinimumPeakShapeCorrelationOfExcess { get; set; } = 0.95;
    /// <summary>
    /// The smallest height relative to the heavier ion from which an ion is taken as the molecular ion of an ammonium
    /// adduct or a multimer. A lower ion is what is left of a covalent molecule: the loss of NH3, half an oligosaccharide.
    /// </summary>
    public double MinimumMolecularIonHeightRatio { get; set; } = 0.3;
    /// <summary>
    /// The smallest height of two coeluting ions, relative to a heavier one with the mass of both molecules, from which
    /// the heavier one is taken as their mixed cluster. Two halves of a covalent molecule are rarely both that high.
    /// </summary>
    public double MinimumMixedClusterHeightRatio { get; set; } = 5d;
    /// <summary>
    /// The smallest height of an ion, relative to a heavier one, from which the heavier one can be its cluster with water,
    /// methanol or 2-propanol. A lower ion is taken as the loss of these molecules, for example from a methyl ester.
    /// </summary>
    public double MinimumSolvatedIonHeightRatio { get; set; } = 0.5;
    /// <summary>The largest intensity of the precursor, relative to the base peak, in the MS/MS spectrum of a cluster with methanol or 2-propanol.</summary>
    public double MaximumPrecursorOfSolventCluster { get; set; } = 0.1;
    /// <summary>The same if the ion has a cluster with water and one with methanol. Water is held more strongly, and is a common loss.</summary>
    public double MaximumPrecursorOfExchangedCluster { get; set; } = 0.5;
    /// <summary>The smallest height of the other cluster (water or methanol), relative to the lower one of the ion and the parent.</summary>
    public double MinimumExchangedClusterHeightRatio { get; set; } = 0.2;
}

/// <summary>
/// Judges the "found in upper MS/MS" links of one analysis file: is the lighter ion likely an in-source fragment of the
/// heavier one? The judgment is written into the link of the lighter ion (<see cref="LinkedPeakFeature.InSourceFragment"/>);
/// links, adduct types, peak groups and peaks are not changed.
/// </summary>
/// <remarks>
/// The link itself only says that the m/z of the lighter ion is a product ion of the heavier one, which is also true for
/// [M+H]+ and [2M+H]+. The adduct types of the peaks are not used, because an ion without a library match has the type
/// of the first searched adduct; the ion relations needed here are derived from the masses.
/// </remarks>
public sealed class InSourceFragmentDetector
{
    private const double PROTON = 1.00727646;
    private const double ISOTOPE_SPACING = 1.00335484;
    private const double AMMONIA = 17.0265491, ACETONITRILE = 41.0265491;
    private const double WATER = 18.0105647, METHANOL = 32.0262148, PROPANOL = 60.0575149, METHYLENE = METHANOL - WATER;
    private const double HYDROGEN_CHLORIDE = 35.9766777, FORMIC_ACID = 46.0054793, ACETIC_ACID = 60.0211294, METHYL_ACETATE = 74.0367794;

    // Mass of the ion minus the mass of k M.
    private const double AMMONIUM = 18.0338254, SODIUM = 22.9892207, POTASSIUM = 38.9631581;
    private const double CHLORIDE = 34.9694013, FORMATE = 44.9982028, ACETATE = 59.0138529;
    private const double SODIUM_FOR_TWO_PROTONS = SODIUM - 2 * PROTON;

    private static readonly double[] _positiveIons = { PROTON, AMMONIUM, SODIUM, POTASSIUM };
    private static readonly double[] _negativeIons = { -PROTON, CHLORIDE, FORMATE, ACETATE, SODIUM_FOR_TWO_PROTONS };

    // Neutral salts and solvents that attach to an ion: HCOONa, CH3COONa, NaCl, KCl, HCOOK, NaNO3, NaHSO4.
    private static readonly double[] _saltClusters = { 67.9874243, 82.0030744, 57.9586220, 73.9325595, 83.9613616, 84.9775876, 119.9493243 };
    private static readonly double[] _positiveClusters = _saltClusters.Concat(new[] {
        ACETONITRILE, 2 * ACETONITRILE, ACETONITRILE + AMMONIA,
    }).ToArray();
    private static readonly double[] _negativeClusters = _saltClusters.Concat(new[] {
        79.9261604 /* HBr */, 62.9956429 /* HNO3 */, 97.9673797 /* H2SO4 */, 113.9928640 /* CF3COOH */, POTASSIUM - PROTON,
    }).ToArray();

    // Solvents that attach to an ion and are common losses too.
    private static readonly double[] _solvents = { WATER, METHANOL, 2 * METHANOL, METHANOL + WATER, PROPANOL };

    private readonly bool _isPositive;
    private readonly IMatchResultEvaluator<MsScanMatchResult> _evaluator;
    private readonly InSourceFragmentCriteria _criteria;

    public InSourceFragmentDetector(IonMode ionMode, IMatchResultEvaluator<MsScanMatchResult> evaluator, InSourceFragmentCriteria? criteria = null) {
        _isPositive = ionMode != IonMode.Negative;
        _evaluator = evaluator;
        _criteria = criteria ?? new InSourceFragmentCriteria();
    }

    /// <summary>Judges the links of a file with a separation (retention time, or drift time for infusion with ion mobility).</summary>
    /// <param name="peaks">All peaks of the file, isotope peaks included.</param>
    /// <param name="msdecResults">The deconvoluted MS/MS spectra.</param>
    /// <param name="rawSpectra">The MS1 spectra, for the chromatograms.</param>
    /// <param name="mzTolerance">Half the width of the chromatograms (Da).</param>
    /// <param name="margin">The largest distance between the tops of two coeluting peaks.</param>
    /// <param name="isDriftAxis">Whether the separation is the drift time.</param>
    public void Judge(IReadOnlyList<ChromatogramPeakFeature> peaks, IReadOnlyList<MSDecResult>? msdecResults, RawSpectra rawSpectra, double mzTolerance, double margin, bool isDriftAxis = false) {
        var (axis, unit) = isDriftAxis ? (ChromXType.Drift, ChromXUnit.Msec) : (ChromXType.RT, ChromXUnit.Min);
        Judge(peaks,
            peak => GetSpectrum(peak, msdecResults),
            (a, b) => Math.Abs(a.ChromXs.GetChromByType(axis).Value - b.ChromXs.GetChromByType(axis).Value) <= margin,
            (a, b) => CorrelatePeakShapes(rawSpectra, a, b, mzTolerance, axis, unit),
            (peak, mz) => CompareChromatograms(rawSpectra, peak, mz, mzTolerance, axis, unit));
    }

    /// <summary>
    /// Judges the links of a direct infusion. All ions are together and no peak shape can be compared, so that an ion with
    /// the mass of an adduct says little: a molecular ion is recognized by its clusters that have an MS/MS spectrum only.
    /// </summary>
    public void Judge(IReadOnlyList<ChromatogramPeakFeature> peaks, IReadOnlyList<MSDecResult>? msdecResults) {
        Judge(peaks, peak => GetSpectrum(peak, msdecResults), (_, _) => false, (_, _) => null);
    }

    // As the estimators read it when they make the links.
    private static IReadOnlyList<SpectrumPeak>? GetSpectrum(ChromatogramPeakFeature peak, IReadOnlyList<MSDecResult>? msdecResults) {
        if (peak.MS2RawSpectrumID < 0) return null;
        if (peak.Spectrum is { Count: > 0 }) return peak.Spectrum;
        var id = peak.GetMSDecResultID();
        return msdecResults != null && id >= 0 && id < msdecResults.Count ? msdecResults[id].Spectrum : null;
    }

    /// <param name="peaks">All peaks of the file, isotope peaks included.</param>
    /// <param name="getSpectrum">The MS/MS spectrum of a peak, or null.</param>
    /// <param name="areCoeluting">Whether two peaks are at the same position of the separation.</param>
    /// <param name="correlatePeakShapes">The correlation of the chromatograms of two peaks within the first peak, or null
    /// where there is no chromatogram (direct infusion); the criterion is then left out.</param>
    /// <param name="compareChromatograms">The same for the chromatogram of an m/z where no peak needs to be detected, with
    /// its height within the first peak. Null where there is no chromatogram.</param>
    internal void Judge(
        IReadOnlyList<ChromatogramPeakFeature> peaks,
        Func<ChromatogramPeakFeature, IReadOnlyList<SpectrumPeak>?> getSpectrum,
        Func<ChromatogramPeakFeature, ChromatogramPeakFeature, bool> areCoeluting,
        Func<ChromatogramPeakFeature, ChromatogramPeakFeature, double?> correlatePeakShapes,
        Func<ChromatogramPeakFeature, double, (double Correlation, double Height)>? compareChromatograms = null) {

        var file = new FileContext(this, peaks, getSpectrum, areCoeluting, correlatePeakShapes, compareChromatograms);
        foreach (var peak in peaks) {
            foreach (var link in peak.PeakCharacter.PeakLinks ?? Enumerable.Empty<LinkedPeakFeature>()) {
                if (link.Character != PeakLinkFeatureEnum.FoundInUpperMsMs) continue;
                link.InSourceFragment = file.TryGetPeak(link.LinkedPeakID, out var parent) && parent.PeakFeature.Mass > peak.PeakFeature.Mass
                    ? file.Judge(peak, parent)
                    : InSourceFragmentEvidence.NotEvaluated;
            }
        }
    }

    /// <summary>
    /// The charge that the isotope peaks show, or 0 when there is none. <see cref="IonFeatureCharacter.Charge"/> is not
    /// used: an annotation overwrites it by the charge of its adduct.
    /// </summary>
    internal static Dictionary<int, int> EstimateCharges(IReadOnlyList<ChromatogramPeakFeature> peaks) {
        var parents = peaks.ToDictionary(peak => peak.PeakID);
        var charges = parents.ToDictionary(pair => pair.Key, _ => 0);
        var families = peaks.Where(peak => peak.PeakCharacter.IsotopeWeightNumber > 0).ToLookup(peak => peak.PeakCharacter.IsotopeParentPeakID);
        foreach (var family in families) {
            if (!parents.TryGetValue(family.Key, out var parent)) continue;
            var first = family.FirstOrDefault(peak => peak.PeakCharacter.IsotopeWeightNumber == 1);
            if (first is null) {
                charges[family.Key] = 1;
                continue;
            }
            var charge = Math.Max(1, (int)Math.Round(ISOTOPE_SPACING / Math.Max(0.2, first.PeakFeature.Mass - parent.PeakFeature.Mass)));
            if (charge > 1) {
                // A weak ion between M and M+1 is not an isotope. M+1 of a peptide-like ion is about 0.055 % of M per Da.
                var expected = parent.PeakFeature.PeakHeightTop * parent.PeakFeature.Mass * charge * 0.00055;
                var second = family.FirstOrDefault(peak => peak.PeakCharacter.IsotopeWeightNumber == 2);
                if (first.PeakFeature.PeakHeightTop < 0.4 * expected
                    || second != null && first.PeakFeature.PeakHeightTop < 0.5 * second.PeakFeature.PeakHeightTop) {
                    charge = 0;
                }
            }
            charges[family.Key] = charge;
        }
        return charges;
    }

    private double RelationTolerance(double mz) => Math.Max(_criteria.IonRelationTolerance, mz * 5e-6);

    private double LossTolerance(double mz) => Math.Max(_criteria.NeutralLossTolerance, mz * 5e-6);

    private double ProductTolerance(double mz) => Math.Max(_criteria.ProductIonTolerance, mz * 1.5e-5);

    private static bool IsClose(double actual, double expected, double tolerance) => Math.Abs(actual - expected) <= tolerance;

    private sealed class FileContext
    {
        private readonly InSourceFragmentDetector _parent;
        private readonly InSourceFragmentCriteria _criteria;
        private readonly Dictionary<int, ChromatogramPeakFeature> _peaks;
        private readonly ChromatogramPeakFeature[] _monoisotopic;
        private readonly double[] _masses;
        private readonly Dictionary<int, int> _charges;
        private readonly bool _isFormateSolvent;
        private readonly Dictionary<int, bool> _molecularIons = new Dictionary<int, bool>();
        private readonly Func<ChromatogramPeakFeature, IReadOnlyList<SpectrumPeak>?> _getSpectrum;
        private readonly Func<ChromatogramPeakFeature, ChromatogramPeakFeature, bool> _areCoeluting;
        private readonly Func<ChromatogramPeakFeature, ChromatogramPeakFeature, double?> _correlate;
        private readonly Func<ChromatogramPeakFeature, double, (double Correlation, double Height)>? _compareChromatograms;

        public FileContext(
            InSourceFragmentDetector parent,
            IReadOnlyList<ChromatogramPeakFeature> peaks,
            Func<ChromatogramPeakFeature, IReadOnlyList<SpectrumPeak>?> getSpectrum,
            Func<ChromatogramPeakFeature, ChromatogramPeakFeature, bool> areCoeluting,
            Func<ChromatogramPeakFeature, ChromatogramPeakFeature, double?> correlate,
            Func<ChromatogramPeakFeature, double, (double Correlation, double Height)>? compareChromatograms) {
            _parent = parent;
            _criteria = parent._criteria;
            _peaks = peaks.ToDictionary(peak => peak.PeakID);
            _monoisotopic = peaks.Where(peak => peak.PeakCharacter.IsotopeWeightNumber <= 0).OrderBy(peak => peak.PeakFeature.Mass).ToArray();
            _masses = _monoisotopic.Select(peak => peak.PeakFeature.Mass).ToArray();
            _charges = EstimateCharges(peaks);
            _isFormateSolvent = peaks.Count(peak => IsMatchedAs(peak, FORMATE) == true) > peaks.Count(peak => IsMatchedAs(peak, ACETATE) == true);
            _getSpectrum = getSpectrum;
            _areCoeluting = areCoeluting;
            _correlate = correlate;
            _compareChromatograms = compareChromatograms;
        }

        public bool TryGetPeak(int id, out ChromatogramPeakFeature peak) => _peaks.TryGetValue(id, out peak);

        public InSourceFragmentEvidence Judge(ChromatogramPeakFeature fragment, ChromatogramPeakFeature parent) {
            double mz = fragment.PeakFeature.Mass, parentMz = parent.PeakFeature.Mass;
            int charge = _charges[fragment.PeakID], parentCharge = _charges[parent.PeakID];
            if (parentCharge == 0 && charge > 1) {
                parentCharge = charge;
            }

            var spectrum = _getSpectrum(parent);
            if (spectrum is null || spectrum.Count == 0) return InSourceFragmentEvidence.NotEvaluated;

            // 1. The ion is the product ion, not another ion within the wider tolerance of the link.
            var basePeak = spectrum.Max(p => p.Intensity);
            var product = Nearest(spectrum, mz, 0.1 * basePeak);
            if (product is null || !IsClose(product.Mass, mz, _parent.ProductTolerance(mz))) return InSourceFragmentEvidence.Unlikely;

            // 2. A fragment does not have more charges than its parent.
            if (charge > Math.Max(parentCharge, 1)) return InSourceFragmentEvidence.Unlikely;

            var precursorIntensity = spectrum.Where(p => IsClose(p.Mass, parentMz, 2 * _parent.ProductTolerance(parentMz))).Select(p => p.Intensity).DefaultIfEmpty(0d).Max();

            // 3. The ion is not a molecular ion, and this parent is not an adduct or a cluster of it.
            if (IsMolecularIon(fragment) || HasOwnLibraryRetentionTime(fragment, parent)) return InSourceFragmentEvidence.MolecularIon;
            if (IsAdductOrLoss(fragment, parent) || IsLowerThanIonWithDimer(parent, fragment) || IsMixedCluster(parent, fragment)
                || IsSolventCluster(parent, fragment, spectrum, product, precursorIntensity / basePeak)) {
                return InSourceFragmentEvidence.Unlikely;
            }

            // 4. The difference is the mass of a neutral loss.
            double loss, tolerance;
            if (parentCharge <= 1 || charge == 0 || charge == parentCharge) {
                var z = Math.Max(1, parentCharge);
                loss = (parentMz - mz) * z;
                tolerance = _parent.LossTolerance(parentMz) * z;
                if (!NeutralLossFeasibility.IsFeasible(loss, tolerance)) return InSourceFragmentEvidence.Unlikely;
            }
            else {
                loss = parentMz * parentCharge - mz * charge;
                tolerance = _parent.LossTolerance(parentMz) * parentCharge;
                if (loss < NeutralLossFeasibility.MinimumMass) return InSourceFragmentEvidence.Unlikely;
            }

            // 5. The two ions have the same chromatographic peak. An uncommon loss says less, and the peaks have to say more.
            // So does any loss between metal ions, which exchange their ligands.
            var isCommonLoss = NeutralLossFeasibility.IsCommon(loss, tolerance) && !AreMetalIons(mz, parentMz);
            var correlation = _correlate(fragment, parent);
            if (correlation < (isCommonLoss ? _criteria.MinimumPeakShapeCorrelation : _criteria.MinimumPeakShapeCorrelationOfUncommonLoss)
                || correlation != null && !isCommonLoss && GetEdgeHeightRatio(fragment) >= _criteria.MaximumEdgeHeightRatioOfUncommonLoss) {
                return InSourceFragmentEvidence.Unlikely;
            }

            // 6. The intensity is what the parent can give.
            var height = fragment.PeakFeature.PeakHeightTop;
            var parentHeight = parent.PeakFeature.PeakHeightTop;
            var maximumExcess = !isCommonLoss ? _criteria.MaximumIntensityExcessOfUncommonLoss
                : height > parentHeight && correlation < _criteria.MinimumPeakShapeCorrelationOfExcess ? _criteria.MaximumIntensityExcessOfHigherIon
                : _criteria.MaximumIntensityExcess;
            return height <= _criteria.MaximumHeightRatio * parentHeight
                && height * precursorIntensity <= maximumExcess * product.Intensity * parentHeight
                ? InSourceFragmentEvidence.Likely : InSourceFragmentEvidence.Unlikely;
        }

        private static double GetEdgeHeightRatio(ChromatogramPeakFeature peak) =>
            (peak.PeakFeature.PeakHeightLeft + peak.PeakFeature.PeakHeightRight) / 2d / peak.PeakFeature.PeakHeightTop;

        /// <summary>
        /// Whether the heavier ion can only be another ion of the lighter one: a cation exchange, a cluster with salt or
        /// solvent, a noncovalent multimer, or [M+H]+ next to [M+2H]2+.
        /// </summary>
        private bool IsAnotherIonOf(ChromatogramPeakFeature lower, ChromatogramPeakFeature upper) {
            int charge = _charges[lower.PeakID];
            if (_charges[upper.PeakID] > 1) return false;
            double mz = lower.PeakFeature.Mass, upperMz = upper.PeakFeature.Mass;
            var tolerance = _parent.RelationTolerance(upperMz);
            if (charge > 1) {
                var proton = _parent._isPositive ? PROTON : -PROTON;
                return IsClose(charge * mz - (charge - 1) * proton, upperMz, tolerance);
            }

            var difference = upperMz - mz;
            if (IsAmbiguous(difference, tolerance)) return false;
            var clusters = _parent._isPositive ? _positiveClusters : _negativeClusters;
            if (clusters.Any(cluster => IsClose(difference, cluster, tolerance))) {
                // Some of them can also be lost from a molecule: HBr, HNO3, H2SO4, CH3CN.
                return IsHighEnoughForMolecularIonOf(lower, upper) || !NeutralLossFeasibility.IsFeasible(difference, tolerance);
            }

            var ions = _parent._isPositive ? _positiveIons : _negativeIons;
            if (ions.Any(lowerIon => ions.Any(upperIon => upperIon > lowerIon && IsClose(difference, upperIon - lowerIon, tolerance)))) return true;
            return IsMultimerMass(mz, upperMz) && IsHighEnoughForMolecularIonOf(lower, upper)
                && _getSpectrum(upper) is { Count: > 0 } spectrum && IsNoncovalentMultimer(mz, upperMz, spectrum);
        }

        /// <summary>Whether the heavier m/z is that of a dimer or trimer of the lighter ion, with the same or another cation or anion.</summary>
        private bool IsMultimerMass(double mz, double upperMz) {
            var tolerance = _parent.RelationTolerance(upperMz);
            var ions = _parent._isPositive ? _positiveIons : _negativeIons;
            return ions.Any(lowerIon => ions.Any(upperIon =>
                IsClose(2 * (mz - lowerIon) + upperIon, upperMz, tolerance) || IsClose(3 * (mz - lowerIon) + upperIon, upperMz, tolerance)));
        }

        /// <summary>
        /// Whether the parent is lower than the ion while the dimer of the ion coelutes, often as this parent. The ion is
        /// then the molecular ion and the parent one of its clusters. The products of the dimer are not asked, because the
        /// spectrum of a weak dimer is mostly noise. This holds for the lower parents only: the anhydrohexose ion of an
        /// oligosaccharide has such "dimers" too (its fragments with two hexoses), but its true parent is higher.
        /// </summary>
        private bool IsLowerThanIonWithDimer(ChromatogramPeakFeature parent, ChromatogramPeakFeature ion) {
            var height = ion.PeakFeature.PeakHeightTop;
            if (_charges[ion.PeakID] > 1 || _charges[parent.PeakID] > 1 || height < parent.PeakFeature.PeakHeightTop) return false;
            var mz = ion.PeakFeature.Mass;
            return IsMultimerMass(mz, parent.PeakFeature.Mass)
                || FindPartners(ion, 2 * mz - (_parent._isPositive ? PROTON : -PROTON)).Any(dimer => dimer.PeakFeature.PeakHeightTop <= height);
        }

        /// <summary>
        /// Whether the parent is a cluster of two molecules: the "neutral loss" coelutes as an ion of its own, and both ions
        /// are much higher than the parent.
        /// </summary>
        private bool IsMixedCluster(ChromatogramPeakFeature parent, ChromatogramPeakFeature ion) {
            var height = _criteria.MinimumMixedClusterHeightRatio * parent.PeakFeature.PeakHeightTop;
            if (_charges[ion.PeakID] > 1 || _charges[parent.PeakID] > 1 || ion.PeakFeature.PeakHeightTop < height) return false;
            var loss = parent.PeakFeature.Mass - ion.PeakFeature.Mass;
            return (_parent._isPositive ? _positiveIons : _negativeIons)
                .Any(other => FindPartners(ion, loss + other).Any(partner => partner.PeakFeature.PeakHeightTop >= height));
        }

        /// <summary>
        /// Whether the parent is the ion with water, methanol or 2-propanol of the solvent attached. The mass difference is
        /// that of a common loss, so that other evidence is needed:
        /// - The cluster falls apart easily: its MS/MS spectrum has hardly any precursor, and the bare ion is high in MS1.
        /// - The spectrum has no product heavier than the ion that a cluster cannot give.
        /// - Water and methanol replace each other. If the ion has both clusters, they need not fall apart so easily.
        /// A metal ion that has one of the two clusters exchanges other ligands too, for example formic acid and acetonitrile,
        /// so that all heavier metal ions are taken as its clusters, whatever the difference and the heights.
        /// This parent only is ruled out, because a fragment takes up solvent as well.
        /// </summary>
        private bool IsSolventCluster(ChromatogramPeakFeature parent, ChromatogramPeakFeature ion, IReadOnlyList<SpectrumPeak> spectrum, SpectrumPeak product, double precursor) {
            if (_charges[ion.PeakID] > 1 || _charges[parent.PeakID] > 1 || IsMatchedAsMolecularIon(parent)) return false;
            double mz = ion.PeakFeature.Mass, parentMz = parent.PeakFeature.Mass, difference = parentMz - mz, tolerance = _parent.RelationTolerance(parentMz);
            if (AreMetalIons(mz, parentMz) && (HasCluster(WATER) || HasCluster(METHANOL))) return true;
            if (!_solvents.Any(solvent => IsClose(difference, solvent, tolerance))
                || ion.PeakFeature.PeakHeightTop < _criteria.MinimumSolvatedIonHeightRatio * parent.PeakFeature.PeakHeightTop
                || precursor >= _criteria.MaximumPrecursorOfExchangedCluster
                || IsMolecularIon(parent)
                || spectrum.Any(IsProductOfMolecule)) {
                return false;
            }
            return !IsClose(difference, WATER, tolerance) && precursor < _criteria.MaximumPrecursorOfSolventCluster
                || HasCluster(WATER) && HasCluster(METHANOL);

            // Methanol that is replaced by water in the collision cell is no evidence of a molecule.
            bool IsProductOfMolecule(SpectrumPeak peak) {
                var loss = parentMz - peak.Mass;
                return peak.Intensity >= 0.5 * product.Intensity
                    && loss > 2.5 && peak.Mass > mz + 2.5
                    && !IsClose(loss, METHYLENE, tolerance) && !IsClose(loss, 2 * METHYLENE, tolerance)
                    && !IsClose(peak.Mass, mz + WATER, tolerance)
                    && NeutralLossFeasibility.IsFeasible(loss, _parent.LossTolerance(parentMz));
            }

            // The clusters need no peak of their own: on a background they are ripples as the ion is.
            bool HasCluster(double solvent) {
                if (IsClose(difference, solvent, tolerance)) return true;
                if (_compareChromatograms is null) return false;
                var (correlation, height) = _compareChromatograms(ion, mz + solvent);
                return correlation >= _criteria.MinimumPeakShapeCorrelation
                    && height >= _criteria.MinimumExchangedClusterHeightRatio * Math.Min(ion.PeakFeature.PeakHeightTop, parent.PeakFeature.PeakHeightTop);
            }
        }

        /// <summary>
        /// Whether two cations have a mass below a whole number, as metal ions with small ligands do. Organic cations of this
        /// size have a higher mass unless they are rich in S, P or halogens.
        /// </summary>
        private bool AreMetalIons(double mz, double parentMz) {
            return _parent._isPositive && IsBelowNominalMass(mz) && IsBelowNominalMass(parentMz);

            static bool IsBelowNominalMass(double value) => value < 500d && value - Math.Floor(value) >= 0.85;
        }

        private bool IsMatchedAsMolecularIon(ChromatogramPeakFeature peak) => IsMatchedAs(peak, _parent._isPositive ? PROTON : -PROTON) == true;

        /// <summary>An adduct with NH3, HCl, HCOOH or CH3COOH has the mass difference of a common loss.</summary>
        private bool IsAmbiguous(double difference, double tolerance) => _parent._isPositive
            ? IsClose(difference, AMMONIA, tolerance)
            : IsClose(difference, HYDROGEN_CHLORIDE, tolerance) || IsClose(difference, FORMIC_ACID, tolerance) || IsClose(difference, ACETIC_ACID, tolerance);

        /// <summary>
        /// For an ambiguous difference: is the heavier ion the adduct? A library match of the heavier ion decides.
        /// Otherwise a chloride, formate or acetate adduct is assumed in negative mode. In positive mode [M+H]+ next to [M+NH4]+ is
        /// high, while the loss of NH3 in the source is small, unless the heavier ion has its own sodium adduct or dimer.
        /// </summary>
        private bool IsAdductOrLoss(ChromatogramPeakFeature lower, ChromatogramPeakFeature upper) {
            if (_charges[lower.PeakID] > 1 || _charges[upper.PeakID] > 1) return false;
            double difference = upper.PeakFeature.Mass - lower.PeakFeature.Mass, tolerance = _parent.RelationTolerance(upper.PeakFeature.Mass);
            if (!IsAmbiguous(difference, tolerance)) return false;
            if (_parent._isPositive) {
                return IsMatchedAs(upper, AMMONIUM)
                    ?? !IsMolecularIon(upper) && IsHighEnoughForMolecularIonOf(lower, upper);
            }
            return IsClose(difference, HYDROGEN_CHLORIDE, tolerance) ? IsMatchedAs(upper, CHLORIDE) ?? true
                : IsClose(difference, FORMIC_ACID, tolerance) ? IsMatchedAs(upper, FORMATE) ?? true
                : IsAcetateAdduct(upper);
        }

        /// <summary>
        /// Of an ion that is CH3COOH heavier than another one. It can also be [M+HCOO]- of a choline lipid, which loses
        /// HCOOCH3 of the same mass. Without a library match, the matched ions of the file tell which acid is in the solvent.
        /// </summary>
        private bool IsAcetateAdduct(ChromatogramPeakFeature peak) => IsMatchedAs(peak, ACETATE) ?? !_isFormateSolvent;

        private bool IsHighEnoughForMolecularIonOf(ChromatogramPeakFeature lower, ChromatogramPeakFeature upper) =>
            lower.PeakFeature.PeakHeightTop >= _criteria.MinimumMolecularIonHeightRatio * upper.PeakFeature.PeakHeightTop;

        private bool? IsMatchedAs(ChromatogramPeakFeature peak, double ion) {
            var adduct = peak.AdductType;
            if (!peak.IsReferenceMatched(_parent._evaluator) || adduct is null || !adduct.HasAdduct) return null;
            return adduct.AdductIonXmer == 1 && adduct.ChargeNumber == 1 && IsClose(adduct.AdductIonAccurateMass, ion, 0.01);
        }

        /// <summary>
        /// Whether other ions show that the ion is [M+H]+ or [M-H]- of a molecule and not a fragment: it is the product of
        /// its own dimer or cluster, or its sodium, potassium, chloride, formate or acetate adduct coelutes. A library match
        /// decides about the heavier ion where the adduct has the mass difference of a loss.
        /// </summary>
        private bool IsMolecularIon(ChromatogramPeakFeature peak) {
            if (_molecularIons.TryGetValue(peak.PeakID, out var known)) return known;
            return _molecularIons[peak.PeakID] = Evaluate();

            bool Evaluate() {
                foreach (var link in peak.PeakCharacter.PeakLinks ?? Enumerable.Empty<LinkedPeakFeature>()) {
                    if (link.Character == PeakLinkFeatureEnum.FoundInUpperMsMs
                        && TryGetPeak(link.LinkedPeakID, out var upper) && upper.PeakFeature.Mass > peak.PeakFeature.Mass
                        && IsAnotherIonOf(peak, upper) && IsCorrelated(peak, upper)) {
                        return true;
                    }
                }
                if (_charges[peak.PeakID] > 1) return false;
                var mz = peak.PeakFeature.Mass;
                if (_parent._isPositive) {
                    return HasPartner(SODIUM - PROTON) || HasPartner(POTASSIUM - PROTON)
                        || FindPartners(peak, mz + AMMONIA).Any(partner => IsMatchedAs(partner, AMMONIUM) == true);
                }
                // [M+CH3COO]- of a choline lipid is CH3COOCH3 heavier than its fragment [M-CH3]-.
                return HasPartner(SODIUM - PROTON)
                    || FindPartners(peak, mz + HYDROGEN_CHLORIDE).Any(partner => IsMatchedAs(partner, CHLORIDE) != false)
                    || FindPartners(peak, mz + FORMIC_ACID).Any(partner => IsMatchedAs(partner, FORMATE) != false)
                    || FindPartners(peak, mz + ACETIC_ACID).Any(IsAcetateAdduct) && !HasPartner(METHYL_ACETATE);

                bool HasPartner(double shift) => FindPartners(peak, mz + shift).Any();
            }
        }

        private IEnumerable<ChromatogramPeakFeature> FindPartners(ChromatogramPeakFeature peak, double mz) {
            var tolerance = _parent.RelationTolerance(mz);
            var index = Array.BinarySearch(_masses, mz - tolerance);
            if (index < 0) index = ~index;
            for (; index < _masses.Length && _masses[index] <= mz + tolerance; index++) {
                var partner = _monoisotopic[index];
                if (_charges[partner.PeakID] <= 1 && _areCoeluting(peak, partner) && IsCorrelated(peak, partner)) {
                    yield return partner;
                }
            }
        }

        /// <summary>
        /// A noncovalent multimer falls apart into the monomer. If the products heavier than the monomer outweigh it, the
        /// heavier ion is a molecule that contains the lighter one twice, for example an oligosaccharide. Only products that
        /// a neutral loss explains count: the spectrum of a weak multimer has noise and fragments of other ions.
        /// </summary>
        private bool IsNoncovalentMultimer(double monomer, double multimer, IReadOnlyList<SpectrumPeak> spectrum) {
            double monomerIntensity = 0d, heavierIntensity = 0d;
            var tolerance = _parent.ProductTolerance(monomer);
            foreach (var peak in spectrum) {
                if (peak.Mass >= multimer - 2.5) continue;
                var difference = peak.Mass - monomer;
                if (IsClose(difference, 0d, tolerance)) {
                    monomerIntensity += peak.Intensity;
                }
                else if (difference > 2.5
                    && !IsClose(difference, SODIUM - PROTON, tolerance)
                    && !IsClose(difference, POTASSIUM - PROTON, tolerance)
                    && !IsClose(difference, AMMONIA, tolerance)
                    && NeutralLossFeasibility.IsFeasible(multimer - peak.Mass, _parent.LossTolerance(multimer))) {
                    heavierIntensity += peak.Intensity;
                }
            }
            return monomerIntensity > 0d && monomerIntensity >= heavierIntensity;
        }

        /// <summary>The library match of the ion includes a retention time, and that of the parent does not.</summary>
        private bool HasOwnLibraryRetentionTime(ChromatogramPeakFeature fragment, ChromatogramPeakFeature parent) {
            return IsRetentionTimeMatched(fragment) && !IsRetentionTimeMatched(parent);

            bool IsRetentionTimeMatched(ChromatogramPeakFeature peak) =>
                peak.IsReferenceMatched(_parent._evaluator) && peak.MatchResults.Representative.IsRtMatch;
        }

        private bool IsCorrelated(ChromatogramPeakFeature peak, ChromatogramPeakFeature other) => IsCorrelated(peak, other, _criteria.MinimumPeakShapeCorrelation);

        private bool IsCorrelated(ChromatogramPeakFeature peak, ChromatogramPeakFeature other, double minimum) =>
            _correlate(peak, other) is not double correlation || correlation >= minimum;

        private static SpectrumPeak? Nearest(IReadOnlyList<SpectrumPeak> spectrum, double mz, double minimumIntensity) {
            SpectrumPeak? nearest = null;
            foreach (var peak in spectrum) {
                if (peak.Intensity < minimumIntensity) continue;
                if (nearest is null || Math.Abs(peak.Mass - mz) < Math.Abs(nearest.Mass - mz)) {
                    nearest = peak;
                }
            }
            return nearest;
        }
    }

    /// <summary>
    /// The Pearson correlation of the MS1 chromatograms of two peaks between the edges of the first one, after a light
    /// smoothing (1-2-1). 0 if there are too few points to compare.
    /// </summary>
    internal static double CorrelatePeakShapes(RawSpectra rawSpectra, ChromatogramPeakFeature peak, ChromatogramPeakFeature other, double mzTolerance, ChromXType axis, ChromXUnit unit) =>
        CompareChromatograms(rawSpectra, peak, other.PeakFeature.Mass, mzTolerance, axis, unit).Correlation;

    /// <summary>The correlation of the chromatogram of a peak and that of another m/z between the edges of the peak, and the height of the latter.</summary>
    internal static (double Correlation, double Height) CompareChromatograms(RawSpectra rawSpectra, ChromatogramPeakFeature peak, double otherMz, double mzTolerance, ChromXType axis, ChromXUnit unit) {
        var range = new ChromatogramRange(peak.PeakFeature, axis, unit);
        var x = GetSmoothedIntensities(peak.PeakFeature.Mass);
        var y = GetSmoothedIntensities(otherMz);
        return (x.Length == y.Length && x.Length >= 4 ? PearsonCorrelation(x, y) : 0d, y.DefaultIfEmpty(0d).Max());

        double[] GetSmoothedIntensities(double mz) {
            using var chromatogram = rawSpectra.GetMS1ExtractedChromatogram(new MzRange(mz, mzTolerance), range);
            var raw = chromatogram.AsPeakArray().Select(p => p.Intensity).ToArray();
            return raw.Select((v, i) => (raw[Math.Max(i - 1, 0)] + 2 * v + raw[Math.Min(i + 1, raw.Length - 1)]) / 4).ToArray();
        }
    }

    internal static double PearsonCorrelation(IReadOnlyList<double> x, IReadOnlyList<double> y) {
        double mx = x.Average(), my = y.Average(), sxy = 0d, sxx = 0d, syy = 0d;
        for (var i = 0; i < x.Count; i++) {
            sxy += (x[i] - mx) * (y[i] - my);
            sxx += (x[i] - mx) * (x[i] - mx);
            syy += (y[i] - my) * (y[i] - my);
        }
        return sxx > 0d && syy > 0d ? sxy / Math.Sqrt(sxx * syy) : 0d;
    }
}
