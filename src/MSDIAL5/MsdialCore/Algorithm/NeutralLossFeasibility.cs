using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm;

/// <summary>
/// Tells whether a mass difference can be the mass of a neutral molecule, or of up to three neutral molecules lost
/// together, built from C, H, N, O, P, S and at most one halogen. It is a filter against differences that no neutral
/// loss explains (metal exchange, salt clusters, ions of neighboring isolation, chance), not an assignment of a formula.
/// </summary>
internal static class NeutralLossFeasibility
{
    private const double H = 1.00782503, C = 12d, N = 14.0030740, O = 15.9949146, P = 30.973762, S = 31.972071;
    private const double F = 18.998403, Cl = 34.968853, Br = 78.918338, I = 126.904473;

    /// <summary>The smallest loss considered: the methyl radical (15.023) is the lightest.</summary>
    internal const double MinimumMass = 14.5;

    /// <summary>Above this mass almost every nominal mass has a formula, and only the mass defect is tested.</summary>
    internal const double MaximumEnumeratedMass = 200d;

    private static readonly Lazy<double[]> _masses = new Lazy<double[]>(Enumerate);
    private static readonly Lazy<double[]> _commonMasses = new Lazy<double[]>(EnumerateCommon);

    public static bool IsFeasible(double mass, double tolerance) {
        if (mass < MinimumMass) return false;
        if (mass < MaximumEnumeratedMass) {
            return Contains(_masses.Value, mass, tolerance);
        }
        // From rich in O, P, S and halogen (-0.6 mDa/Da) to saturated hydrocarbon (+1.25 mDa/Da).
        var defect = mass - Math.Floor(mass);
        return IsWithin(defect) || IsWithin(defect - 1d);

        bool IsWithin(double value) => value >= -0.0006 * mass && value <= 0.00125 * mass;
    }

    /// <summary>
    /// Whether the mass is that of a molecule that many compounds lose: a small molecule or sugar residues, alone or with
    /// up to two of H2O, NH3, CO and CO2 more. These are a few hundred masses, so that a chance hit is rare, while the
    /// formulas of <see cref="IsFeasible"/> cover most mass differences above 60 Da.
    /// </summary>
    public static bool IsCommon(double mass, double tolerance) => Contains(_commonMasses.Value, mass, tolerance);

    private static bool Contains(double[] masses, double mass, double tolerance) {
        var index = Array.BinarySearch(masses, mass - tolerance);
        if (index < 0) index = ~index;
        return index < masses.Length && masses[index] <= mass + tolerance;
    }

    private static double[] EnumerateCommon() {
        var small = new[] { 2 * H + O, N + 3 * H, C + O, C + 2 * O };
        var losses = small.Concat(new[] {
            C + 3 * H, C + 2 * H + O, C + 4 * H + O, 2 * C + 4 * H, 3 * C + 6 * H, 4 * C + 8 * H, 5 * C + 8 * H, // CH3, CH2O, CH3OH, C2H4, C3H6, C4H8, C5H8
            2 * C + 2 * H + O, 2 * C + 4 * H + O, 2 * C + 6 * H + O, 3 * C + 8 * H + O, 2 * C + 4 * H + 2 * O, 2 * C + 8 * H + 2 * O, // ketene, C2H4O, C2H5OH, C3H7OH, CH3COOH, 2 CH3OH
            C + H + N, C + H + N + O, 2 * C + 3 * H + N, C + 5 * H + N, 2 * C + 7 * H + N, 3 * C + 9 * H + N, // HCN, HNCO, CH3CN, CH3NH2, (CH3)2NH, (CH3)3N
            2 * H + S, C + 4 * H + S, S + 2 * O, S + 3 * O, H + P + 3 * O, 3 * H + P + 4 * O, H + N + 2 * O, // H2S, CH3SH, SO2, SO3, HPO3, H3PO4, HNO2
            H + F, H + Cl, H + Br, H + I,
            5 * C + 8 * H + 4 * O, 6 * C + 10 * H + 4 * O, 6 * C + 10 * H + 5 * O, 6 * C + 8 * H + 6 * O, 8 * C + 13 * H + N + 5 * O, // pentose, deoxyhexose, hexose, hexuronic acid, N-acetylhexosamine
            12 * C + 20 * H + 9 * O, 12 * C + 20 * H + 10 * O, // deoxyhexose and hexose, two hexoses
        }).ToArray();
        var masses = new HashSet<double>();
        foreach (var loss in losses) {
            Add(loss);
            for (var i = 0; i < small.Length; i++) {
                Add(loss + small[i]);
                for (var j = i; j < small.Length; j++) {
                    Add(loss + small[i] + small[j]);
                }
            }
        }
        return masses.OrderBy(m => m).ToArray();

        void Add(double mass) {
            if (mass >= MinimumMass) {
                masses.Add(Math.Round(mass, 5));
            }
        }
    }

    private static double[] Enumerate() {
        var masses = new HashSet<double> { Math.Round(C + 3 * H, 5) }; // the methyl radical, lost by choline and methoxy ions

        // Without carbon: H2O and NH3 with at most one other small molecule.
        const double water = 2 * H + O, ammonia = N + 3 * H;
        var inorganic = new[] {
            0d, H + F, H + Cl, H + Br, H + I, 2 * H + S, S + 2 * O, S + 3 * O, H + P + 3 * O,
            H + N + 2 * O, H + N + 3 * O,
        };
        foreach (var x in new[] { N + O, N + 2 * O, 2 * N }) {
            Add(x);
        }
        for (var w = 0; w <= 3; w++) {
            for (var a = 0; a <= 2; a++) {
                foreach (var x in inorganic) {
                    Add(w * water + a * ammonia + x);
                }
            }
        }

        var halogens = new[] { 0d, F, Cl, Br, I };
        for (var c = 1; c * C <= MaximumEnumeratedMass; c++) {
            for (var n = 0; n <= 5; n++) {
                for (var o = 0; o <= 11; o++) {
                    for (var p = 0; p <= 1; p++) {
                        for (var s = 0; s <= 2; s++) {
                            if (o > 2 * c + 2 * n + 4 * p + 3 * s + 2) continue;
                            foreach (var halogen in halogens) {
                                var x = halogen > 0d ? 1 : 0;
                                var heavy = c * C + n * N + o * O + p * P + s * S + halogen;
                                if (heavy > MaximumEnumeratedMass) continue;
                                // The saturated molecule, and two hydrogens more for each of up to two H2O or NH3 lost with it.
                                var hydrogens = 2 * c + n + p + 2 - x + 2 * Math.Min(2, n + o);
                                for (var h = 0; h <= hydrogens; h++) {
                                    if ((h + n + p + x) % 2 == 0 && IsMolecule(heavy + h * H, c, h, n + o, x)) {
                                        Add(heavy + h * H);
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
        return masses.OrderBy(m => m).ToArray();

        // Formulas of small losses with hardly any hydrogen, such as C2O or FCN, are no molecules that are lost.
        static bool IsMolecule(double mass, int c, int h, int no, int x) => mass > 80d || h >= c - no && (x == 0 || h > c);

        void Add(double mass) {
            if (mass >= MinimumMass && mass <= MaximumEnumeratedMass + 0.1) {
                masses.Add(Math.Round(mass, 5));
            }
        }
    }
}
