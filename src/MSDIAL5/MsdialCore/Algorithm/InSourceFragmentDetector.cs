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
    /// How many times more intense the ion may be, relative to its parent in MS1, than the product ion is relative to
    /// the precursor in the MS/MS spectrum. A more intense ion has another origin than the parent.
    /// </summary>
    public double MaximumIntensityExcess { get; set; } = 5d;
    /// <summary>
    /// The smallest height relative to the heavier ion from which an ion is taken as the molecular ion of an ammonium
    /// adduct or a multimer. A lower ion is what is left of a covalent molecule: the loss of NH3, half an oligosaccharide.
    /// </summary>
    public double MinimumMolecularIonHeightRatio { get; set; } = 0.3;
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
    private const double FORMIC_ACID = 46.0054793, ACETIC_ACID = 60.0211294, METHYL_ACETATE = 74.0367794;

    // Mass of the ion minus the mass of k M.
    private const double AMMONIUM = 18.0338254, SODIUM = 22.9892207, POTASSIUM = 38.9631581;
    private const double CHLORIDE = 34.9694013, FORMATE = 44.9982028, ACETATE = 59.0138529;
    private const double SODIUM_FOR_TWO_PROTONS = SODIUM - 2 * PROTON;

    private static readonly double[] _positiveIons = { PROTON, AMMONIUM, SODIUM, POTASSIUM };
    private static readonly double[] _negativeIons = { -PROTON, CHLORIDE, FORMATE, ACETATE, SODIUM_FOR_TWO_PROTONS };

    // Neutral salts and solvents that attach to an ion: HCOONa, CH3COONa, NaCl, KCl, HCOOK, NaNO3, H2SO4, NaHSO4.
    private static readonly double[] _saltClusters = { 67.9874243, 82.0030744, 57.9586220, 73.9325595, 83.9613616, 84.9775876, 97.9673797, 119.9493243 };
    private static readonly double[] _positiveClusters = _saltClusters.Concat(new[] {
        ACETONITRILE, 2 * ACETONITRILE, ACETONITRILE + AMMONIA,
    }).ToArray();
    private static readonly double[] _negativeClusters = _saltClusters.Concat(new[] {
        79.9261604 /* HBr */, 62.9956429 /* HNO3 */, 113.9928640 /* CF3COOH */, POTASSIUM - PROTON,
    }).ToArray();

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
            (a, b) => CorrelatePeakShapes(rawSpectra, a, b, mzTolerance, axis, unit));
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
    internal void Judge(
        IReadOnlyList<ChromatogramPeakFeature> peaks,
        Func<ChromatogramPeakFeature, IReadOnlyList<SpectrumPeak>?> getSpectrum,
        Func<ChromatogramPeakFeature, ChromatogramPeakFeature, bool> areCoeluting,
        Func<ChromatogramPeakFeature, ChromatogramPeakFeature, double?> correlatePeakShapes) {

        var file = new FileContext(this, peaks, getSpectrum, areCoeluting, correlatePeakShapes);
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

        public FileContext(
            InSourceFragmentDetector parent,
            IReadOnlyList<ChromatogramPeakFeature> peaks,
            Func<ChromatogramPeakFeature, IReadOnlyList<SpectrumPeak>?> getSpectrum,
            Func<ChromatogramPeakFeature, ChromatogramPeakFeature, bool> areCoeluting,
            Func<ChromatogramPeakFeature, ChromatogramPeakFeature, double?> correlate) {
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

            // 3. The ion is not a molecular ion, and the parent is not an adduct of it.
            if (IsMolecularIon(fragment) || IsAdductOrLoss(fragment, parent) || HasOwnLibraryRetentionTime(fragment, parent)) {
                return InSourceFragmentEvidence.MolecularIon;
            }

            // 4. The difference is the mass of a neutral loss.
            if (parentCharge <= 1 || charge == 0 || charge == parentCharge) {
                var z = Math.Max(1, parentCharge);
                var tolerance = Math.Max(_criteria.NeutralLossTolerance, parentMz * 5e-6);
                if (!NeutralLossFeasibility.IsFeasible((parentMz - mz) * z, tolerance * z)) return InSourceFragmentEvidence.Unlikely;
            }
            else if (parentMz * parentCharge - mz * charge < NeutralLossFeasibility.MinimumMass) {
                return InSourceFragmentEvidence.Unlikely;
            }

            // 5. The two ions have the same chromatographic peak.
            if (!IsCorrelated(fragment, parent)) return InSourceFragmentEvidence.Unlikely;

            // 6. The intensity is what the parent can give.
            var precursorIntensity = spectrum.Where(p => IsClose(p.Mass, parentMz, 2 * _parent.ProductTolerance(parentMz))).Select(p => p.Intensity).DefaultIfEmpty(0d).Max();
            var ratioInMsms = product.Intensity / Math.Max(precursorIntensity, 0.01 * basePeak);
            var ratioInMs1 = fragment.PeakFeature.PeakHeightTop / Math.Max(parent.PeakFeature.PeakHeightTop, 1d);
            return ratioInMs1 <= _criteria.MaximumIntensityExcess * ratioInMsms ? InSourceFragmentEvidence.Likely : InSourceFragmentEvidence.Unlikely;
        }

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
            if (clusters.Any(cluster => IsClose(difference, cluster, tolerance))) return true;

            var ions = _parent._isPositive ? _positiveIons : _negativeIons;
            foreach (var lowerIon in ions) {
                foreach (var upperIon in ions) {
                    if (upperIon > lowerIon && IsClose(difference, upperIon - lowerIon, tolerance)) return true;
                    for (var k = 2; k <= 3; k++) {
                        if (IsClose(k * (mz - lowerIon) + upperIon, upperMz, tolerance)) {
                            return IsHighEnoughForMolecularIonOf(lower, upper)
                                && _getSpectrum(upper) is { Count: > 0 } spectrum && IsNoncovalentMultimer(mz, upperMz, spectrum);
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>An adduct with NH3, HCOOH or CH3COOH has the mass difference of a common loss.</summary>
        private bool IsAmbiguous(double difference, double tolerance) => _parent._isPositive
            ? IsClose(difference, AMMONIA, tolerance)
            : IsClose(difference, FORMIC_ACID, tolerance) || IsClose(difference, ACETIC_ACID, tolerance);

        /// <summary>
        /// For an ambiguous difference: is the heavier ion the adduct? A library match of the heavier ion decides.
        /// Otherwise a formate or acetate adduct is assumed in negative mode. In positive mode [M+H]+ next to [M+NH4]+ is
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
            return IsClose(difference, FORMIC_ACID, tolerance) ? IsMatchedAs(upper, FORMATE) ?? true : IsAcetateAdduct(upper);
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
        /// its own dimer or cluster, or its sodium, potassium, chloride, formate or acetate adduct coelutes.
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
                    return HasAdduct(SODIUM - PROTON) || HasAdduct(POTASSIUM - PROTON);
                }
                // [M+CH3COO]- of a choline lipid is CH3COOCH3 heavier than its fragment [M-CH3]-.
                return HasAdduct(CHLORIDE + PROTON) || HasAdduct(SODIUM - PROTON) || HasAdduct(FORMIC_ACID)
                    || FindPartners(peak, mz + ACETIC_ACID).Any(IsAcetateAdduct) && !HasAdduct(METHYL_ACETATE);

                bool HasAdduct(double shift) => FindPartners(peak, mz + shift).Any();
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
        /// heavier ion is a molecule that contains the lighter one twice, for example an oligosaccharide.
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
                    && !IsClose(difference, AMMONIA, tolerance)) {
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

        private bool IsCorrelated(ChromatogramPeakFeature peak, ChromatogramPeakFeature other) =>
            _correlate(peak, other) is not double correlation || correlation >= _criteria.MinimumPeakShapeCorrelation;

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
    internal static double CorrelatePeakShapes(RawSpectra rawSpectra, ChromatogramPeakFeature peak, ChromatogramPeakFeature other, double mzTolerance, ChromXType axis, ChromXUnit unit) {
        var range = new ChromatogramRange(peak.PeakFeature, axis, unit);
        var x = GetSmoothedIntensities(peak);
        var y = GetSmoothedIntensities(other);
        return x.Length == y.Length && x.Length >= 4 ? PearsonCorrelation(x, y) : 0d;

        double[] GetSmoothedIntensities(ChromatogramPeakFeature feature) {
            using var chromatogram = rawSpectra.GetMS1ExtractedChromatogram(new MzRange(feature.PeakFeature.Mass, mzTolerance), range);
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
