using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Annotation;

/// <summary>
/// The total score of the searches that average their terms. Every term counts once; in lipidomics the isotope pattern counts a tenth.
/// </summary>
/// <remarks>
/// The lipids inside one m/z window differ by a few carbons, hydrogens and oxygens. Their isotope patterns differ less than a
/// measured pattern does from its own theory, so as a full term the pattern outvotes the m/z and puts a wrong composition
/// first. Sulfur, chlorine and bromine, which it tells apart well, are what metabolomics libraries have and lipid libraries
/// rarely do.
/// </remarks>
public static class AnnotationScoreAverage
{
    /// <summary>The weight of the isotope pattern; every other term weighs 1.</summary>
    public static double IsotopeWeight(TargetOmics omics) => omics == TargetOmics.Lipidomics ? .1 : 1;

    /// <summary>The weighted average of <paramref name="scores"/> and, where it was compared, the isotope pattern.</summary>
    public static double WithIsotope(IReadOnlyCollection<double> scores, MsScanMatchResult result, TargetOmics omics) {
        if (!result.IsIsotopeComparisonPerformed) {
            return scores.DefaultIfEmpty().Average();
        }
        var weight = IsotopeWeight(omics);
        // below 0 for the worst mismatches
        return (scores.Sum() + weight * Math.Max(0, result.IsotopeSimilarity)) / (scores.Count + weight);
    }
}
