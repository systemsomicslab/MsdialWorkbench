using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Extension;
using CompMs.Common.Interfaces;
using CompMs.Common.Utility;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment;

public class LcmsPeakJoiner : IPeakJoiner
{
    private static readonly IComparer<IMSScanProperty> Comparer = CompositeComparer.Build(MassComparer.Comparer, ChromXsComparer.RTComparer);

    private readonly double _mztol;
    private readonly double _rttol;
    private readonly double _mzfactor;
    private readonly double _rtfactor;
    private readonly double _mzbucket;
    private readonly double _rtbucket;
    private readonly int _mzwidth;
    private readonly int _rtwidth;
    private readonly AlignmentBaseParameter _parameter;
    private readonly IFeatureAccessor<ChromatogramPeakFeature> _accessor;
    private readonly IMatchResultEvaluator<MsScanMatchResult> _evaluator;
    private readonly IProgress<int>? _progress;

    public LcmsPeakJoiner(AlignmentBaseParameter parameter, IFeatureAccessor<ChromatogramPeakFeature> accessor, IMatchResultEvaluator<MsScanMatchResult> evaluator, IProgress<int>? progress = null) {
        _parameter = parameter;
        _accessor = accessor;
        _evaluator = evaluator;
        _progress = progress;

        _rttol = parameter.RetentionTimeAlignmentTolerance;
        _rtfactor = parameter.RetentionTimeAlignmentFactor;
        _rtbucket = _rttol * 2;
        _rtwidth = (int)Math.Ceiling(_rttol / _rtbucket);
        _mztol = parameter.Ms1AlignmentTolerance;
        _mzfactor = parameter.Ms1AlignmentFactor;
        _mzbucket = _mztol * 2;
        _mzwidth = (int)Math.Ceiling(_mztol / _mzbucket);
    }

    private bool IsSimilarTo(IMSScanProperty x, IMSScanProperty y) {
        return Math.Abs(x.PrecursorMz - y.PrecursorMz) <= _mztol && Math.Abs(x.ChromXs.RT.Value - y.ChromXs.RT.Value) <= _rttol;
    }

    private double GetSimilality(IMSScanProperty x, IMSScanProperty y) {
        return _mzfactor * Math.Exp(-.5 * Math.Pow((x.PrecursorMz - y.PrecursorMz) / _mztol, 2))
             + _rtfactor * Math.Exp(-0.5 * Math.Pow((x.ChromXs.RT.Value - y.ChromXs.RT.Value) / _rttol, 2));
    }

    public List<AlignmentSpotProperty> Join(IReadOnlyList<AnalysisFileBean> analysisFiles, int referenceId, DataAccessor _) {
        // test process from 0 to 20
        List<ChromatogramPeakFeature> master;
        ISet<ChromatogramPeakFeature> sideMasters;
        using (StageTiming.Measure(null, "alignment master list")) {
            master = GetMasterList(analysisFiles, referenceId, _accessor, out sideMasters);
        }

        // test process from 20 to 40
        List<AlignmentSpotProperty> spots;
        using (StageTiming.Measure(null, "alignment join all")) {
            spots = JoinAll(master, sideMasters, analysisFiles, _accessor);
            if (_parameter.JoinDividedRows) {
                using var log = DividedRowJoinLog.Open(Environment.GetEnvironmentVariable(DividedRowJoinLog.EnvironmentVariable), Console.Error);
                var joiner = new DividedRowJoiner(_parameter, analysisFiles, _evaluator, log);
                spots = joiner.Join(spots);
                Console.WriteLine($"Divided rows at alignment: {joiner.JoinedRows} rows were joined to another row. {joiner.LeftOutPeaks} detected peaks were left out, because their file has a higher peak in the same row.");
            }
        }
        return spots;
    }

    /// <summary>The peaks that open the rows.</summary>
    /// <param name="sideMasters">Those that opened a row beside another one. <see cref="SideRowJoiner"/> decides which of these rows stay.</param>
    public List<ChromatogramPeakFeature> GetMasterList(IReadOnlyList<AnalysisFileBean> analysisFiles, int referenceId, IFeatureAccessor<ChromatogramPeakFeature> accessor, out ISet<ChromatogramPeakFeature> sideMasters) {
        sideMasters = new HashSet<ChromatogramPeakFeature>();
        var referenceFile = analysisFiles.FirstOrDefault(file => file.AnalysisFileId == referenceId);
        if (referenceFile is null) return [];

        IEnumerable<ChromatogramPeakFeature> scans = accessor.GetMSScanProperties(referenceFile);
        if (_parameter.UseRefMatchedPeaksOnly) {
            scans = scans.Where(prop => prop.IsReferenceMatched(_evaluator));
        }
        var master = scans
            .GroupBy(GetBucket)
            .ToDictionary(group => group.Key, group => group.ToList());

        var counter = 0;
        ReportProgress reporter = ReportProgress.FromLength(_progress, 0.0, 20.0);
        foreach (var analysisFile in analysisFiles) {
            reporter.Report(++counter, analysisFiles.Count - 1);
            if (analysisFile.AnalysisFileId == referenceFile.AnalysisFileId) {
                continue;
            }

            IEnumerable<ChromatogramPeakFeature> target = accessor.GetMSScanProperties(analysisFile);
            if (_parameter.UseRefMatchedPeaksOnly) {
                target = target.Where(prop => prop.IsReferenceMatched(_evaluator));
            }
            MergeChromatogramPeaks(master, target, sideMasters);
        }

        return master.Values.SelectMany(props => props).ToList();
    }

