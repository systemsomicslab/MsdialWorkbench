using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Utility.Tests;

/// <summary>
/// <see cref="DataAccess.GetMs2ValuePeaks"/> and <see cref="DataAccess.RetrieveIntensitiesFromMzValues(IReadOnlyList{double}, IReadOnlyList{RawPeakElement}, double)"/>
/// against verbatim copies of the versions they replaced (origin/master 3dd53d4c9), on random inputs, compared bit for
/// bit: every double by its bits, every array length, every id. The inputs include what real spectra rarely or never
/// hold, so that the rewrite is shown equal for any input and not only for sorted ones: unsorted peaks and m/z values,
/// duplicate m/z, peaks exactly on and one ulp around the window edges, zero, negative zero, negative and NaN
/// intensities, NaN and infinite m/z, empty and one-peak spectra, empty m/z lists.
/// </summary>
[TestClass]
public class DataAccessMs2TraceEquivalenceTests
{
    private const int Seed = 20261214;

    [TestMethod]
    public void RetrieveIntensitiesFromMzValuesEqualsTheFormerVersionBitForBit() {
        var random = new Random(Seed);
        int summed = 0, unsortedPeaks = 0, unsortedMz = 0, earlyStops = 0, rescans = 0, passedBelowAfterInside = 0;
        for (int trial = 0; trial < 40000; trial++) {
            var bin = RandomBin(random);
            var peaks = RandomPeaks(random, bin);
            var mzValues = RandomMzValues(random, peaks, bin);

            var expected = LegacyRetrieveIntensitiesFromMzValues(mzValues, peaks, bin);
            var facts = LegacyWalkFacts(mzValues, peaks, bin);
            summed += expected.Any(v => v != 0) ? 1 : 0;
            unsortedPeaks += IsSorted(peaks.Select(p => p.Mz).ToList()) ? 0 : 1;
            unsortedMz += IsSorted(mzValues) ? 0 : 1;
            earlyStops += facts.EarlyStop ? 1 : 0;
            rescans += facts.Rescan ? 1 : 0;
            passedBelowAfterInside += facts.PassedBelowAfterInside ? 1 : 0;
            var context = $"trial {trial}";
            // The public method, from a list and from an array, and from a peak list that is not an array.
            AssertSameBits(expected, DataAccess.RetrieveIntensitiesFromMzValues(mzValues, peaks, bin), context + " (List, array)");
            AssertSameBits(expected, DataAccess.RetrieveIntensitiesFromMzValues(mzValues.ToArray(), peaks, bin), context + " (array, array)");
            AssertSameBits(expected, DataAccess.RetrieveIntensitiesFromMzValues(mzValues, peaks.ToList(), bin), context + " (List, List)");
            // The array overload writes every entry, so a reused buffer holds nothing of an earlier scan.
            var destination = Enumerable.Repeat(double.NaN, mzValues.Count + random.Next(3)).ToArray();
            DataAccess.RetrieveIntensitiesFromMzValues(mzValues.ToArray(), peaks, bin, destination);
            AssertSameBits(expected, destination.Take(mzValues.Count).ToArray(), context + " (into a used buffer)");
        }
        // The inputs did reach every way of the walk, so the comparison above is not vacuous.
        foreach (var (name, count) in new[] { ("summed", summed), ("unsorted peaks", unsortedPeaks), ("unsorted m/z", unsortedMz),
                ("early stop", earlyStops), ("rescan after a walk without a stop", rescans), ("peak below the window after one inside", passedBelowAfterInside) }) {
            Assert.IsTrue(count >= 500, $"{name}: {count} trials");
        }
    }

