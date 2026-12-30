using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Result;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Alignment;

/// <summary>
/// Finds the alignment rows whose peaks are isotopes (M + n) of the peaks of another row, although the file that gives the
/// row its name says otherwise.
/// </summary>
/// <remarks>
/// <para>
/// A row takes its name and its isotope number from one file. An isotope is not searched in the libraries. So the one file
/// where the peak is not labelled as an isotope names the row, for example a blank with a small ion at this m/z. The row then
/// stayed in the alignment with the heights of the isotopes of all other files.
/// </para>
/// <para>
/// The labels of the peaks alone are not enough to remove a row. They allow a wide m/z error, a time difference of 0.06 min and
/// a high isotope, so an ion that is not an isotope can have the label in most of the files. An example is a lipid beside the
/// one with a double bond more: its m/z is 9 mDa above the M + 2 of the other lipid. So here a peak counts as an isotope only
/// when its distance from M agrees with 13C (<see cref="MaximumMassError"/>, or the MS1 tolerance when that is smaller), when
/// it has the retention time of M (<see cref="MaximumTimeDifference"/>), and when its height is mostly that of the isotope
/// (<see cref="MaximumExcess"/>).
/// </para>
/// <para>
/// A row is found when more than half of its detected peaks, the highest one included, are such isotopes of one other row, and
/// that row stays in the alignment. The highest peak decides because the heights of the row are what a user reads: a row
/// whose highest peak is an ion of its own is the row of that ion.
/// </para>
/// </remarks>
public sealed class IsotopeRowFinder
{
    /// <summary>
    /// The highest accepted height of an isotope relative to M, as a multiple of that of an alkane with the same mass. A real
    /// compound has less carbon than the alkane, and its isotopes have about 0.75 times that height. So at 1.5 no more than
    /// about half of the height comes from another ion at the same place.
    /// </summary>
    internal const double MaximumExcess = 1.5;

    /// <summary>
    /// The largest accepted error of the distance from M in Da: half of the 8.9 mDa between M + 2 and an ion with two hydrogens
    /// more. Beyond it, the peak is nearer to that ion than to the isotope. The error of the mass itself matters little here,
    /// because M and the isotope are measured in the same spectra.
    /// </summary>
    internal static readonly double MaximumMassError = MassDiffDictionary.HydrogenMass - MassDiffDictionary.C13_C12;

    /// <summary>
    /// The largest accepted difference of the retention times of the isotope and M in minutes. An isotope elutes together with
    /// its M. Half of what the labels allow is enough for the error of the peak tops.
    /// </summary>
    internal const double MaximumTimeDifference = 0.03;

    private readonly double _mzTolerance;
    private readonly IupacDatabase _iupac;
    private readonly Dictionary<AlignmentSpotProperty, Tally> _tallies = [];
    private readonly Dictionary<(int Mass, int Number), double> _expectedRatios = [];

    /// <param name="mzTolerance">The m/z tolerance of the MS1 peaks.</param>
    /// <param name="iupac">The natural abundances of the isotopes.</param>
    public IsotopeRowFinder(double mzTolerance, IupacDatabase iupac) {
        _mzTolerance = mzTolerance;
        _iupac = iupac;
    }

    /// <summary>Adds the detected peaks of one file, each with its row. Peaks from gap filling are left out.</summary>
    public void AddFile(IReadOnlyCollection<(AlignmentSpotProperty Row, AlignmentChromPeakFeature Peak)> detectedPeaks) {
        var peaksById = new Dictionary<int, (AlignmentSpotProperty Row, AlignmentChromPeakFeature Peak)>(detectedPeaks.Count);
        foreach (var item in detectedPeaks) {
            peaksById[item.Peak.PeakID] = item;
        }
        foreach (var (row, peak) in detectedPeaks) {
            if (!_tallies.TryGetValue(row, out var tally)) {
                _tallies.Add(row, tally = new Tally());
            }
            var isIsotope = peaksById.TryGetValue(peak.PeakCharacter.IsotopeParentPeakID, out var parent) && IsIsotopeOf(peak, parent.Peak);
            tally.Add(peak, isIsotope ? parent.Row : null);
        }
    }