    /// <summary>
    /// Adds to the master list the peaks of one file that have no place in it yet.
    /// </summary>
    /// <remarks>
    /// Two peaks of one file are not one ion, so a master takes one peak of the file, the most similar pair first.
    /// A peak that is left over becomes a master of its own, unless it is not higher than the peaks of its file that
    /// took the places it fits: that is mostly a shoulder. So a small side peak that was listed first, from a file that
    /// shows little else such as a blank, never keeps the main peak beside it out of the alignment.
    /// </remarks>
    private void MergeChromatogramPeaks(IDictionary<(int, int), List<ChromatogramPeakFeature>> master, IEnumerable<ChromatogramPeakFeature> targets, ISet<ChromatogramPeakFeature> sideMasters) {
        var peaks = targets.ToList();
        var pairs = new List<(double Similarity, ChromatogramPeakFeature Master, int Peak)>();
        for (int i = 0; i < peaks.Count; i++) {
            foreach (var candidate in FindSimilarMasters(master, peaks[i])) {
                pairs.Add((GetSimilality(candidate, peaks[i]), candidate, i));
            }
        }

        var placed = new bool[peaks.Count];
        var peakOnMaster = new Dictionary<ChromatogramPeakFeature, ChromatogramPeakFeature>();
        foreach (var pair in pairs.OrderByDescending(pair => pair.Similarity)) {
            if (placed[pair.Peak] || peakOnMaster.ContainsKey(pair.Master)) {
                continue;
            }
            placed[pair.Peak] = true;
            peakOnMaster.Add(pair.Master, peaks[pair.Peak]);
        }

        // Every master that a left over peak fits has taken another peak of the file, or the peak would be there.
        var isLowerThanOther = new bool[peaks.Count];
        foreach (var pair in pairs) {
            if (!placed[pair.Peak] && peaks[pair.Peak].PeakHeightTop <= peakOnMaster[pair.Master].PeakHeightTop) {
                isLowerThanOther[pair.Peak] = true;
            }
        }

        for (int i = 0; i < peaks.Count; i++) {
            if (!placed[i] && !isLowerThanOther[i]) {
                if (FindSimilarMasters(master, peaks[i]).Any()) {
                    sideMasters.Add(peaks[i]);
                }
                AddToMaster(master, peaks[i]);
            }
        }
    }

    private IEnumerable<ChromatogramPeakFeature> FindSimilarMasters(IDictionary<(int, int), List<ChromatogramPeakFeature>> master, ChromatogramPeakFeature target) {
        var (rtTarget, mzTarget) = GetBucket(target);
        for(int rtIdc = rtTarget - _rtwidth; rtIdc <= rtTarget + _rtwidth; rtIdc++) { // in many case, rtIdc is from rtTarget - 1 to rtTarget + 1
            for(int mzIdc = mzTarget - _mzwidth; mzIdc <= mzTarget + _mzwidth; mzIdc++) { // in many case, mzIdc is from mzTarget - 1 to mzTarget + 1
                if (master.TryGetValue((rtIdc, mzIdc), out var candidates)) {
                    foreach (var candidate in candidates) {
                        if (IsSimilarTo(candidate, target)) {
                            yield return candidate;
                        }
                    }
                }
            }
        }
    }

    private void AddToMaster(IDictionary<(int, int), List<ChromatogramPeakFeature>> master, ChromatogramPeakFeature target) {
        var bucket = GetBucket(target);
        if (!master.TryGetValue(bucket, out var peaks)) {
            master[bucket] = peaks = [];
        }
        peaks.Add(target);
    }

    private (int, int) GetBucket(IMSScanProperty scan) {
        return ((int)Math.Ceiling(scan.ChromXs.RT.Value / _rtbucket), (int)Math.Ceiling(scan.PrecursorMz / _mzbucket));
    }

    private List<AlignmentSpotProperty> JoinAll(List<ChromatogramPeakFeature> master, ISet<ChromatogramPeakFeature> sideMasters, IReadOnlyList<AnalysisFileBean> analysisFiles, IFeatureAccessor<ChromatogramPeakFeature> accessor) {
        master = master.OrderBy(prop => (prop.PrecursorMz, prop.ChromXs.RT.Value)).ToList();
        var result = GetSpots(master, analysisFiles);
        var counter = 0;
        ReportProgress reporter = ReportProgress.FromLength(_progress, 20.0, 20.0);
        foreach (var analysisFile in analysisFiles) {
            reporter.Report(++counter, analysisFiles.Count - 1);
            var chromatogram = accessor.GetMSScanProperties(analysisFile);
            AlignPeaksToMaster(result, master, chromatogram, analysisFile.AnalysisFileId);
        }

        return JoinSideRows(result, new SideRowJoiner(master, sideMasters, _parameter));
    }

