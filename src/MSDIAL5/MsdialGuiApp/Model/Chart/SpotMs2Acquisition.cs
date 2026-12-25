using CompMs.App.Msdial.Model.DataObj;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.App.Msdial.Model.Chart;

/// <summary>
/// Which samples of an alignment spot have an MS2 spectrum, and which sample is its representative.
/// </summary>
/// <remarks>
/// A sample has MS2 when its peak holds an MS2 scan, as peak picking recorded it from the raw data: for DDA, a scan whose
/// precursor fell in the peak; for DIA, the window's scans over the peak. A gap-filled peak holds none.
/// </remarks>
internal sealed class SpotMs2Acquisition
{
    private readonly HashSet<int> _fileIdsWithMs2;

    public SpotMs2Acquisition(int representativeFileId, IEnumerable<int> fileIdsWithMs2) {
        if (fileIdsWithMs2 is null) {
            throw new ArgumentNullException(nameof(fileIdsWithMs2));
        }
        RepresentativeFileId = representativeFileId;
        _fileIdsWithMs2 = new HashSet<int>(fileIdsWithMs2);
    }

    public int RepresentativeFileId { get; }

    public bool HasMs2(int fileId) => _fileIdsWithMs2.Contains(fileId);

    /// <summary>Reads it from the spot's aligned peaks, one per sample.</summary>
    public static SpotMs2Acquisition Of(int representativeFileId, IEnumerable<AlignmentChromPeakFeatureModel> peaks) {
        if (peaks is null) {
            throw new ArgumentNullException(nameof(peaks));
        }
        return new SpotMs2Acquisition(representativeFileId, peaks.Where(peak => peak.MS2RawSpectrumID2CE is { Count: > 0 }).Select(peak => peak.FileID));
    }
}
