using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment;

public class LcmsGapFiller : IGapFiller
{
    private SmoothingMethod _smoothingMethod;
    private int _smoothingLevel;
    private bool _isForceInsert; 
    private readonly double _mzTol, _rtTol;
    private readonly bool _reachesAllPeaksOfRow;
    private readonly AlignmentRetentionTimeCorrectionCollection? _alignmentRtCorrection;

    public LcmsGapFiller(double rtTol, double mzTol, SmoothingMethod smoothingMethod, int smoothingLevel, bool isForceInsert) {
        _rtTol = rtTol;
        _mzTol = mzTol;
        _smoothingMethod = smoothingMethod;
        _smoothingLevel = smoothingLevel;
        _isForceInsert = isForceInsert;
    }

    public LcmsGapFiller(
        MsdialLcmsParameter param,
        AlignmentRetentionTimeCorrectionCollection? alignmentRtCorrection = null)
        : this(param.RetentionTimeAlignmentTolerance, param.CentroidMs1Tolerance, param.SmoothingMethod,
              param.SmoothingLevel, param.IsForceInsertForGapFilling) {
        _alignmentRtCorrection = alignmentRtCorrection;
        _reachesAllPeaksOfRow = param.AlignmentBaseParam.JoinDividedRows;
    }

    public void GapFill(Ms1Spectra ms1Spectra, RawSpectra rawSpectra, IReadOnlyList<RawSpectrum> spectra, AlignmentSpotProperty spot, int fileID) {
        GapFill(ms1Spectra, spot, fileID);
    }

    public void GapFill(Ms1Spectra ms1Spectra, AlignmentSpotProperty spot, int fileID) {
        var peaks = spot.AlignedPeakProperties;
        var detected = peaks.Where(peak => peak.PeakID >= 0).ToArray();

        var target = peaks.First(peak => peak?.FileID == fileID);
        target.PeakShape.EstimatedNoise = GetEstimatedNoise(detected);

        var rtCenter = new ChromXs(new RetentionTime(detected.Average(peak => peak.ChromXsTop.RT.Value), ChromXUnit.Min))
        {
            Mz = new MzValue(detected.Argmax(peak => peak.PeakHeightTop).Mass),
        };
        var peakWidth = detected.Max(peak => peak.PeakWidth(ChromXType.RT));
        // A joined row holds peaks that lie farther from its center than the tolerance. Its gaps are looked for as far away.
        var reach = _reachesAllPeaksOfRow
            ? Math.Max(_rtTol, detected.Max(peak => Math.Abs(peak.ChromXsTop.RT.Value - rtCenter.RT.Value)))
            : _rtTol;
        GapFillWithRtMapping(target, ms1Spectra, rtCenter, peakWidth, reach, fileID);
    }

    public void GapFill(Ms1Spectra ms1Spectra, AlignmentChromPeakFeature target, ChromXs center, double peakWidth, float estimatedNoise) {
        target.PeakShape.EstimatedNoise = estimatedNoise;
        GapFillWithRtMapping(target, ms1Spectra, center, peakWidth, _rtTol, target.FileID);
    }

    public bool NeedsGapFill(AlignmentSpotProperty spot, AnalysisFileBean analysisFile) {
        return spot.AlignedPeakProperties.First(p => p.FileID == analysisFile.AnalysisFileId).MasterPeakID < 0;
    }

    private Chromatogram GetPeaks(Ms1Spectra ms1Spectra, ChromXs center, double peakWidth, SmoothingMethod smoothingMethod, int smoothingLevel) {
        var chromatogramRange = ChromatogramRange.FromTimes(center.RT, Math.Max(peakWidth, 0.2f)).ExtendRelative(1d);
        var mzRange = new MzRange(center.Mz.Value, _mzTol);

        using var peaklist = ms1Spectra.GetMs1ExtractedChromatogram(mzRange, chromatogramRange);
        return peaklist.ChromatogramSmoothing(smoothingMethod, smoothingLevel);
    }

    private float GetEstimatedNoise(IEnumerable<AlignmentChromPeakFeature> peaks) {
        return peaks.Max(n => n.PeakShape.EstimatedNoise);
    }

