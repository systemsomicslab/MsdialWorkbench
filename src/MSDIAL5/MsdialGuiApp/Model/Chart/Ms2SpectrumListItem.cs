using CompMs.App.Msdial.Model.DataObj;
using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.Components;
using CompMs.Common.Enum;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reactive.Linq;
using Reactive.Bindings.Extensions;

namespace CompMs.App.Msdial.Model.Chart;

/// <summary>
/// One MS2 spectrum in the MS2 spectrum list of a peak or an alignment spot:
/// one sample's MS2 of an alignment spot, or one MS2 scan of a peak.
/// </summary>
internal sealed class Ms2SpectrumListItem
{
    public Ms2SpectrumListItem(string title, string detail, bool isRepresentative, IReadOnlyList<SpectrumPeak>? spectrum, string? collisionEnergy = null, string? group = null, string? acquisition = null, int? fileId = null) {
        Title = title ?? string.Empty;
        Detail = detail ?? string.Empty;
        IsRepresentative = isRepresentative;
        Spectrum = new MsSpectrum(spectrum ?? []);
        CollisionEnergy = collisionEnergy;
        Group = group;
        Acquisition = acquisition;
        FileId = fileId;
    }

    public string Title { get; }

    /// <summary>The analysis file of a sample's spectrum; null for a scan or the reference.</summary>
    public int? FileId { get; }
    public string Detail { get; }
    public bool IsRepresentative { get; }
    public MsSpectrum Spectrum { get; }
    public bool HasSpectrum => Spectrum.HasSpectrum;

    /// <summary>The collision energy, shown on its own next to the title: "CE 35 eV", "CE n/a", or null where there is no MS2.</summary>
    public string? CollisionEnergy { get; }

    /// <summary>The class of the sample the spectrum comes from, which the list can be grouped by; null for the MS2 scans of a peak.</summary>
    public string? Group { get; }

    /// <summary>How the sample's file was acquired (DDA, SWATH or AIF), as set in its file properties; null when not known.</summary>
    public string? Acquisition { get; }
}

/// <summary>How the reference spectrum of the current annotation is drawn in the list.</summary>
internal enum Ms2SpectrumReferenceMode
{
    /// <summary>As one spectrum of its own, ahead of the measured ones.</summary>
    Panel,
    /// <summary>Under every measured spectrum, in a lower pane that meets it at the m/z axis.</summary>
    Mirror,
}

/// <summary>
/// How alike a measured spectrum and the reference are, scored as MS-DIAL scores an annotation:
/// the dot product, the reverse dot product and the share of the reference's peaks that are found.
/// </summary>
internal sealed class Ms2SpectrumSimilarity
{
    public Ms2SpectrumSimilarity(double dotProduct, double reverseDotProduct, double matchedPeaksRatio) {
        DotProduct = dotProduct;
        ReverseDotProduct = reverseDotProduct;
        MatchedPeaksRatio = matchedPeaksRatio;
    }

    /// <summary>The weighted dot product, from 0 to 1, as shown for an annotation.</summary>
    public double DotProduct { get; }
    /// <summary>The reverse dot product, from 0 to 1: how well the reference's peaks are found, whatever else the spectrum has.</summary>
    public double ReverseDotProduct { get; }
    /// <summary>The share, from 0 to 1, of the reference's peaks found in the spectrum.</summary>
    public double MatchedPeaksRatio { get; }

    /// <summary>"Dot 945  Rev 969  Matched 83%": the products times 1000, as MS-DIAL shows them, and the share in percent.</summary>
    public string Describe() {
        return string.Format(CultureInfo.InvariantCulture, "Dot {0:F0}  Rev {1:F0}  Matched {2:F0}%", DotProduct * 1000d, ReverseDotProduct * 1000d, MatchedPeaksRatio * 100d);
    }