    [TestMethod]
    public void RetrieveIntensitiesFromMzValuesKeepsTheFormerQuirks() {
        const double bin = 0.5;
        var peaks = new[] {
            new RawPeakElement { Mz = 100.0, Intensity = 1 },
            new RawPeakElement { Mz = 100.4, Intensity = 2 },
            new RawPeakElement { Mz = 100.8, Intensity = 4 },
            new RawPeakElement { Mz = 102.0, Intensity = 8 },
        };
        // 100.0 sums 100.0 and 100.4 and stops at 100.8; 100.5 starts there, so 100.4 is not counted again.
        CollectionAssert.AreEqual(new[] { 3d, 4d }, DataAccess.RetrieveIntensitiesFromMzValues(new[] { 100.0, 100.5 }, peaks, bin));
        // An m/z below the previous one does not go back either: 100.0 starts at 103.0, where 101.9 stopped.
        var longer = peaks.Concat(new[] { new RawPeakElement { Mz = 103.0, Intensity = 16 }, new RawPeakElement { Mz = 104.0, Intensity = 32 } }).ToArray();
        CollectionAssert.AreEqual(new[] { 8d, 0d }, DataAccess.RetrieveIntensitiesFromMzValues(new[] { 101.9, 100.0 }, longer, bin));
        // 101.0 stops at the last peak (102.0), so 102.0 itself, which is in its window, gets 0.
        CollectionAssert.AreEqual(new[] { 4d, 0d }, DataAccess.RetrieveIntensitiesFromMzValues(new[] { 101.0, 102.0 }, peaks, bin));
        // With one peak every m/z after the first gets 0.
        CollectionAssert.AreEqual(new[] { 0d, 0d }, DataAccess.RetrieveIntensitiesFromMzValues(new[] { 99.0, 100.0 }, peaks.Take(1).ToArray(), bin));
        // A peak below the window after one inside it is passed over (unsorted peaks).
        var unsorted = new[] {
            new RawPeakElement { Mz = 100.0, Intensity = 1 },
            new RawPeakElement { Mz = 90.0, Intensity = 2 },
            new RawPeakElement { Mz = 100.1, Intensity = 4 },
            new RawPeakElement { Mz = 110.0, Intensity = 8 },
        };
        CollectionAssert.AreEqual(new[] { 5d }, DataAccess.RetrieveIntensitiesFromMzValues(new[] { 100.0 }, unsorted, bin));
        // Empty inputs.
        Assert.AreEqual(0, DataAccess.RetrieveIntensitiesFromMzValues(Array.Empty<double>(), peaks, bin).Length);
        Assert.AreEqual(0, DataAccess.RetrieveIntensitiesFromMzValues(Array.Empty<double>(), null!, bin).Length);
        CollectionAssert.AreEqual(new[] { 0d, 0d }, DataAccess.RetrieveIntensitiesFromMzValues(new[] { 100.0, 101.0 }, Array.Empty<RawPeakElement>(), bin));
    }

