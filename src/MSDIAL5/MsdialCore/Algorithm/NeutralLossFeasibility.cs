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

    public static bool IsFeasible(double mass, double tolerance) {
        if (mass < MinimumMass) return false;
        if (mass < MaximumEnumeratedMass) {
            var masses = _masses.Value;
            var index = Array.BinarySearch(masses, mass - tolerance);
            if (index < 0) index = ~index;
            return index < masses.Length && masses[index] <= mass + tolerance;
        }
        // From rich in O, P, S and halogen (-0.6 mDa/Da) to saturated hydrocarbon (+1.25 mDa/Da).
        var defect = mass - Math.Floor(mass);
        return IsWithin(defect) || IsWithin(defect - 1d);

        bool IsWithin(double value) => value >= -0.0006 * mass && value <= 0.00125 * mass;
    }

    private static double[] Enumerate() {
        var masses = new HashSet<double> { Math.Round(C + 3 * H, 5) }; // the methyl radical, lost by choline and methoxy ions

        // Without carbon: H2O and NH3 with at most one other small molecule.
        const double water = 2 * H + O, ammonia = N + 3 * H;
        var inorganic = new[] {
            0d, H + F, H + Cl, H + Br, H + I, 2 * H + S, S + 2 * O, S + 3 * O, H + P + 3 * O,
            N + O, N + 2 * O, H + N + 2 * O, H + N + 3 * O, 2 * N,
        };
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
                                    if ((h + n + p + x) % 2 == 0) {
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

        void Add(double mass) {
            if (mass >= MinimumMass && mass <= MaximumEnumeratedMass + 0.1) {
                masses.Add(Math.Round(mass, 5));
            }
        }
    }
}
