using CompMs.Common.Components;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace CompMs.MsdialCore.Algorithm.MassCalibration;

/// <summary>
/// Gives a product ion of an acquired library spectrum its theoretical m/z: the m/z of the one subformula of the
/// precursor ion that lies within a tolerance of the measured m/z.
/// </summary>
/// <remarks>
/// <para>
/// An acquired spectrum's fragment m/z carry the error of the instrument that recorded it, so they cannot be the
/// reference for another instrument's error. Its fragments are, however, pieces of the precursor ion, so each is one
/// of the precursor ion's subformulas, and a library spectrum recorded at high resolution lies within a few ppm of it.
/// Taking the subformula's m/z in place of the measured one gives the fragment a computed m/z, as MassBank Human does
/// with the formula of a library match as the upper bound (Matsuda et al., bioRxiv 2026).
/// </para>
/// <para>
/// The subformula is found from the library's m/z, not from the sample's: the library was recorded on another,
/// calibrated instrument, so a narrow tolerance holds it, whereas the sample's error is what is being measured and may
/// be tens of ppm. A fragment is given no m/z when no subformula lies within the tolerance, or when a subformula of
/// another m/z lies almost as near as the nearest, whether that other subformula lies within the tolerance or just
/// beyond it. Only singly charged precursor ions are taken; their fragments are taken as singly charged too.
/// </para>
/// <para>
/// A subformula whose ring-and-double-bond equivalent is below -1/2 is no candidate. The equivalent is counted with
/// the lowest valence of each element (C and Si 4; N, P and B 3; H, the halogens and the alkali metals 1; every other
/// element 2), so a phosphate or a sulfate reads lower than its structure: phosphocholine C5H15NO4P+ reads -1/2 and
/// stays a candidate. Odd-electron subformulas, whose equivalent is a whole number, are kept, since radical fragment
/// ions exist. Without this rule a precursor ion holding both P and N would give almost every fragment a twin, because
/// PNH3 and C4 differ by 0.31 mDa: the fatty acyl anion C18H33O2- of a phosphatidylethanolamine has C14H36NO2P-
/// (equivalent -2) 1.1 ppm away. The rule also drops ions that exist: NH4+ counts as a trivalent N with four
/// hydrogens, so the [M+NH4]+ ion of a saturated molecule reads -3/2, one below its [M+H]+, and is never given a
/// subformula. A fragment that keeps the NH4 reads one more than its precursor ion less the equivalent of the neutral
/// it lost: after the loss of a saturated neutral, which leaves it a ring or double bond more, it reads -1/2 and stays
/// a candidate, as glycerol's [M+NH4-H2O]+, C3H10NO2+, does; after the loss of a neutral with a ring or double bond
/// of its own, such as CO2, it reads -3/2 or less and is dropped.
/// </para>
/// </remarks>
public sealed class FragmentFormulaAssigner
{
    /// <summary>How far, in ppm, a library fragment may lie from its subformula.</summary>
    public const double DefaultTolerancePpm = 10d;

    /// <summary>
    /// How much farther, in ppm, the next subformula of another m/z must lie than the nearest for the nearest to be taken.
    /// At m/z 138 caffeine's C6H8N3O+ has a subformula of another m/z 9.7 ppm away, so a rule of one subformula within
    /// the tolerance would lose it. The next subformula is looked for up to this far beyond the tolerance, so a nearest
    /// subformula near the edge of the tolerance is refused when another lies just past the edge.
    /// </summary>
    public const double AmbiguityMarginPpm = 5d;

    /// <summary>How far, in ppm, the precursor ion built from the formula and adduct may lie from the adduct's own m/z.</summary>
    private const double CompositionConsistencyPpm = 1d;

    /// <summary>Subformula m/z closer than this, in Da, are the same m/z (different arrangements of equal mass do not exist).</summary>
    private const double DistinctMassDa = 1e-6;

    private const double MaximumCombinations = 5e6;

    internal const double ElectronMass = 0.00054857990946;

    private const double HydrogenMass = 1.00782503207;

    private static readonly Dictionary<string, double> Monoisotopic = new()
    {
        ["H"] = HydrogenMass, ["C"] = 12d, ["N"] = 14.0030740048, ["O"] = 15.99491461956, ["P"] = 30.97376163,
        ["S"] = 31.97207100, ["F"] = 18.99840322, ["Cl"] = 34.96885268, ["Br"] = 78.9183371, ["I"] = 126.904473,
        ["Si"] = 27.9769265325, ["Na"] = 22.9897692809, ["K"] = 38.96370668, ["Li"] = 7.01600455, ["B"] = 11.0093054,
        ["Se"] = 79.9165213,
    };

    // What one atom adds to twice the ring-and-double-bond equivalent: its lowest valence less 2. The elements not
    // listed (O, S, Se) are taken as divalent and add nothing; hydrogen adds -1.
    private static readonly Dictionary<string, int> TwiceEquivalentPerAtom = new()
    {
        ["C"] = 2, ["Si"] = 2, ["N"] = 1, ["P"] = 1, ["B"] = 1,
        ["F"] = -1, ["Cl"] = -1, ["Br"] = -1, ["I"] = -1, ["Na"] = -1, ["K"] = -1, ["Li"] = -1,
    };