    private void GapFillWithRtMapping(
        AlignmentChromPeakFeature target,
        Ms1Spectra ms1Spectra,
        ChromXs correctedCenter,
        double correctedPeakWidth,
        double reach,
        int fileId) {
        if (_alignmentRtCorrection is null || !_alignmentRtCorrection.TryGetModel(fileId, out _)) {
            GapFillCore(target, ms1Spectra, correctedCenter, correctedPeakWidth, reach);
            return;
        }

        var originalCenterRt = _alignmentRtCorrection.Restore(fileId, correctedCenter.RT.Value);
        var halfWidth = correctedPeakWidth / 2d;
        var originalLeft = _alignmentRtCorrection.Restore(fileId, correctedCenter.RT.Value - halfWidth);
        var originalRight = _alignmentRtCorrection.Restore(fileId, correctedCenter.RT.Value + halfWidth);
        var originalPeakWidth = Math.Max(0d, originalRight - originalLeft);
        var originalCenter = new ChromXs(
            new RetentionTime(originalCenterRt, correctedCenter.RT.Unit),
            correctedCenter.RI,
            correctedCenter.Drift,
            correctedCenter.Mz,
            correctedCenter.MainType);

        GapFillCore(target, ms1Spectra, originalCenter, originalPeakWidth, reach);
        _alignmentRtCorrection.Correct(target, fileId);
    }

    private void GapFillCore(AlignmentChromPeakFeature alignmentChromPeakFeature, Ms1Spectra ms1Spectra, ChromXs center, double peakWidth, double reach) {
        using var smoothed = GetPeaks(ms1Spectra, center, peakWidth, _smoothingMethod, _smoothingLevel);

        if (smoothed.Length == 0) {
            SetDefaultValueToAlignmentChromPeakFeature(alignmentChromPeakFeature, center.Mz.Value);
            return;
        }
        if (alignmentChromPeakFeature.MasterPeakID < 0) {
            alignmentChromPeakFeature.MasterPeakID = -2;
            alignmentChromPeakFeature.PeakID = -2;
        }

        (var id, var leftId, var rightId) = GetNearestPeak(smoothed, center.Value, reach);
        if (id == -1 || leftId == -1 || rightId == -1) {
            SetDefaultValueToAlignmentChromPeakFeature(alignmentChromPeakFeature, center.Mz.Value);
            return;
        }
        SetAlignmentChromPeakFeature(alignmentChromPeakFeature, center, smoothed, id, leftId, rightId);
    }

    private (int id, int leftId, int rightId) GetNearestPeak(Chromatogram chromatogram, double centralAx, double reach) {
        var nearestTopId = -1;

        for (int i = 0; i < chromatogram.Length; i++) {
            if (i - 2 < 0 || i + 2 >= chromatogram.Length) continue;
            if (chromatogram.Time(i) < centralAx - reach) continue;
            if (centralAx + reach < chromatogram.Time(i)) break;

            if (IsPeakTopOfGap(chromatogram, i)
                && (nearestTopId < 0
                    || Math.Abs(chromatogram.Time(nearestTopId) - centralAx) > Math.Abs(chromatogram.Time(i) - centralAx))) {
                nearestTopId = i;
            }
        }

        if (nearestTopId == -1) {
            if (!_isForceInsert) return (-1, -1, -1);

            var minId = chromatogram.SearchNearestPoint(new RetentionTime(centralAx));
            if (minId < 0) {
                minId = chromatogram.Length / 2;
            }

            var range = 5;
            var leftId = chromatogram.SearchLeftEdge(Math.Max(minId - 1, 0), Math.Max(minId - range, 0));
            var rightId = chromatogram.SearchRightEdge(Math.Min(minId + 1, chromatogram.Length - 1), Math.Min(minId + range, chromatogram.Length - 1));

            return (id: minId, leftId, rightId);
        }
        else {
            var margin = 2;

            var leftId = chromatogram.SearchLeftEdgeHard(Math.Max(nearestTopId - margin, 0), 0);
            var rightId = chromatogram.SearchRightEdgeHard(Math.Min(nearestTopId + margin, chromatogram.Length - 1), chromatogram.Length - 1);

            if (!_isForceInsert && (nearestTopId - leftId < 2 || rightId - nearestTopId < 2)) {
                return (-1, -1, -1);
            }

            int id = nearestTopId;
            for(int i = leftId + 1; i <= rightId - 1; i++) {
                if (chromatogram.IsPeakTop(i) && chromatogram.IntensityDifference(id, i) < 0d) {
                    id = i;
                }
            }
            return (id, leftId, rightId);
        }
    }