    [TestMethod]
    public void GetMs2ValuePeaksEqualsTheFormerVersionBitForBit() {
        var random = new Random(Seed + 1);
        var acquisitionTypes = new[] { AcquisitionType.AIF, AcquisitionType.SWATH, AcquisitionType.DDA };
        // Made once: a ParameterBase takes milliseconds to construct.
        var parameters = (from ms1 in new[] { 0.01f, 0.5f } from ms2 in new[] { 0.01f, 0.025f }
                          select new ParameterBase { CentroidMs1Tolerance = ms1, CentroidMs2Tolerance = ms2 }).ToArray();
        int traced = 0, filteredByEnergy = 0, drift = 0, failed = 0;
        for (int trial = 0; trial < 20000; trial++) {
            var parameter = parameters[random.Next(parameters.Length)];
            var bin = (double)parameter.CentroidMs2Tolerance;
            var spectra = RandomScans(random, bin);
            var provider = new ListDataProvider(spectra);
            var precursorMz = random.Next(3) == 0 ? 500d : 480 + random.NextDouble() * 40;
            var start = random.Next(-1, spectra.Count + 1);
            if (start < 0 && random.Next(4) != 0) start = 0;
            var end = random.Next(-2, spectra.Count);
            var donor = spectra.Where(s => s.Spectrum?.Length > 0).Select(s => s.Spectrum).DefaultIfEmpty(Array.Empty<RawPeakElement>()).ElementAt(0);
            var products = RandomMzValues(random, donor, bin);
            var acquisitionType = acquisitionTypes[random.Next(acquisitionTypes.Length)];
            var targetCE = random.Next(3) switch { 0 => -1d, 1 => 20d, _ => random.Next(0, 45) };
            var type = random.Next(4) == 0 ? ChromXType.Drift : ChromXType.RT;

            var context = $"trial {trial}";
            var expected = Capture(() => LegacyGetMs2ValuePeaks(provider, precursorMz, start, end, products, parameter, acquisitionType, targetCE, type));
            var actual = Capture(() => DataAccess.GetMs2ValuePeaks(provider, precursorMz, start, end, products, parameter, acquisitionType, targetCE, type));
            Assert.AreEqual(expected.Error?.GetType(), actual.Error?.GetType(), context + ": exception");
            if (expected.Error is null) {
                AssertSamePeaks(expected.Value!, actual.Value!, context);
                if (expected.Value!.Any(trace => trace.Any(peak => peak.Intensity != 0))) {
                    traced++;
                    filteredByEnergy += targetCE >= 0 ? 1 : 0;
                    drift += type == ChromXType.Drift ? 1 : 0;
                }
            }
            else {
                failed++;
            }
        }
        foreach (var (name, count) in new[] { ("traced", traced), ("traced at a target energy", filteredByEnergy), ("traced on drift time", drift), ("failed", failed) }) {
            Assert.IsTrue(count >= 50, $"{name}: {count} trials");
        }
    }

    [TestMethod]
    public void GetMs2ValuePeaksFailsAsTheFormerVersionDid() {
        var spectra = new List<RawSpectrum> {
            new RawSpectrum { Index = 0, MsLevel = 1 },
            new RawSpectrum { Index = 1, MsLevel = 2, Precursor = new RawPrecursorIon { IsolationTargetMz = 500 }, Spectrum = null! },
        };
        var provider = new ListDataProvider(spectra);
        var parameter = new ParameterBase { CentroidMs1Tolerance = 0.01f, CentroidMs2Tolerance = 0.025f };

        // A matching scan without peaks: an error with product m/z, none without.
        Assert.ThrowsException<NullReferenceException>(() => LegacyGetMs2ValuePeaks(provider, 500, 0, 1, new List<double> { 100 }, parameter, AcquisitionType.DDA));
        Assert.ThrowsException<NullReferenceException>(() => DataAccess.GetMs2ValuePeaks(provider, 500, 0, 1, new List<double> { 100 }, parameter, AcquisitionType.DDA));
        Assert.AreEqual(0, LegacyGetMs2ValuePeaks(provider, 500, 0, 1, new List<double>(), parameter, AcquisitionType.DDA).Count);
        Assert.AreEqual(0, DataAccess.GetMs2ValuePeaks(provider, 500, 0, 1, new List<double>(), parameter, AcquisitionType.DDA).Count);
        // An acquisition type without a window rule.
        Assert.ThrowsException<NotSupportedException>(() => LegacyGetMs2ValuePeaks(provider, 500, 0, 1, new List<double> { 100 }, parameter, AcquisitionType.None));
        Assert.ThrowsException<NotSupportedException>(() => DataAccess.GetMs2ValuePeaks(provider, 500, 0, 1, new List<double> { 100 }, parameter, AcquisitionType.None));
        // A negative scan index.
        Assert.ThrowsException<NullReferenceException>(() => LegacyGetMs2ValuePeaks(provider, 500, -1, 1, new List<double> { 100 }, parameter, AcquisitionType.DDA));
        Assert.ThrowsException<NullReferenceException>(() => DataAccess.GetMs2ValuePeaks(provider, 500, -1, 1, new List<double> { 100 }, parameter, AcquisitionType.DDA));
    }

