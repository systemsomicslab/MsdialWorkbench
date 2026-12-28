using CompMs.Common.Components;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialGcMsApi.Algorithm;

internal static class NominalEiQuery
{
    internal const double BinWidth = 0.5d;

    internal static bool IsIntegerReference(MoleculeMsReference reference) {
        var spectrum = reference.GetSpectrumPeakData();
        var previousMass = 0d;
        for (var i = 0; i < spectrum.Count; i++) {
            var mass = spectrum.MassAt(i);
            var intensity = spectrum.IntensityAt(i);
            if (mass <= previousMass || mass > ushort.MaxValue || mass != Math.Truncate(mass)
                || !IsFinite(intensity) || intensity <= 0d) {
                return false;
            }
            previousMass = mass;
        }
        return spectrum.Count != 0;
    }

    internal static MSScanProperty? TryBin(MSScanProperty scan) {
        if (scan.Spectrum is not { Count: > 0 }) {
            return null;
        }
        var bins = new SortedDictionary<int, double>();
        var changed = false;
        foreach (var peak in scan.Spectrum) {
            if (!IsFinite(peak.Mass) || peak.Mass < BinWidth || peak.Mass >= ushort.MaxValue + BinWidth
                || !IsFinite(peak.Intensity) || peak.Intensity <= 0d) {
                return null;
            }
            var bin = (int)Math.Floor(peak.Mass + BinWidth);
            if (peak.Mass < bin - BinWidth) {
                bin--;
            }
            if (bin < 1) {
                return null;
            }
            bins.TryGetValue(bin, out var previous);
            var sum = previous + peak.Intensity;
            if (!IsFinite(sum)) {
                return null;
            }
            bins[bin] = sum;
            changed |= peak.Mass != bin || previous > 0d;
        }
        if (!changed) {
            return null;
        }
        return new MSScanProperty {
            ScanID = scan.ScanID,
            PrecursorMz = scan.PrecursorMz,
            IonMode = scan.IonMode,
            ChromXs = scan.ChromXs,
            Spectrum = bins.Select(pair => new SpectrumPeak(pair.Key, pair.Value)).ToList(),
        };
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