    /// <summary>
    /// Scores <paramref name="measured"/> against <paramref name="reference"/> with the functions of the annotation,
    /// peaks within <paramref name="tolerance"/> Da counted as one; null when either has no peak.
    /// </summary>
    public static Ms2SpectrumSimilarity? Calculate(MsSpectrum measured, MsSpectrum? reference, double tolerance) {
        if (measured is null || reference is null || !measured.HasSpectrum || !reference.HasSpectrum || !(tolerance > 0d)) {
            return null;
        }
        var scan = ToScan(measured);
        var library = ToScan(reference);
        // The full m/z range: the list shows the spectra whole.
        const double begin = 0d, end = double.MaxValue;
        var dot = MsScanMatching.GetWeightedDotProduct(scan, library, tolerance, begin, end);
        var reverse = MsScanMatching.GetReverseDotProduct(scan, library, tolerance, begin, end);
        var matched = MsScanMatching.GetMatchedPeaksScores(scan.Spectrum, library.Spectrum, tolerance, begin, end);
        // The scoring returns squared products, as stored in a match result; the annotation shows their square roots.
        return new Ms2SpectrumSimilarity(Root(dot), Root(reverse), Math.Max(matched[0], 0d));
    }

    private static double Root(double squared) => Math.Sqrt(Math.Max(squared, 0d));

    private static MSScanProperty ToScan(MsSpectrum spectrum) {
        return new MSScanProperty { Spectrum = spectrum.Spectrum.OrderBy(peak => peak.Mass).ToList() };
    }
}

/// <summary>A run of spectra drawn together under one heading.</summary>
internal sealed class Ms2SpectrumListGroup<T>
{
    public Ms2SpectrumListGroup(string? name, IReadOnlyList<T> items) {
        Name = name;
        Items = items;
    }

    /// <summary>The heading; null when the list is not grouped.</summary>
    public string? Name { get; }
    public IReadOnlyList<T> Items { get; }
}

/// <summary>One sample's MS2 of an alignment spot, as read from that sample's deconvolution result.</summary>
internal sealed class AlignedSampleMs2
{
    public AlignedSampleMs2(int fileId, string fileName, string fileClass, IReadOnlyList<SpectrumPeak>? spectrum, double? collisionEnergy = null, AcquisitionType? acquisitionType = null) {
        FileId = fileId;
        FileName = fileName ?? string.Empty;
        FileClass = fileClass ?? string.Empty;
        Spectrum = spectrum;
        CollisionEnergy = collisionEnergy;
        AcquisitionType = acquisitionType;
    }

    public int FileId { get; }
    public string FileName { get; }
    public string FileClass { get; }
    public IReadOnlyList<SpectrumPeak>? Spectrum { get; }

    /// <summary>The collision energy of the sample's representative MS2 scan, as read from the raw data; null when unknown.</summary>
    public double? CollisionEnergy { get; }

    /// <summary>How the sample's file was acquired, as set in its file properties; null when not known.</summary>
    public AcquisitionType? AcquisitionType { get; }
}

/// <summary>One MS2 scan acquired over a peak.</summary>
internal sealed class PeakMs2Scan
{
    public PeakMs2Scan(int scanId, double collisionEnergy, double? retentionTime, double? precursorMz, IReadOnlyList<SpectrumPeak>? spectrum) {
        ScanId = scanId;
        CollisionEnergy = collisionEnergy;
        RetentionTime = retentionTime;
        PrecursorMz = precursorMz;
        Spectrum = spectrum;
    }

    public int ScanId { get; }
    public double CollisionEnergy { get; }
    public double? RetentionTime { get; }
    public double? PrecursorMz { get; }
    public IReadOnlyList<SpectrumPeak>? Spectrum { get; }
}

/// <summary>How the vertical axis of a spectrum is drawn: the same choices as in the main MS/MS view.</summary>
internal enum Ms2SpectrumAxisType
{
    Relative,
    Absolute,
    Log10,
    Sqrt,
}

internal static class Ms2SpectrumList
{
    /// <summary>
    /// Puts the representative spectrum first and keeps the rest in their given order.
    /// Spectra with no peaks are left out unless <paramref name="showEmpty"/> is true.
    /// </summary>
    public static IReadOnlyList<Ms2SpectrumListItem> Arrange(IEnumerable<Ms2SpectrumListItem> items, bool showEmpty) {
        if (items is null) {
            return [];
        }
        var kept = items.Where(item => item is not null && (showEmpty || item.HasSpectrum)).ToList();
        return kept.Where(item => item.IsRepresentative).Concat(kept.Where(item => !item.IsRepresentative)).ToList();
    }