    private static List<AlignmentSpotProperty> JoinSideRows(List<AlignmentSpotProperty> spots, SideRowJoiner sideRows) {
        if (!sideRows.HasSideRows) {
            return spots;
        }
        for (var i = 0; i < spots.Count; i++) {
            if (!sideRows.IsNeeded(i)) {
                continue;
            }
            var peaks = spots[i].AlignedPeakProperties;
            for (var file = 0; file < peaks.Count; file++) {
                if (peaks[file].PeakID >= 0) {
                    sideRows.Add(i, file, peaks[file].Mass, peaks[file].ChromXsTop.RT.Value, peaks[file].PeakHeightTop, peaks[file].PeakCharacter.IsotopeWeightNumber > 0);
                }
            }
        }

        var rowOf = sideRows.Join();
        for (var i = 0; i < spots.Count; i++) {
            if (rowOf[i] == i) {
                continue;
            }
            // Both rows list the same files in the same order.
            var given = spots[i].AlignedPeakProperties;
            var peaks = spots[rowOf[i]].AlignedPeakProperties;
            for (var file = 0; file < peaks.Count; file++) {
                if (given[file].PeakID >= 0 && (peaks[file].PeakID < 0 || given[file].PeakHeightTop > peaks[file].PeakHeightTop)) {
                    peaks[file] = given[file];
                }
            }
        }
        return spots.Where((_, i) => rowOf[i] == i).ToList();
    }

    public void AlignPeaksToMaster(List<AlignmentSpotProperty> spots, List<ChromatogramPeakFeature> masters, List<ChromatogramPeakFeature> targets, int fileId) {
        var n = masters.Count;
        var maxMatchs = new double[n];
        var dummy = new ChromatogramPeakFeature(); // dummy instance for binary search.

        foreach (var target in targets) {
            int? matchIdx = null;
            double matchFactor = double.MinValue;
            dummy.ChromXs = new ChromXs(target.ChromXs.RT.Value - _rttol, ChromXType.RT);
            dummy.PrecursorMz = target.PrecursorMz - _mztol;
            var lo = masters.LowerBound(dummy, Comparer);
            dummy.ChromXs.RT = new RetentionTime(target.ChromXs.RT.Value + _rttol, dummy.ChromXs.RT.Unit);
            dummy.PrecursorMz = target.PrecursorMz + _mztol;
            for (var i = lo; i < n; i++) {
                if (Comparer.Compare(masters[i], dummy) > 0)
                    break;
                if (!IsSimilarTo(masters[i], target))
                    continue;
                var factor = GetSimilality(masters[i], target);
                if (factor > maxMatchs[i] && factor > matchFactor) {
                    matchIdx = i;
                    matchFactor = factor;
                }
            }
            if (matchIdx.HasValue) {
                // Only the master the peak joins records its score (see PeakJoiner.AlignPeaksToMaster).
                maxMatchs[matchIdx.Value] = matchFactor;
                DataObjConverter.SetAlignmentChromPeakFeatureFromChromatogramPeakFeature(spots[matchIdx.Value].AlignedPeakProperties[fileId], target);
            }
        }
    }

    private static List<AlignmentSpotProperty> GetSpots(IReadOnlyCollection<IMSScanProperty> masters, IEnumerable<AnalysisFileBean> analysisFiles) {
        var masterId = 0;
        return InitSpots(masters, analysisFiles, ref masterId);
    }

    private static List<AlignmentSpotProperty> InitSpots(IEnumerable<IMSScanProperty> scanProps,
        IEnumerable<AnalysisFileBean> analysisFiles, ref int masterId, int parentId = -1) {

        if (scanProps is null) return [];

        var spots = new List<AlignmentSpotProperty>();
        foreach ((var scanProp, var localId) in scanProps.WithIndex()) {
            var spot = new AlignmentSpotProperty
            {
                MasterAlignmentID = masterId++,
                AlignmentID = localId,
                ParentAlignmentID = parentId,
                TimesCenter = scanProp.ChromXs, // temporary, after alignment, set true center.
                MassCenter = scanProp.PrecursorMz, // temporary, after alignment, set true center.
                IonMode = scanProp.IonMode,
                InternalStandardAlignmentID = -1
            };

            var peaks = new List<AlignmentChromPeakFeature>();
            foreach (var file in analysisFiles) {
                peaks.Add(new AlignmentChromPeakFeature
                {
                    MasterPeakID = -1,
                    PeakID = -1,
                    FileID = file.AnalysisFileId,
                    FileName = file.AnalysisFileName,
                    IonMode = scanProp.IonMode,
                });
            }
            spot.AlignedPeakProperties = peaks;

            if (scanProp is ChromatogramPeakFeature chrom) {
                spot.AlignmentDriftSpotFeatures = InitSpots(chrom.DriftChromFeatures, analysisFiles, ref masterId, spot.AlignmentID);
            }

            spots.Add(spot);
        }

        return spots;
    }
}