    /// <summary>
    /// Whether the point is a peak top that a gap may be filled with. The intensity does not fall over the two points
    /// before it and falls strictly after it, or it rises strictly before it and does not rise over the two points after
    /// it. This is the rule of <see cref="GapFiller.GetPeakTopCandidates"/>, which the other data types use.
    /// </summary>
    /// <remarks>
    /// <see cref="Chromatogram.IsBroadPeakTop(int)"/> cannot be used here. It asks for no strict fall, so every point of
    /// a flat stretch is a top for it. With the row's center in a run of zeros the cell became 0, although the file's
    /// peak lay beside the center within the tolerance.
    /// </remarks>
    /// <param name="chromatogram">The smoothed chromatogram.</param>
    /// <param name="i">The point to look at. It needs two points on either side.</param>
    private static bool IsPeakTopOfGap(Chromatogram chromatogram, int i) {
        var before2 = chromatogram.Intensity(i - 2);
        var before1 = chromatogram.Intensity(i - 1);
        var top = chromatogram.Intensity(i);
        var after1 = chromatogram.Intensity(i + 1);
        var after2 = chromatogram.Intensity(i + 2);
        return before2 <= before1 && before1 <= top && top > after1
            || before1 < top && top >= after1 && after1 >= after2;
    }

    private static void SetAlignmentChromPeakFeature(AlignmentChromPeakFeature result, ChromXs center, Chromatogram chromatogram, int id, int leftId, int rightId) {
        double peakAreaAboveZero = 0d;
        for (int i = leftId; i < rightId; i++) {
            peakAreaAboveZero += chromatogram.CalculateArea(i, i + 1);
        }
        peakAreaAboveZero *= 60d;

        var baseline = chromatogram.CalculateArea(leftId, rightId) * 60d;

        if (result.MasterPeakID < 0) {
            result.Mass = center.Mz.Value;
        }
        result.ChromScanIdTop = id;
        result.ChromScanIdLeft = leftId;
        result.ChromScanIdRight = rightId;
        result.ChromXsTop = chromatogram.PeakChromXs(id);
        result.ChromXsLeft = chromatogram.PeakChromXs(leftId);
        result.ChromXsRight = chromatogram.PeakChromXs(rightId);
        result.PeakHeightTop = chromatogram.Intensity(id);
        result.PeakHeightLeft = chromatogram.Intensity(leftId);
        result.PeakHeightRight = chromatogram.Intensity(rightId);
        result.PeakAreaAboveZero = peakAreaAboveZero;
        result.PeakAreaAboveBaseline = peakAreaAboveZero - baseline;
        result.PeakShape.SignalToNoise = (float)result.PeakHeightTop / result.PeakShape.EstimatedNoise;
    }

    private static void SetDefaultValueToAlignmentChromPeakFeature(AlignmentChromPeakFeature result, double mz) {
        result.Mass = mz;
        result.ChromScanIdTop = -1;
        result.ChromScanIdLeft = -1;
        result.ChromScanIdRight = -1;
        result.ChromXsTop = new ChromXs(0, ChromXType.Mz, ChromXUnit.Mz);
        result.ChromXsLeft = new ChromXs(0, ChromXType.Mz, ChromXUnit.Mz);
        result.ChromXsRight = new ChromXs(0, ChromXType.Mz, ChromXUnit.Mz);
        result.PeakHeightTop = 0;
        result.PeakHeightLeft = 0;
        result.PeakHeightRight = 0;
        result.PeakAreaAboveZero = 0;
        result.PeakAreaAboveBaseline = 0;
        result.PeakShape.SignalToNoise = 0;
    }
}