    public const string NoClass = "No class";

    /// <summary>
    /// Groups arranged spectra by the class of their sample. The groups follow the order in which their classes first
    /// appear, so the representative's class comes first, and the spectra keep their order within a group.
    /// Without <paramref name="byClass"/>, one group without a name holds them all.
    /// </summary>
    public static IReadOnlyList<Ms2SpectrumListGroup<T>> Group<T>(IReadOnlyList<T> items, Func<T, string?> group, bool byClass) {
        if (items is null || items.Count == 0) {
            return [];
        }
        if (!byClass) {
            return [new Ms2SpectrumListGroup<T>(null, items)];
        }
        return items
            .GroupBy(item => string.IsNullOrEmpty(group(item)) ? NoClass : group(item)!)
            .Select(g => new Ms2SpectrumListGroup<T>(g.Key, g.ToList()))
            .ToList();
    }

    /// <summary>The m/z range that covers every given spectrum; (0, 1) when none has a peak.</summary>
    public static (double Minimum, double Maximum) GetMassRange(IEnumerable<MsSpectrum?> spectra) {
        var masses = (spectra ?? []).Where(s => s is not null && s.HasSpectrum).SelectMany(s => s!.Spectrum).Select(peak => peak.Mass).ToList();
        if (masses.Count == 0) {
            return (0d, 1d);
        }
        var (min, max) = (masses.Min(), masses.Max());
        return min == max ? (min - .5d, max + .5d) : (min, max);
    }

    /// <summary>The lowest and highest intensity of the spectrum; (0, 1) when it has no peak.</summary>
    public static (double Minimum, double Maximum) GetIntensityRange(MsSpectrum? spectrum) {
        if (spectrum is null || !spectrum.HasSpectrum) {
            return (0d, 1d);
        }
        return (spectrum.Spectrum.Min(peak => peak.Intensity), spectrum.Spectrum.Max(peak => peak.Intensity));
    }

    /// <summary>
    /// Reads an axis type from the label the main MS/MS view gives it ("Relative", "Absolute", "Log10" or "Sqrt").
    /// </summary>
    public static bool TryParseAxisType(string? label, out Ms2SpectrumAxisType type) {
        type = Ms2SpectrumAxisType.Relative;
        return !string.IsNullOrWhiteSpace(label)
            && Enum.TryParse(label!.Trim(), ignoreCase: true, out type)
            && Enum.IsDefined(typeof(Ms2SpectrumAxisType), type);
    }

    /// <summary>The vertical axis title, worded as in the main MS/MS view.</summary>
    public static string GetAxisTitle(Ms2SpectrumAxisType type) {
        return type switch
        {
            Ms2SpectrumAxisType.Absolute => "Absolute abundance",
            Ms2SpectrumAxisType.Log10 => "Relative abundance (log10)",
            Ms2SpectrumAxisType.Sqrt => "Relative abundance (^1/2)",
            _ => "Relative abundance",
        };
    }