    private static bool IsSorted(IReadOnlyList<double> values) {
        for (int i = 1; i < values.Count; i++) {
            if (!(values[i - 1] <= values[i])) return false;
        }
        return true;
    }

    // The former walk again, telling which of its ways a trial took.
    private static (bool EarlyStop, bool Rescan, bool PassedBelowAfterInside) LegacyWalkFacts(IReadOnlyList<double> mzValues, IReadOnlyList<RawPeakElement> peaks, double bin) {
        bool earlyStop = false, rescan = false, passedBelowAfterInside = false, previousRanToEnd = false;
        int remaindIndexM = 0;
        for (int i = 0; i < mzValues.Count; i++) {
            var mz = mzValues[i];
            bool inside = false, stopped = false;
            if (previousRanToEnd && remaindIndexM < peaks.Count) rescan = true;
            for (int j = remaindIndexM; j < peaks.Count; j++) {
                if (peaks[j].Mz < mz - bin) { passedBelowAfterInside |= inside; continue; }
                else if (Math.Abs(mz - peaks[j].Mz) < bin) inside = true;
                else { remaindIndexM = j; stopped = true; break; }
            }
            previousRanToEnd = !stopped;
            if (remaindIndexM == peaks.Count - 1) { earlyStop |= i < mzValues.Count - 1; break; }
        }
        return (earlyStop, rescan, passedBelowAfterInside);
    }

    private static double RandomBin(Random random) {
        return random.Next(20) switch {
            0 => 0d,
            1 => 0.5,
            2 => double.NaN,
            3 => -0.025,
            _ => (double)0.025f,
        };
    }

    // m/z on a coarse grid, so that duplicates and overlapping windows are common; some exactly on a window edge or one
    // ulp from it; one spectrum in four unsorted; intensities with zeros, negative zero, negatives and NaN.
    private static RawPeakElement[] RandomPeaks(Random random, double bin) {
        var count = random.Next(8) switch { 0 => 0, 1 => 1, 2 => 2, _ => random.Next(3, 60) };
        var peaks = new RawPeakElement[count];
        for (int i = 0; i < count; i++) {
            peaks[i] = new RawPeakElement { Mz = RandomMz(random, bin), Intensity = RandomIntensity(random) };
        }
        if (random.Next(4) != 0) {
            Array.Sort(peaks, (a, b) => a.Mz.CompareTo(b.Mz));
        }
        return peaks;
    }

    private static double RandomMz(Random random, double bin) {
        var grid = 100 + random.Next(0, 80) * 0.0125;
        var safeBin = double.IsNaN(bin) ? 0.025 : bin;
        return random.Next(40) switch {
            0 => grid + safeBin,
            1 => grid - safeBin,
            2 => Math.BitIncrement(grid - safeBin),
            3 => Math.BitDecrement(grid + safeBin),
            4 => Math.BitIncrement(grid),
            5 => double.NaN,
            6 => random.Next(2) == 0 ? double.PositiveInfinity : double.NegativeInfinity,
            _ => grid,
        };
    }

    private static double RandomIntensity(Random random) {
        return random.Next(20) switch {
            0 => 0d,
            1 => -0d,
            2 => -random.NextDouble() * 1e3,
            3 => double.NaN,
            4 => 1e300,
            _ => Math.Round(random.NextDouble() * 1e6, random.Next(4)),
        };
    }

    // Product m/z, as Ms2Dec takes them from one spectrum's peaks, or drawn from the same grid; sometimes unsorted, with
    // duplicates, or empty.
    private static List<double> RandomMzValues(Random random, RawPeakElement[] peaks, double bin) {
        var count = random.Next(10) switch { 0 => 0, 1 => 1, _ => random.Next(2, 40) };
        var values = new List<double>(count);
        for (int i = 0; i < count; i++) {
            values.Add(peaks.Length > 0 && random.Next(2) == 0 ? peaks[random.Next(peaks.Length)].Mz : RandomMz(random, bin));
        }
        if (random.Next(4) != 0) {
            values.Sort();
        }
        if (count > 1 && random.Next(6) == 0) {
            values.Insert(random.Next(values.Count), values[random.Next(values.Count)]);
        }
        return values;
    }

