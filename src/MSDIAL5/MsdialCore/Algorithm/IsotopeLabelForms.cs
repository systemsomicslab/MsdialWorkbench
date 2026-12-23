using CompMs.Common.DataObj.Property;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.MsdialCore.Parameter;
using System;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm;

/// <summary>
/// The labelled forms that one compound can have: how many of its atoms a label can replace, and how much heavier each
/// form is. A label of several elements, such as 13C+15N, replaces the atoms of each element separately.
/// </summary>
internal sealed class IsotopeLabelForms
{
    private readonly (int Atoms, double MassDifference)[] _elements;

    private IsotopeLabelForms((int Atoms, double MassDifference)[] elements) {
        _elements = elements;
        MaxCount = elements.Sum(element => element.Atoms);
        MaxMassShift = elements.Sum(element => element.Atoms * element.MassDifference);
    }

    /// <summary>The number of labels of the fully labelled form.</summary>
    public int MaxCount { get; }

    /// <summary>How much heavier the fully labelled form is.</summary>
    public double MaxMassShift { get; }

    /// <summary>
    /// Whether the forms can only be told from a formula. With several elements in a label, neither the number of labels nor
    /// the mass of a form follows from the mass of the compound.
    /// </summary>
    public static bool NeedsFormula(IsotopeElement label) => label.ElementName.Contains("+");

    /// <param name="molecules">How many molecules the ion holds: 2 for [2M+H]+.</param>
    public static IsotopeLabelForms OfFormula(Formula formula, int molecules, IsotopeElement label) {
        return new IsotopeLabelForms(ElementsOf(label, formula).Select(element => (element.Atoms * molecules, element.MassDifference)).ToArray());
    }

    /// <summary>The forms of an ion without a formula: the most atoms that a compound of this m/z may have, for each charge.</summary>
    public static IsotopeLabelForms OfUnknown(double mz, int charge, IsotopeElement label) {
        var elements = label.ElementName switch
        {
            "15N" => [(6, label.MassDifference)],
            "34S" => [(4, label.MassDifference)],
            _ => ElementsOf(label, IsotopeTracking.GetConsiderableFormulaFromAccurateMass(mz)),
        };
        return new IsotopeLabelForms(elements.Select(element => (element.Atoms * charge, element.MassDifference)).ToArray());
    }

    /// <summary>The form, or the compound without label, whose mass is nearest to <paramref name="massShift"/> above the latter.</summary>
    public (int Count, double MassShift) Nearest(double massShift) {
        var nearest = (Count: 0, MassShift: 0d);
        Search(1, 0, 0d);
        return nearest;

        // Tries every number of atoms of the later elements. That of the first element follows from the rest of the mass.
        void Search(int element, int count, double shift) {
            if (element < _elements.Length) {
                for (int i = 0; i <= _elements[element].Atoms; i++) {
                    Search(element + 1, count + i, shift + i * _elements[element].MassDifference);
                }
                return;
            }
            var (atoms, difference) = _elements[0];
            var first = Math.Max(0, Math.Min(atoms, (int)Math.Round((massShift - shift) / difference)));
            shift += first * difference;
            if (Math.Abs(shift - massShift) < Math.Abs(nearest.MassShift - massShift)) {
                nearest = (count + first, shift);
            }
        }
    }

    private static (int Atoms, double MassDifference)[] ElementsOf(IsotopeElement label, Formula formula) {
        var carbon = (formula.Cnum, MassDiffDictionary.C13_C12);
        var nitrogen = (formula.Nnum, MassDiffDictionary.N15_N14);
        var sulfur = (formula.Snum, MassDiffDictionary.S34_S32);
        return label.ElementName switch
        {
            "13C" => [(formula.Cnum, label.MassDifference)],
            "15N" => [(formula.Nnum, label.MassDifference)],
            "34S" => [(formula.Snum, label.MassDifference)],
            "18O" => [(formula.Onum, label.MassDifference)],
            "Deuterium" => [(formula.Hnum, label.MassDifference)],
            "13C+15N" => [carbon, nitrogen],
            "13C+34S" => [carbon, sulfur],
            "15N+34S" => [nitrogen, sulfur],
            "13C+15N+34S" => [carbon, nitrogen, sulfur],
            _ => [(15, label.MassDifference)],
        };
    }
}