    /// <summary>
    /// Twice the lowest ring-and-double-bond equivalent a candidate may have, which is -1/2. Twice the equivalent of a
    /// formula is 2 plus, over its atoms, each atom's valence less 2.
    /// </summary>
    private const int LowestTwiceEquivalent = -1;

    // Abbreviations that MS-DIAL's adduct names use for neutral molecules.
    private static readonly Dictionary<string, string> Abbreviations = new(StringComparer.Ordinal)
    {
        ["FA"] = "CH2O2", ["Hac"] = "C2H4O2", ["ACN"] = "C2H3N", ["MeOH"] = "CH4O", ["TFA"] = "C2HF3O2",
        ["DMSO"] = "C2H6OS", ["IsoProp"] = "C3H8O", ["HCOO"] = "CHO2", ["CH3COO"] = "C2H3O2",
    };

    private static readonly Regex ElementCount = new(@"([A-Z][a-z]?)(\d*)", RegexOptions.Compiled);
    private static readonly Regex AdductTerm = new(@"([+-])(\d*)([A-Za-z][A-Za-z0-9]*)", RegexOptions.Compiled);

    private readonly (double Mass, int Count, int TwiceEquivalent)[] _heavy;
    private readonly int _hydrogens;
    private readonly int _chargeSign;

    private FragmentFormulaAssigner(IReadOnlyDictionary<string, int> ion, int chargeSign) {
        Ion = ion;
        _chargeSign = chargeSign;
        _hydrogens = ion.TryGetValue("H", out var h) ? h : 0;
        _heavy = ion.Where(pair => pair.Key != "H" && pair.Value > 0)
            .Select(pair => (Monoisotopic[pair.Key], pair.Value, TwiceEquivalentPerAtom.TryGetValue(pair.Key, out var twice) ? twice : 0))
            .OrderByDescending(element => element.Item1)
            .ToArray();
        PrecursorIonMz = IonMz(ion.Sum(pair => Monoisotopic[pair.Key] * pair.Value));
    }

    /// <summary>The precursor ion's elements and their counts.</summary>
    public IReadOnlyDictionary<string, int> Ion { get; }

    /// <summary>The precursor ion's m/z as its elements give it.</summary>
    public double PrecursorIonMz { get; }

    /// <summary>The sign of the precursor ion's charge: 1 for a cation, -1 for an anion.</summary>
    public int ChargeSign => _chargeSign;

    /// <summary>
    /// The assigner for a library record's precursor ion, or null when its formula or adduct cannot be read into
    /// elements, the ion is not singly charged, or the elements disagree with the adduct's own m/z.
    /// </summary>
    public static FragmentFormulaAssigner? FromReference(MoleculeMsReference reference) {
        if (reference?.Formula is not { Mass: > 0d } formula
            || reference.AdductType is not { FormatCheck: true, ChargeNumber: 1, AdductIonXmer: > 0 } adduct
            || string.IsNullOrEmpty(adduct.AdductIonName)) {
            return null;
        }
        var molecule = ReadElements(formula.FormulaString);
        if (molecule is null) {
            return null;
        }
        var ion = molecule.ToDictionary(pair => pair.Key, pair => pair.Value * adduct.AdductIonXmer);
        var content = AdductContent(adduct.AdductIonName);
        if (content is null) {
            return null;
        }
        // The terms must read the whole content, each starting where the one before it ended, so no text is left unread.
        var consumed = 0;
        foreach (Match term in AdductTerm.Matches(content)) {
            if (term.Index != consumed) {
                return null;
            }
            var elements = Abbreviations.TryGetValue(term.Groups[3].Value, out var expanded) ? ReadElements(expanded) : ReadElements(term.Groups[3].Value);
            if (elements is null) {
                return null;
            }
            var times = 1;
            if (term.Groups[2].Value.Length > 0 && !int.TryParse(term.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out times)) {
                return null;
            }
            var sign = term.Groups[1].Value == "+" ? 1 : -1;
            foreach (var pair in elements) {
                ion[pair.Key] = (ion.TryGetValue(pair.Key, out var count) ? count : 0) + sign * times * pair.Value;
            }
            consumed = term.Index + term.Length;
        }
        if (consumed != content.Length || ion.Values.Any(count => count < 0)) {
            return null;
        }
        var chargeSign = adduct.IonMode == CompMs.Common.Enum.IonMode.Negative ? -1 : 1;
        var assigner = new FragmentFormulaAssigner(ion.Where(pair => pair.Value > 0).ToDictionary(pair => pair.Key, pair => pair.Value), chargeSign);
        var expected = adduct.ConvertToMz(formula.Mass);
        if (!(expected > 0d) || Math.Abs(assigner.PrecursorIonMz - expected) / expected * 1e6 > CompositionConsistencyPpm) {
            return null;
        }
        return assigner;
    }

