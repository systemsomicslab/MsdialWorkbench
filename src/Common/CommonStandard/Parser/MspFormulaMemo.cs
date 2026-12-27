using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using System;
using System.Collections.Generic;

namespace CompMs.Common.Parser;

/// <summary>
/// The formula of MSP records by formula text, for one <see cref="MspFileParser.MspFileReader(string, bool)"/>
/// call: the parsed <see cref="Formula"/> with its M1/M2 abundances, kept once per distinct text and copied into
/// every later record with that text. A library repeats a few tens of thousands of formulas over hundreds of
/// thousands of records, and each parse runs about thirty regular expressions.
/// </summary>
/// <remarks>
/// What is kept is a function of the text alone: the formula parser and the M1/M2 abundances read only the text.
/// Only formulas that imported are kept; a null formula, one that did not import or an exception is read again, as
/// before, for every record. The memo keeps copies of its own and gives every record new objects, so no Formula or
/// element dictionary is shared between records or with the memo.
/// </remarks>
internal sealed class MspFormulaMemo
{
    private readonly Dictionary<string, Formula> _byText = new Dictionary<string, Formula>(StringComparer.Ordinal);

    /// <summary>The number of formula texts kept.</summary>
    public int Count => _byText.Count;

    /// <summary>
    /// Gives <paramref name="record"/> a copy of the formula kept for <paramref name="formulaText"/>, as reading it
    /// again would; false, changing nothing, when none is kept.
    /// </summary>
    public bool TryApply(MoleculeMsReference record, string formulaText) {
        if (!_byText.TryGetValue(formulaText, out var kept)) {
            return false;
        }
        record.Formula = Copy(kept);
        return true;
    }

    /// <summary>Keeps a copy of a formula read from <paramref name="formulaText"/>.</summary>
    public void Add(string formulaText, Formula formula) {
        _byText[formulaText] = Copy(formula);
    }

    // Every member Formula stores: the element counts (Cnum, C13num, ... read and write Element2Count), filled in
    // the source's enumeration order so the copy enumerates and serializes in the same order, and the rest.
    internal static Formula Copy(Formula source) {
        Dictionary<string, int> element2Count = null;
        if (source.Element2Count != null) {
            element2Count = new Dictionary<string, int>(source.Element2Count.Count, source.Element2Count.Comparer);
            foreach (var pair in source.Element2Count) {
                element2Count.Add(pair.Key, pair.Value);
            }
        }
        return new Formula {
            Element2Count = element2Count,
            FormulaString = source.FormulaString,
            Mass = source.Mass,
            M1IsotopicAbundance = source.M1IsotopicAbundance,
            M2IsotopicAbundance = source.M2IsotopicAbundance,
            TmsCount = source.TmsCount,
            MeoxCount = source.MeoxCount,
            IsCorrectlyImported = source.IsCorrectlyImported,
        };
    }
}
