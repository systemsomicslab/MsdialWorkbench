using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Components;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualBasic.FileIO;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace PeakTailAudit;

internal static class Program
{
    // Input is a previously extracted EIC, not a raw reader: this audit cannot write into a vendor dataset.
    private static int Main(string[] args) {
        if (args.Length < 2) {
            Console.Error.WriteLine("Usage: PeakTailAudit <new-output-directory> <EIC.csv> [EIC.csv ...]; columns: scan,rt_min,intensity");
            return 2;
        }
        var output = Path.GetFullPath(args[0]);
        if (Directory.Exists(output)) throw new IOException("Use a new output directory; audit results are not overwritten.");
        Directory.CreateDirectory(output);
        var summary = new List<object>();
        foreach (var input in args.Skip(1)) {
            var values = Read(input);
            using var trace = new ExtractedIonChromatogram(values, ChromXType.RT, ChromXUnit.Min, 147.1128);
            foreach (var level in new[] { 3, 6 }) {
                foreach (var width in new[] { 5, 10 }) {
                    var parameter = new ParameterBase { IonMode = IonMode.Positive, SmoothingLevel = level,
                        SmoothingMethod = SmoothingMethod.LinearWeightedMovingAverage, MinimumDatapoints = width, MinimumAmplitude = 50000 };
                    var baseline = new PeakSpottingCore(parameter).GetChromatogramPeakFeatures(trace, new PeakDetection(width, 50000)) ?? new List<ChromatogramPeakFeature>();
                    using var smoothed = trace.ChromatogramSmoothing(parameter.SmoothingMethod, level);
                    var detected = new PeakDetection(width, 50000).PeakDetectionVS1(smoothed) ?? new List<PeakDetectionResult>();
                    var accepted = TailingPeakCleanup.RemoveArtifacts(detected, smoothed, TailingPeakCleanupStrength.Conservative, trace)
                        .Select(p => p.ScanNumAtPeakTop).ToHashSet();
                    var after = baseline.Where(p => accepted.Contains(p.PeakFeature.ChromScanIdTop)).ToList();
                    parameter.RemoveTailingPeakArtifacts = true;
                    var anchors = new PeakSpottingCore(parameter, applyTailingCleanup: false).GetChromatogramPeakFeatures(trace, new PeakDetection(width, 50000)) ?? new List<ChromatogramPeakFeature>();
                    if (!baseline.Select(p => p.PeakFeature.ChromScanIdTop).SequenceEqual(anchors.Select(p => p.PeakFeature.ChromScanIdTop))) {
                        throw new InvalidOperationException("Anchor bypass changed the original detections.");
                    }
                    foreach (var kept in after) {
                        var original = baseline.Single(p => p.PeakFeature.ChromScanIdTop == kept.PeakFeature.ChromScanIdTop);
                        if (original.PeakFeature.ChromXsLeft.Value != kept.PeakFeature.ChromXsLeft.Value
                            || original.PeakFeature.ChromXsRight.Value != kept.PeakFeature.ChromXsRight.Value
                            || original.PeakFeature.PeakAreaAboveZero != kept.PeakFeature.PeakAreaAboveZero) {
                            throw new InvalidOperationException("Cleanup changed a retained peak's boundaries or area.");
                        }
                    }
                    var retained = after.Select(p => p.PeakFeature.ChromScanIdTop).ToHashSet();
                    var peaks = baseline.Select(p => new { left_rt = p.PeakFeature.ChromXsLeft.Value,
                        apex_rt = p.PeakFeature.ChromXsTop.Value, right_rt = p.PeakFeature.ChromXsRight.Value,
                        height = p.PeakFeature.PeakHeightTop, area = p.PeakFeature.PeakAreaAboveZero,
                        kept = retained.Contains(p.PeakFeature.ChromScanIdTop) }).ToArray();
                    var item = new { scope = "Direct EIC morphology only; not the production final-feature filter", strength = "Conservative",
                        sample = Path.GetFileNameWithoutExtension(input), smoothing_level = level, minimum_datapoints = width,
                        minimum_amplitude = 50000, before = baseline.Count, after = after.Count,
                        points = values.Select((point, i) => new { rt = point.Time, raw = point.Intensity, smooth = smoothed.Intensity(i) }).ToArray(), peaks };
                    summary.Add(item);
                    Console.WriteLine($"{item.sample}: smoothing={level}, width={width}, before={baseline.Count}, after={after.Count}");
                }
            }
        }
        File.WriteAllText(Path.Combine(output, "audit.json"), JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    private static ValuePeak[] Read(string input) {
        using var reader = new TextFieldParser(input, Encoding.UTF8) { TextFieldType = FieldType.Delimited };
        reader.SetDelimiters(",");
        var header = reader.ReadFields();
        if (header is null || !header.SequenceEqual(new[] { "scan", "rt_min", "intensity" })) throw new FormatException("Expected scan,rt_min,intensity.");
        var values = new List<ValuePeak>();
        while (!reader.EndOfData) {
            var row = reader.ReadFields();
            if (row.Length != 3) throw new FormatException("Expected three columns.");
            values.Add(new ValuePeak(int.Parse(row[0], CultureInfo.InvariantCulture), double.Parse(row[1], CultureInfo.InvariantCulture),
                147.1128, double.Parse(row[2], CultureInfo.InvariantCulture)));
        }
        return values.ToArray();
    }
}