    /// <summary>
    /// The m/z of the subformula nearest <paramref name="mz"/>, which must lie within <paramref name="tolerancePpm"/>;
    /// false when there is none, or when a subformula of another m/z lies less than <see cref="AmbiguityMarginPpm"/>
    /// farther, within the tolerance or beyond it. Subformulas whose ring-and-double-bond equivalent is below -1/2 are not
    /// counted (see the remarks of <see cref="FragmentFormulaAssigner"/>).
    /// </summary>
    public bool TryAssign(double mz, double tolerancePpm, out double theoreticalMz) {
        theoreticalMz = double.NaN;
        if (!(mz > 0d) || !(tolerancePpm > 0d) || _heavy.Aggregate(1d, (product, element) => product * (element.Count + 1)) > MaximumCombinations) {
            return false;
        }
        var tolerance = mz * tolerancePpm * 1e-6;
        // A subformula that could make the nearest one ambiguous lies less than the margin farther than the nearest,
        // and the nearest lies within the tolerance, so every such subformula lies within the tolerance plus the margin.
        var reach = mz * (tolerancePpm + AmbiguityMarginPpm) * 1e-6;
        // The neutral elements' mass of an ion at mz: the electron the cation lost, or the anion gained, put back.
        var target = mz + _chargeSign * ElectronMass;
        var found = new List<double>();
        Search(0, 0d, 2, target, reach, found);
        if (found.Count == 0) {
            return false;
        }
        var byDistance = found.OrderBy(mass => Math.Abs(mass - target)).ToList();
        var nearest = byDistance[0];
        if (Math.Abs(nearest - target) > tolerance) {
            return false;
        }
        var second = byDistance.Skip(1).FirstOrDefault(mass => Math.Abs(mass - nearest) > DistinctMassDa);
        if (second > 0d && (Math.Abs(second - target) - Math.Abs(nearest - target)) / mz * 1e6 < AmbiguityMarginPpm) {
            return false;
        }
        theoreticalMz = IonMz(nearest);
        return true;
    }

    // Adds to found the neutral mass of every subformula within reach of target whose ring-and-double-bond equivalent
    // is not below the lowest. twiceEquivalent is twice the equivalent of the heavy atoms chosen so far, before any
    // hydrogen; each hydrogen takes 1 from it.
    private void Search(int index, double mass, int twiceEquivalent, double target, double reach, List<double> found) {
        if (mass > target + reach) {
            return;
        }
        if (index == _heavy.Length) {
            var lowest = (int)Math.Ceiling((target - reach - mass) / HydrogenMass);
            var highest = Math.Min(
                Math.Min(_hydrogens, (int)Math.Floor((target + reach - mass) / HydrogenMass)),
                twiceEquivalent - LowestTwiceEquivalent);
            for (var h = Math.Max(0, lowest); h <= highest; h++) {
                var total = mass + h * HydrogenMass;
                if (total > 0d && Math.Abs(total - target) <= reach) {
                    found.Add(total);
                }
            }
            return;
        }
        var (elementMass, count, perAtom) = _heavy[index];
        for (var n = 0; n <= count; n++) {
            var next = mass + n * elementMass;
            if (next > target + reach) {
                break;
            }
            Search(index + 1, next, twiceEquivalent + n * perAtom, target, reach, found);
        }
    }

    private double IonMz(double neutralMass) => neutralMass - _chargeSign * ElectronMass;

    // The adduct's terms after the molecule, such as "-H-H2O" in [M-H-H2O]-, or null when the name does not read "[",
    // an optional multiplier and "M" before them. The terms are read from the name here because MS-DIAL's own reader
    // of this part drops every letter M, which turns DMSO into DSO.
    private static string? AdductContent(string name) {
        var open = name.IndexOf('[');
        var close = name.IndexOf(']');
        if (open < 0 || close < open) {
            return null;
        }
        var index = open + 1;
        while (index < close && char.IsDigit(name[index])) {
            index++;
        }
        if (index == close || name[index] != 'M') {
            return null;
        }
        return name.Substring(index + 1, close - index - 1).Trim();
    }

    // The elements of a formula such as C6H13NO2, or null when it holds anything else.
    internal static Dictionary<string, int>? ReadElements(string? text) {
        if (string.IsNullOrWhiteSpace(text)) {
            return null;
        }
        var counts = new Dictionary<string, int>();
        var consumed = 0;
        foreach (Match match in ElementCount.Matches(text)) {
            if (match.Index != consumed || !Monoisotopic.ContainsKey(match.Groups[1].Value)) {
                return null;
            }
            var count = 1;
            if (match.Groups[2].Value.Length > 0 && !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out count)) {
                return null;
            }
            counts[match.Groups[1].Value] = (counts.TryGetValue(match.Groups[1].Value, out var c) ? c : 0) + count;
            consumed = match.Index + match.Length;
        }
        return consumed == text!.Length && counts.Count > 0 ? counts : null;
    }
}
