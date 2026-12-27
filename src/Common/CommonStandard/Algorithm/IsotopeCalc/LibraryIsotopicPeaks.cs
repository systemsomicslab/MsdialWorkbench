using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.Common.FormulaGenerator.Function;
using System;
using System.Collections.Generic;

namespace CompMs.Common.Algorithm.IsotopeCalc;

/// <summary>
/// The isotope list of a library compound: the summed intensities of the M+0, M+1 and M+2 ions, with M+0 as 100.
/// </summary>
/// <remarks>
/// <see cref="Scoring.MsScanMatching.GetIsotopeRatioSimilarity"/> compares this list with the measured one by position, so entry n
/// has to be the whole M+n ion: 13C, 2H, 15N, 17O and 33S together in M+1, and 13C2, 18O, 34S, 37Cl and 81Br together in M+2. The
/// atoms of the adduct are counted too, because the measured ion holds them: the 37Cl of [M+Cl]- or the 41K of [M+K]+.
/// </remarks>
public static class LibraryIsotopicPeaks
{
    /// <summary>Makes the list from the M+1 and M+2 abundances of a formula and the adduct of the ion.</summary>
    public static List<IsotopicPeak> Create(Formula formula, AdductIon? adduct) {
        var (m1, m2) = GetIonAbundances(formula, adduct);
        return Create(m1, m2);
    }

    /// <summary>
    /// Makes the list of a record again when it is a calculated one. A list that the library file itself gives (the MS1 peaks of an
    /// MSP record, which have no relative abundance) and an empty list stay as they are.
    /// </summary>
    internal static void Update(MoleculeMsReference reference) {
        if (HasCalculatedPeaks(reference)) {
            reference.IsotopicPeaks = Create(reference.Formula, reference.AdductType);
        }
    }

    /// <summary>
    /// Corrects the lists of records read from a saved library: an LBM2 or MSP2 file, or the library saved with a project. Those
    /// written by earlier versions hold single isotopes (15N, 33S, 34S) at the places of M+1 and M+2 and have no 13C, 18O, 37Cl and
    /// 81Br. The formula in the record has everything that is needed, so the file does not have to be made again.
    /// </summary>
    /// <remarks>
    /// Records with the same abundances get the same list object. A lipid library repeats a few ten thousand formulas over millions
    /// of records, so this takes less memory than the lists that were read. Do not change such a list in place.
    /// All lists are made before the first one is assigned, so that no garbage collection between the assignments has to look
    /// through the records that already got a new list.
    /// </remarks>
    public static void CorrectStored(IReadOnlyCollection<MoleculeMsReference?>? references) {
        if (references is null) {
            return;
        }
        var lists = new Dictionary<(double M1, double M2), List<IsotopicPeak>>();
        foreach (var reference in references) {
            if (reference is not null && HasCalculatedPeaks(reference)) {
                var abundances = GetIonAbundances(reference.Formula, reference.AdductType);
                if (!lists.ContainsKey(abundances)) {
                    lists.Add(abundances, Create(abundances.M1, abundances.M2));
                }
            }
        }
        foreach (var reference in references) {
            if (reference is not null && HasCalculatedPeaks(reference)) {
                reference.IsotopicPeaks = lists[GetIonAbundances(reference.Formula, reference.AdductType)];
            }
        }
    }

    private static bool HasCalculatedPeaks(MoleculeMsReference reference) {
        return reference.Formula is { Element2Count: { Count: > 0 } }
            && reference.IsotopicPeaks is { Count: > 0 } peaks
            && peaks[0]?.RelativeAbundance > 0;
    }

    private static List<IsotopicPeak> Create(double m1, double m2) {
        return new List<IsotopicPeak>(3) {
            new IsotopicPeak { RelativeAbundance = 100, },
            new IsotopicPeak { RelativeAbundance = 100 * m1, MassDifferenceFromMonoisotopicIon = MassDiffDictionary.CHNO_AverageStepSize, },
            new IsotopicPeak { RelativeAbundance = 100 * m2, MassDifferenceFromMonoisotopicIon = 2 * MassDiffDictionary.CHNO_AverageStepSize, },
        };
    }

    // Relative to M+0 = 1. A part with the abundances (a1, a2) and another with (b1, b2) give (a1 + b1, a2 + a1 * b1 + b2) together.
    private static (double M1, double M2) GetIonAbundances(Formula formula, AdductIon? adduct) {
        var m1 = formula.M1IsotopicAbundance;
        var m2 = formula.M2IsotopicAbundance;
        if (m1 <= 0 && m2 <= 0) {
            m1 = SevenGoldenRulesCheck.GetM1IsotopicAbundance(formula);
            m2 = SevenGoldenRulesCheck.GetM2IsotopicAbundance(formula);
        }
        if (adduct is null) {
            return (m1, m2);
        }

        var xmer = Math.Max(1, adduct.AdductIonXmer);
        m2 = xmer * m2 + xmer * (xmer - 1) / 2 * m1 * m1;
        m1 *= xmer;

        // An adduct that takes atoms away ([M+H-H2O]+) has negative abundances; the atoms that are left are then the other part.
        var ionM1 = Math.Max(0, m1 + adduct.M1Intensity);
        var ionM2 = Math.Max(0, m2 + adduct.M2Intensity + adduct.M1Intensity * (adduct.M1Intensity < 0 ? ionM1 : m1));
        return (ionM1, ionM2);
    }
}
