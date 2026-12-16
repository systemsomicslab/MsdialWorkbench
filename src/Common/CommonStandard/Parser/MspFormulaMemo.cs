using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using System;
using System.Collections.Generic;

namespace CompMs.Common.Parser
{
    /// <summary>
    /// The formula of MSP records by formula text, for one <see cref="MspFileParser.MspFileReader(string, bool)"/>
    /// call: the parsed <see cref="Formula"/> with its M1/M2 abundances and the isotope profile, kept once per
    /// distinct text and copied into every later record with that text. A library repeats a few tens of thousands
    /// of formulas over hundreds of thousands of records, and each parse runs about thirty regular expressions and an
    /// isotope convolution.
    /// </summary>
    /// <remarks>
    /// What is kept is a function of the text alone: the formula parser, the M1/M2 abundances and the isotope
    /// calculation read only the text and the static IUPAC table. Only results that imported and got an isotope
    /// profile are kept; a null formula, one that did not import, a missing profile (which also writes its message
    /// to the console) or an exception is read again, as before, for every record. The memo keeps copies of its own
    /// and gives every record new objects, so no Formula, element dictionary, isotope list or isotopic peak is shared
    /// between records or with the memo.
    /// </remarks>
    internal sealed class MspFormulaMemo
    {
        private readonly Dictionary<string, (Formula Formula, List<IsotopicPeak> IsotopicPeaks)> _byText =
            new Dictionary<string, (Formula, List<IsotopicPeak>)>(StringComparer.Ordinal);

        /// <summary>The number of formula texts kept.</summary>
        public int Count => _byText.Count;

        /// <summary>
        /// Gives <paramref name="record"/> copies of the formula and isotope profile kept for
        /// <paramref name="formulaText"/>, as reading it again would; false, changing nothing, when none are kept.
        /// </summary>
        public bool TryApply(MoleculeMsReference record, string formulaText) {
            if (!_byText.TryGetValue(formulaText, out var kept)) {
                return false;
            }
            record.Formula = Copy(kept.Formula);
            record.IsotopicPeaks = Copy(kept.IsotopicPeaks);
            return true;
        }

        /// <summary>Keeps copies of a formula read from <paramref name="formulaText"/> and its isotope profile.</summary>
        public void Add(string formulaText, Formula formula, List<IsotopicPeak> isotopicPeaks) {
            _byText[formulaText] = (Copy(formula), Copy(isotopicPeaks));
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

        internal static List<IsotopicPeak> Copy(List<IsotopicPeak> source) {
            var copy = new List<IsotopicPeak>(source.Count);
            foreach (var peak in source) {
                copy.Add(peak is null ? null : new IsotopicPeak(peak));
            }
            return copy;
        }
    }
}