    /// <summary>
    /// The rows of isotopes among <paramref name="rows"/>, each with its highest peak. A row that the refinement removes
    /// anyway, because the file that names it says it is an isotope, is not among them, and neither is a row that a person
    /// has named.
    /// </summary>
    /// <param name="rows">The rows that are in the alignment.</param>
    /// <param name="evaluator">Judges the annotation of the rows.</param>
    public IReadOnlyDictionary<AlignmentSpotProperty, AlignmentChromPeakFeature> Find(IEnumerable<AlignmentSpotProperty> rows, IMatchResultEvaluator<MsScanMatchResult> evaluator) {
        var staying = new HashSet<AlignmentSpotProperty>(rows.Where(row => row.PeakCharacter.IsotopeWeightNumber <= 0 || row.IsReferenceMatched(evaluator)));
        var isotopes = staying
            .Where(row => _tallies.TryGetValue(row, out var tally) && tally.IsotopeOf is not null && staying.Contains(tally.IsotopeOf) && !IsNamedByPerson(row))
            .ToDictionary(row => row, row => _tallies[row]);
        return isotopes
            .Where(pair => !isotopes.ContainsKey(pair.Value.IsotopeOf!))
            .ToDictionary(pair => pair.Key, pair => pair.Value.HighestIsotope!);
    }

    private bool IsIsotopeOf(AlignmentChromPeakFeature peak, AlignmentChromPeakFeature parent) {
        var number = peak.PeakCharacter.IsotopeWeightNumber;
        if (number <= 0) {
            return false;
        }
        var charge = Math.Max(1, Math.Abs(peak.PeakCharacter.Charge));
        return Math.Abs(peak.Mass - parent.Mass - number * MassDiffDictionary.C13_C12 / charge) <= Math.Min(_mzTolerance, MaximumMassError / charge)
            && Math.Abs(peak.ChromXsTop.RT.Value - parent.ChromXsTop.RT.Value) <= MaximumTimeDifference
            && peak.PeakHeightTop <= MaximumExcess * ExpectedRatio((int)(parent.Mass * charge), number) * parent.PeakHeightTop;
    }

    private double ExpectedRatio(int mass, int number) {
        if (!_expectedRatios.TryGetValue((mass, number), out var ratio)) {
            _expectedRatios.Add((mass, number), ratio = IsotopeEstimator.GetExpectedIsotopeRatio(mass, number, _iupac));
        }
        return ratio;
    }

    private static bool IsNamedByPerson(AlignmentSpotProperty row) {
        return row.MatchResults.IsManuallyModifiedRepresentative && !row.MatchResults.IsUnknown;
    }

    /// <summary>What the files say about one row.</summary>
    private sealed class Tally
    {
        private readonly Dictionary<AlignmentSpotProperty, int> _isotopesByParent = [];
        private int _detected;
        private double _height = double.MinValue;
        private AlignmentSpotProperty? _parentOfHighest;

        /// <summary>The highest peak of the row, when it is an isotope.</summary>
        public AlignmentChromPeakFeature? HighestIsotope { get; private set; }

        /// <summary>The row that has the M of most of the peaks, the highest one included, or null.</summary>
        public AlignmentSpotProperty? IsotopeOf => _parentOfHighest is not null && _isotopesByParent[_parentOfHighest] * 2 > _detected ? _parentOfHighest : null;

        public void Add(AlignmentChromPeakFeature peak, AlignmentSpotProperty? parent) {
            _detected++;
            if (parent is not null) {
                _isotopesByParent.TryGetValue(parent, out var count);
                _isotopesByParent[parent] = count + 1;
            }
            if (peak.PeakHeightTop > _height) {
                _height = peak.PeakHeightTop;
                _parentOfHighest = parent;
                HighestIsotope = parent is null ? null : peak;
            }
        }
    }
}
