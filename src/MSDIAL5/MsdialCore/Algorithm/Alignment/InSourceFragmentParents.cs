using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Alignment;

/// <summary>
/// Compares an alignment spot with its likely parents over all analysis files: an in-source fragment is a product ion
/// of its parent wherever both were measured, and follows its abundance from sample to sample. Two compounds that happen
/// to coelute do not.
/// </summary>
internal sealed class InSourceFragmentParents
{
    /// <summary>The abundances are compared when both ions were detected in this many files.</summary>
    internal const int MinimumFiles = 5;
    /// <summary>They are compared when one of the ions varies this much (standard deviation of the natural logarithm).</summary>
    internal const double MinimumVariation = 0.4;
    /// <summary>The smallest correlation of the logarithmic heights of the ion and one of its parents.</summary>
    internal const double MinimumCorrelation = 0.5;

    private readonly IReadOnlyList<AlignmentSpotProperty> _spots;
    private readonly Dictionary<int, Dictionary<int, AlignmentSpotProperty>> _spotsByFile = new Dictionary<int, Dictionary<int, AlignmentSpotProperty>>();

    public InSourceFragmentParents(IReadOnlyList<AlignmentSpotProperty> spots) {
        _spots = spots;
    }

    /// <summary>
    /// The number of files without a judgment although the ion and one of its likely parents were detected and the parent
    /// has an MS/MS spectrum: the ion is not a product ion there, or the two do not coelute.
    /// </summary>
    public int CountFilesWithoutProductIon(AlignmentSpotProperty spot) {
        var parents = FindParents(spot);
        return Enumerable.Range(0, Count(spot)).Count(file =>
            IsDetected(spot.AlignedPeakProperties[file])
            && InSourceFragmentTag.GetEvidence(spot.AlignedPeakProperties[file].PeakCharacter) == InSourceFragmentEvidence.NotEvaluated
            && parents.Any(parent => file < Count(parent) && IsDetected(parent.AlignedPeakProperties[file]) && parent.AlignedPeakProperties[file].MS2RawSpectrumID >= 0));
    }

    /// <summary>The ion does not follow the parent found in most files, nor any other one.</summary>
    public bool IsContradicted(AlignmentSpotProperty spot) {
        var parents = FindParents(spot);
        return parents.Count > 0 && Follows(spot, parents[0]) == false && !parents.Skip(1).Any(parent => Follows(spot, parent) == true);
    }

    /// <summary>Whether the abundances correlate, or null if they are known in too few files or vary too little to tell.</summary>
    private static bool? Follows(AlignmentSpotProperty fragment, AlignmentSpotProperty parent) {
        var logHeights = fragment.AlignedPeakProperties.Zip(parent.AlignedPeakProperties, (f, p) => (Fragment: f, Parent: p))
            .Where(pair => IsDetected(pair.Fragment) && IsDetected(pair.Parent))
            .Select(pair => (Fragment: Math.Log(pair.Fragment.PeakHeightTop), Parent: Math.Log(pair.Parent.PeakHeightTop)))
            .ToArray();
        var x = logHeights.Select(pair => pair.Fragment).ToArray();
        var y = logHeights.Select(pair => pair.Parent).ToArray();
        if (x.Length < MinimumFiles || Math.Max(StandardDeviation(x), StandardDeviation(y)) < MinimumVariation) return null;
        return InSourceFragmentDetector.PearsonCorrelation(x, y) >= MinimumCorrelation;
    }

    /// <summary>The parents of the likely links, in the order of the number of files and the height.</summary>
    private List<AlignmentSpotProperty> FindParents(AlignmentSpotProperty spot) {
        var parents = new List<AlignmentSpotProperty>();
        for (var file = 0; file < Count(spot); file++) {
            foreach (var link in spot.AlignedPeakProperties[file].PeakCharacter?.PeakLinks ?? Enumerable.Empty<LinkedPeakFeature>()) {
                if (link.Character == PeakLinkFeatureEnum.FoundInUpperMsMs
                    && link.InSourceFragment == InSourceFragmentEvidence.Likely
                    && GetSpotsOfFile(file).TryGetValue(link.LinkedPeakID, out var parent)) {
                    parents.Add(parent);
                }
            }
        }
        return parents.GroupBy(parent => parent).OrderByDescending(group => group.Count()).ThenByDescending(group => group.Key.HeightAverage).Select(group => group.Key).ToList();
    }

    private Dictionary<int, AlignmentSpotProperty> GetSpotsOfFile(int file) {
        if (!_spotsByFile.TryGetValue(file, out var spots)) {
            spots = new Dictionary<int, AlignmentSpotProperty>();
            foreach (var spot in _spots) {
                if (file < Count(spot) && IsDetected(spot.AlignedPeakProperties[file])) {
                    spots[spot.AlignedPeakProperties[file].PeakID] = spot;
                }
            }
            _spotsByFile.Add(file, spots);
        }
        return spots;
    }

    private static int Count(AlignmentSpotProperty spot) => spot.AlignedPeakProperties?.Count ?? 0;

    // A cell without a detected peak has a negative peak ID; its height was filled from the raw data.
    private static bool IsDetected(AlignmentChromPeakFeature peak) => peak.PeakID >= 0 && peak.PeakHeightTop > 0d;

    private static double StandardDeviation(double[] values) {
        var mean = values.Average();
        return Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Length - 1));
    }
}
