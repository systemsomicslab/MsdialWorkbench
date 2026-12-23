using CompMs.Common.DataObj.Property;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.Common.FormulaGenerator.Parser;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests;

/// <summary>
/// A compound whose peaks are calculated from its formula: every isotopologue with its natural abundance, and with the
/// atoms of the label enriched in the labelled samples. Isotopologues of one nominal mass are one peak.
/// </summary>
internal sealed record FormulaCompound(string Name, string FormulaString)
{
    /// <summary>The lowest peak that a file holds.</summary>
    private const double MinimumHeight = 3000d;

    // Of each heavy isotope: the nominal and the exact mass above the light one, and its natural abundance.
    private static readonly Dictionary<string, (int Nominal, double Mass, double Abundance)[]> HeavyIsotopes = new()
    {
        ["C"] = [(1, MassDiffDictionary.C13_C12, .0107)],
        ["H"] = [(1, MassDiffDictionary.H2_H1, .000115)],
        ["N"] = [(1, MassDiffDictionary.N15_N14, .00364)],
        ["O"] = [(2, MassDiffDictionary.O18_O16, .00205), (1, 1.00421708, .00038)],
        ["S"] = [(2, MassDiffDictionary.S34_S32, .0425), (1, .99938781, .0075)],
    };

    // The element of each label, in the order of the names, "13C+15N" for example.
    private static readonly Dictionary<string, string> LabelToElement = new() { ["13C"] = "C", ["15N"] = "N", ["34S"] = "S", ["18O"] = "O", ["Deuterium"] = "H", };

    public Formula Formula { get; } = FormulaStringParcer.Convert2FormulaObjV2(FormulaString);
    public string Adduct { get; init; } = "[M+H]+";
    public double Rt { get; init; } = 5d;
    /// <summary>Whether the unlabelled ion is reference matched in the unlabelled files.</summary>
    public bool IsIdentified { get; init; }
    public AdductIon Ion => AdductIon.GetAdductIon(Adduct);
    public double Mz => Ion.ConvertToMz(Formula.Mass);

    public int Atoms(string label) => label.Split('+').Sum(name => AtomsOf(LabelToElement[name]));

    /// <summary>The m/z of the ion with every atom of the label replaced.</summary>
    public double FullyLabelledMz(string label) => Mz + label.Split('+').Sum(name => AtomsOf(LabelToElement[name]) * HeavyIsotopes[LabelToElement[name]][0].Mass) / Ion.ChargeNumber;

    /// <param name="enrichment">The part of the atoms that the label replaces; 0: the natural abundance.</param>
    public IEnumerable<(double Mz, double Height)> Peaks(string label, double enrichment) {
        const double total = 1e7;
        var labelled = label.Split('+').Select(name => LabelToElement[name]).ToHashSet();
        var profile = new[] { (Abundance: 1d, MassSum: 0d) };
        foreach (var (element, isotopes) in HeavyIsotopes) {
            var heavy = isotopes;
            if (enrichment > 0 && labelled.Contains(element)) {
                heavy = [(isotopes[0].Nominal, isotopes[0].Mass, enrichment)];
            }
            for (int i = 0; i < AtomsOf(element); i++) {
                profile = AddAtom(profile, heavy);
            }
        }
        return profile.Where(p => p.Abundance * total >= MinimumHeight)
            .Select(p => (Mz + p.MassSum / p.Abundance / Ion.ChargeNumber, p.Abundance * total)).ToArray();
    }

    private static (double Abundance, double MassSum)[] AddAtom((double Abundance, double MassSum)[] profile, (int Nominal, double Mass, double Abundance)[] heavy) {
        var result = new (double Abundance, double MassSum)[Math.Min(profile.Length + heavy.Max(isotope => isotope.Nominal), 200)];
        var light = 1 - heavy.Sum(isotope => isotope.Abundance);
        for (int i = 0; i < profile.Length; i++) {
            var (abundance, massSum) = profile[i];
            result[i].Abundance += abundance * light;
            result[i].MassSum += massSum * light;
            foreach (var isotope in heavy.Where(isotope => i + isotope.Nominal < result.Length)) {
                result[i + isotope.Nominal].Abundance += abundance * isotope.Abundance;
                result[i + isotope.Nominal].MassSum += (massSum + abundance * isotope.Mass) * isotope.Abundance;
            }
        }
        return result;
    }

    private int AtomsOf(string element) => element switch
    {
        "C" => Formula.Cnum,
        "H" => Formula.Hnum,
        "N" => Formula.Nnum,
        "O" => Formula.Onum,
        _ => Formula.Snum,
    } * Ion.AdductIonXmer;
}