    public static IReadOnlyList<Ms2SpectrumListItem> FromAlignedSamples(IEnumerable<AlignedSampleMs2> samples, int representativeFileId) {
        var all = (samples ?? []).ToList();
        var zeroIsRecorded = all.Any(sample => sample.CollisionEnergy is double ce && ce != 0d);
        return all.Select(sample => {
            var count = sample.Spectrum?.Count ?? 0;
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(sample.FileClass)) {
                parts.Add($"Class: {sample.FileClass}");
            }
            parts.Add(DescribePeakCount(count));
            var ce = count > 0 ? DescribeCollisionEnergy(sample.CollisionEnergy, zeroIsRecorded) : null;
            return new Ms2SpectrumListItem(sample.FileName, string.Join(", ", parts), sample.FileId == representativeFileId, sample.Spectrum, ce, sample.FileClass, DescribeAcquisition(sample.AcquisitionType), sample.FileId);
        }).ToList();
    }

    /// <summary>How the file shown was acquired, following the file and its properties as they are changed; null when not known.</summary>
    public static IObservable<string?> ObserveAcquisition(IObservable<AnalysisFileBeanModel?> file) {
        return file.Select(f => f is null
            ? Observable.Return<string?>(null)
            : f.ObserveProperty(x => x.AcquisitionType).Select(type => DescribeAcquisition(type)))
            .Switch();
    }

    /// <summary>"DDA", "SWATH" or "AIF"; null when the file does not say.</summary>
    public static string? DescribeAcquisition(AcquisitionType? type) {
        return type is AcquisitionType t && t != AcquisitionType.None && Enum.IsDefined(typeof(AcquisitionType), t) ? t.ToString() : null;
    }

    public static IReadOnlyList<Ms2SpectrumListItem> FromPeakScans(IEnumerable<PeakMs2Scan> scans, int representativeScanId) {
        var all = (scans ?? []).ToList();
        var zeroIsRecorded = all.Any(scan => scan.CollisionEnergy != 0d);
        return all.Select(scan => {
            var parts = new List<string>();
            if (scan.RetentionTime is double rt) {
                parts.Add(string.Format(CultureInfo.InvariantCulture, "RT {0:F3} min", rt));
            }
            if (scan.PrecursorMz is double mz && mz > 0d) {
                parts.Add(string.Format(CultureInfo.InvariantCulture, "Precursor m/z {0:F4}", mz));
            }
            parts.Add(DescribePeakCount(scan.Spectrum?.Count ?? 0));
            return new Ms2SpectrumListItem($"Scan {scan.ScanId}", string.Join(", ", parts), scan.ScanId == representativeScanId, scan.Spectrum, DescribeCollisionEnergy(scan.CollisionEnergy, zeroIsRecorded));
        }).ToList();
    }

    public static string Summarize(IReadOnlyCollection<Ms2SpectrumListItem> items, string unit) {
        if (items is null || items.Count == 0) {
            return $"No {unit}.";
        }
        var withMs2 = items.Count(item => item.HasSpectrum);
        return $"{withMs2} of {items.Count} {unit} have an MS2 spectrum.";
    }

    /// <summary>
    /// The collision energy of a sample's representative MS2 scan, from the scan-to-energy map that peak picking reads
    /// from the raw data. Falls back to the first scan of the sample when the representative one is not in the map.
    /// </summary>
    public static double? GetCollisionEnergy(int representativeScanId, IReadOnlyDictionary<int, double>? scanToCollisionEnergy) {
        if (scanToCollisionEnergy is null || scanToCollisionEnergy.Count == 0) {
            return null;
        }
        if (scanToCollisionEnergy.TryGetValue(representativeScanId, out var ce)) {
            return ce;
        }
        return scanToCollisionEnergy.OrderBy(pair => pair.Key).First().Value;
    }

    public const string UnknownCollisionEnergy = "CE n/a";

    /// <summary>
    /// "CE 35 eV", or "CE n/a" when the raw data did not record it. A negative energy is shown as recorded,
    /// as Shimadzu methods may set one, such as -5.
    /// An energy of 0 is what the raw data holds when it records none, so it is shown as 0 eV only when
    /// <paramref name="zeroIsRecorded"/>: when other spectra of the list record energies, as a targeted method
    /// stepping through 0, 5 and 10 eV does.
    /// </summary>
    private static string DescribeCollisionEnergy(double? collisionEnergy, bool zeroIsRecorded) {
        return collisionEnergy is double ce && !double.IsNaN(ce) && (ce != 0d || zeroIsRecorded)
            ? string.Format(CultureInfo.InvariantCulture, "CE {0:G4} eV", ce)
            : UnknownCollisionEnergy;
    }

    private static string DescribePeakCount(int count) {
        return count switch
        {
            0 => "no MS2",
            1 => "1 peak",
            _ => $"{count} peaks",
        };
    }
}