    // Scans as an AIF/SWATH/DDA file holds them: MS1 scans, product-ion scans of several energies and windows, one
    // without a precursor, some with no peaks.
    private static List<RawSpectrum> RandomScans(Random random, double bin) {
        var count = random.Next(0, 25);
        var scans = new List<RawSpectrum>(count);
        for (int i = 0; i < count; i++) {
            var level = random.Next(5) == 0 ? 1 : 2;
            var scan = new RawSpectrum {
                Index = i,
                OriginalIndex = 1000 + random.Next(50),
                MsLevel = level,
                ScanStartTime = i * 0.01 + random.NextDouble() * 1e-3,
                DriftTime = random.NextDouble() * 30,
                CollisionEnergy = random.Next(4) switch { 0 => -1, 1 => 0, 2 => 20.5, _ => random.Next(0, 45) },
                Spectrum = random.Next(10) == 0 ? Array.Empty<RawPeakElement>() : RandomPeaks(random, bin),
            };
            if (level == 2 && random.Next(10) != 0) {
                scan.Precursor = new RawPrecursorIon {
                    IsolationTargetMz = random.Next(3) == 0 ? 500 : 470 + random.Next(0, 6) * 12.5,
                    IsolationWindowLowerOffset = random.Next(3) == 0 ? 0 : 12.5,
                    IsolationWindowUpperOffset = random.Next(3) == 0 ? 0 : 12.5,
                };
            }
            scans.Add(scan);
        }
        return scans;
    }

    private static (T? Value, Exception? Error) Capture<T>(Func<T> func) where T : class {
        try {
            return (func(), null);
        }
        catch (Exception ex) {
            return (null, ex);
        }
    }

    private static void AssertSameBits(double[] expected, double[] actual, string context) {
        Assert.AreEqual(expected.Length, actual.Length, context + ": length");
        for (int i = 0; i < expected.Length; i++) {
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected[i]), BitConverter.DoubleToInt64Bits(actual[i]), $"{context}: entry {i}, {expected[i]:R} against {actual[i]:R}");
        }
    }

    private static void AssertSamePeaks(List<ValuePeak[]> expected, List<ValuePeak[]> actual, string context) {
        Assert.AreEqual(expected.Count, actual.Count, context + ": traces");
        for (int j = 0; j < expected.Count; j++) {
            Assert.AreEqual(expected[j].Length, actual[j].Length, $"{context}: trace {j} length");
            for (int t = 0; t < expected[j].Length; t++) {
                var e = expected[j][t];
                var a = actual[j][t];
                var where = $"{context}: trace {j} peak {t}";
                Assert.AreEqual(e.Id, a.Id, where + " id");
                Assert.AreEqual(BitConverter.DoubleToInt64Bits(e.Time), BitConverter.DoubleToInt64Bits(a.Time), where + " time");
                Assert.AreEqual(BitConverter.DoubleToInt64Bits(e.Mz), BitConverter.DoubleToInt64Bits(a.Mz), where + " m/z");
                Assert.AreEqual(BitConverter.DoubleToInt64Bits(e.Intensity), BitConverter.DoubleToInt64Bits(a.Intensity), where + " intensity");
            }
        }
    }

    private sealed class ListDataProvider : IDataProvider {
        private readonly List<RawSpectrum> _spectra;

        public ListDataProvider(List<RawSpectrum> spectra) {
            _spectra = spectra;
        }

        // A fresh collection per call, as the filtering providers return.
        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => new ReadOnlyCollection<RawSpectrum>(_spectra.ToArray());

        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => throw new NotImplementedException();

        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => throw new NotImplementedException();

        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => throw new NotImplementedException();

        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => throw new NotImplementedException();

        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => throw new NotImplementedException();
    }

    // ---- The former versions, verbatim from origin/master 3dd53d4c9 (src/MSDIAL5/MsdialCore/Utility/DataAccess.cs:399-464,
    // including the private IsInMassWindow), kept here as the reference. ----

    private static List<ValuePeak[]> LegacyGetMs2ValuePeaks(IDataProvider provider, double precursorMz,
        int startScanID, int endScanID, IReadOnlyList<double> pMzValues, ParameterBase param, AcquisitionType acquisitionType,
        double targetCE = -1, ChromXType type = ChromXType.RT, ChromXUnit unit = ChromXUnit.Min) {

        var valuePeakLists = new List<ValuePeak>[pMzValues.Count];
        for (int j = 0; j < valuePeakLists.Length; j++) {
            valuePeakLists[j] = new List<ValuePeak>();
        }
        for (int i = startScanID; i <= endScanID; i++) {
            var spec = provider.LoadMsSpectrumFromIndex(i);
            if (spec.MsLevel == 2 && spec.Precursor != null) {
                if (targetCE >= 0 && spec.CollisionEnergy >= 0 && Math.Abs(targetCE - spec.CollisionEnergy) > 1) continue; // for AIF mode

                if (LegacyIsInMassWindow(precursorMz, spec, param.CentroidMs1Tolerance, acquisitionType)) {
                    var chromX = type == ChromXType.Drift ? spec.DriftTime : spec.ScanStartTime;
                    var id = type == ChromXType.Drift ? spec.OriginalIndex : spec.Index;
                    var intensities = LegacyRetrieveIntensitiesFromMzValues(pMzValues, spec.Spectrum, param.CentroidMs2Tolerance);

                    for (int j = 0; j < pMzValues.Count; j++) {
                        valuePeakLists[j].Add(new ValuePeak(id, chromX, pMzValues[j], intensities[j]));
                    }
                }
            }
        }
        var results = new List<ValuePeak[]>(valuePeakLists.Length);
        for (int j = 0; j < valuePeakLists.Length; j++) {
            results.Add(valuePeakLists[j].ToArray());
        }
        return results;
    }

    private static double[] LegacyRetrieveIntensitiesFromMzValues(
        IReadOnlyList<double> mzValues,
        IReadOnlyList<RawPeakElement> peaks, double bin) {
        double[] searchedPeaks = new double[mzValues.Count];
        int remaindIndexM = 0;
        for (int i = 0; i < mzValues.Count; i++) {
            var mz = mzValues[i];
            var sumintensity = 0.0;
            for (int j = remaindIndexM; j < peaks.Count; j++) {
                if (peaks[j].Mz < mz - bin) continue;
                else if (Math.Abs(mz - peaks[j].Mz) < bin) {
                    sumintensity += peaks[j].Intensity;
                }
                else { remaindIndexM = j; break; }
            }
            searchedPeaks[i] = sumintensity;
            if (remaindIndexM == peaks.Count - 1) break;
        }
        return searchedPeaks;
    }

    private static bool LegacyIsInMassWindow(double mass, RawSpectrum spec, double msTol, AcquisitionType type) {
        var specPreMz = spec.Precursor.IsolationTargetMz;
        switch (type) {
            case AcquisitionType.AIF:
            case AcquisitionType.SWATH:
                var upperOffset = spec.Precursor.IsolationWindowUpperOffset;
                var lowerOffset = spec.Precursor.IsolationWindowLowerOffset;
                return specPreMz - lowerOffset <= mass && mass < specPreMz + upperOffset;
            case AcquisitionType.DDA:
                return Math.Abs(specPreMz - mass) <= msTol;
            default:
                throw new NotSupportedException(nameof(type));
        }
    }
}
