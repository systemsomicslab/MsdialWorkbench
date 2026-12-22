using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Database;
using CompMs.Common.Extension;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.Process;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialLcMsApi.Algorithm {
    public class Ms2Dec {
        public double InitialProgress { get; set; } = 30.0;
        public double ProgressMax { get; set; } = 30.0;

        private readonly int _numThreads;

        /// <summary>
        /// Deconvolutes on <see cref="LcmsThreadBudget.ThreadsPerFile(CompMs.MsdialCore.Parameter.ProcessBaseParameter)"/>
        /// threads of the parameter given to <see cref="GetMS2DecResults"/>.
        /// </summary>
        public Ms2Dec(double InitialProgress, double ProgressMax) : this(InitialProgress, ProgressMax, numThreads: 0) {
        }

        /// <param name="numThreads">
        /// The threads of the deconvolution of one file (see <see cref="LcmsThreadBudget"/>): 1 deconvolutes the features
        /// one after another, more take them from a queue. 0 takes
        /// <see cref="LcmsThreadBudget.ThreadsPerFile(CompMs.MsdialCore.Parameter.ProcessBaseParameter)"/> of the
        /// parameter given to <see cref="GetMS2DecResults"/>. Each feature's result is written to its own index, so the
        /// results do not depend on it.
        /// </param>
        public Ms2Dec(double InitialProgress, double ProgressMax, int numThreads) {
            if (numThreads < 0) {
                throw new ArgumentOutOfRangeException(nameof(numThreads), numThreads, "The threads must be 0 (from the parameter) or more.");
            }
            this.InitialProgress = InitialProgress;
            this.ProgressMax = ProgressMax;
            _numThreads = numThreads;
        }

        private int _featuresSeededFromAnotherEnergy;
        private int _featuresWithoutProductIonScan;

        /// <summary>
        /// Features of the last <see cref="GetMS2DecResults"/> call, or of the <see cref="GetMS2DecResult"/> calls since,
        /// that have no product-ion scan at the target collision energy and were seeded from the nearest scan of another energy.
        /// </summary>
        public int FeaturesSeededFromAnotherEnergy => Volatile.Read(ref _featuresSeededFromAnotherEnergy);

        /// <summary>
        /// Features that have no product-ion scan at the target collision energy nor at any other, and so got an empty spectrum.
        /// </summary>
        public int FeaturesWithoutProductIonScan => Volatile.Read(ref _featuresWithoutProductIonScan);

        /// <summary>
        /// Deconvolutes every feature of one file at one collision energy.
        /// </summary>
        /// <remarks>
        /// A feature without a product-ion scan at <paramref name="targetCE"/> is seeded from its product-ion scan of any
        /// energy nearest the peak top, as the GUI does. Such features are reported in one console line per call, that is
        /// per file and energy, and not one line per feature (the former "Target CE cannot be found.").
        /// </remarks>
        public List<MSDecResult> GetMS2DecResults(AnalysisFileBean file, IDataProvider provider,
            IReadOnlyList<ChromatogramPeakFeature> chromPeakFeatures, MsdialLcmsParameter param, ChromatogramPeaksDataSummary summary,
            IupacDatabase iupac, IProgress<int>? progress, CancellationToken token, double targetCE = -1) {
            Volatile.Write(ref _featuresSeededFromAnotherEnergy, 0);
            Volatile.Write(ref _featuresWithoutProductIonScan, 0);
            var results = GetMS2DecResultsCore(file, provider, chromPeakFeatures, param, summary, iupac, progress, targetCE);
            var line = FormatTargetCEMissingSummary(file?.AnalysisFileName, targetCE, FeaturesSeededFromAnotherEnergy, FeaturesWithoutProductIonScan);
            if (line is not null) {
                Console.WriteLine(line);
            }
            return results;
        }

        /// <summary>
        /// The one console line for a file and energy, or null when every feature had a scan at the energy.
        /// </summary>
        internal static string? FormatTargetCEMissingSummary(string? fileName, double targetCE, int seededFromAnotherEnergy, int withoutProductIonScan) {
            if (seededFromAnotherEnergy <= 0 && withoutProductIonScan <= 0) {
                return null;
            }
            static string Features(int count) => count.ToString("N0", CultureInfo.InvariantCulture) + (count == 1 ? " feature" : " features");
            var parts = new List<string>();
            if (seededFromAnotherEnergy > 0) {
                parts.Add($"{Features(seededFromAnotherEnergy)} without a scan at that energy; the nearest other-energy scan was used as seed");
            }
            if (withoutProductIonScan > 0) {
                parts.Add($"{Features(withoutProductIonScan)} without a product-ion scan at any energy; their spectrum is empty");
            }
            var prefix = string.IsNullOrEmpty(fileName) ? string.Empty : fileName + ": ";
            return $"{prefix}Target CE {targetCE.ToString("0.##", CultureInfo.InvariantCulture)} eV: {string.Join("; ", parts)}.";
        }

        private List<MSDecResult> GetMS2DecResultsCore(AnalysisFileBean file, IDataProvider provider,
            IReadOnlyList<ChromatogramPeakFeature> chromPeakFeatures, MsdialLcmsParameter param, ChromatogramPeaksDataSummary summary,
            IupacDatabase iupac, IProgress<int>? progress, double targetCE) {

            var msdecResults = new List<MSDecResult>();
            var numThreads = _numThreads > 0 ? _numThreads : LcmsThreadBudget.ThreadsPerFile(param.ProcessBaseParam);
            ReportProgress reporter = ReportProgress.FromLength(progress, InitialProgress, ProgressMax);
            using var timings = Ms2DecTimings.Start(file?.AnalysisFileName, targetCE);
            var rawSpectra = SharedRawSpectra(file, provider, param);
            if (numThreads == 1) {
                foreach (var spot in chromPeakFeatures) {
                    var result = GetMS2DecResultCore(file, provider, rawSpectra, spot, param, summary, iupac, targetCE, timings);
                    result.ScanID = spot.PeakID;
                    msdecResults.Add(result);
                    reporter.Report(result.ScanID, chromPeakFeatures.Count);
                }
                return msdecResults;
            }
            else {
                var counter = 0;
                var msdecResultArray = new MSDecResult[chromPeakFeatures.Count];
                var queue = new ConcurrentQueue<int>(Enumerable.Range(0, chromPeakFeatures.Count));
                var tasks = new Task[numThreads];
                for (int i = 0; i < numThreads; i++) {
                    tasks[i] = Task.Run(() => { 
                        while (queue.TryDequeue(out var index)) {
                            var spot = chromPeakFeatures[index];
                            var result = GetMS2DecResultCore(file, provider, rawSpectra, spot, param, summary, iupac, targetCE, timings);
                            result.ScanID = spot.PeakID;
                            msdecResultArray[index] = result;
                            reporter.Report(Interlocked.Increment(ref counter), chromPeakFeatures.Count);
                        }
                    });
                }
                Task.WaitAll(tasks);
                return msdecResultArray.ToList();
            }

        }

        /// <summary>
        /// The MS1 spectra of one file, from which the deconvolution of a DIA feature takes the MS1 chromatogram of its
        /// precursor, built once for every feature of one <see cref="GetMS2DecResults"/> call (one file and energy).
        /// </summary>
        /// <remarks>
        /// It used to be built again for every feature, and each build sorted every spectrum of the file by retention
        /// time and allocated one retention time per scan before a single chromatogram was read. One instance gives the
        /// same chromatograms: the provider's spectra do not change during the call, the sort is the same stable sort,
        /// and after construction a <see cref="RawSpectra"/> is only read. Its typed view is built once under a
        /// <see cref="Lazy{T}"/>, and its per-scan spectra are wrappers of the scans' own peak arrays, so the workers can
        /// share it. It is built at the first feature that reaches the chromatograms, which a DDA file never does.
        /// </remarks>
        private static Lazy<RawSpectra> SharedRawSpectra(AnalysisFileBean file, IDataProvider provider, MsdialLcmsParameter param) {
            return new Lazy<RawSpectra>(() => new RawSpectra(provider, param.IonMode, file.AcquisitionType), LazyThreadSafetyMode.ExecutionAndPublication);
        }

        /// <summary>
        /// Deconvolutes one feature. Each call builds its own MS1 spectra when it needs them; the deconvolution of a whole
        /// file (<see cref="GetMS2DecResults"/>) builds them once for all its features instead.
        /// </summary>
        public MSDecResult GetMS2DecResult(AnalysisFileBean file,
            IDataProvider provider, ChromatogramPeakFeature chromPeakFeature,
            MsdialLcmsParameter param, ChromatogramPeaksDataSummary summary,
            IupacDatabase iupac, double targetCE = -1) { // targetCE is used in multiple CEs option
            return GetMS2DecResultCore(file, provider, SharedRawSpectra(file, provider, param), chromPeakFeature, param, summary, iupac, targetCE, Ms2DecTimings.Off);
        }

        private MSDecResult GetMS2DecResultCore(AnalysisFileBean file,
            IDataProvider provider, Lazy<RawSpectra> rawSpectra, ChromatogramPeakFeature chromPeakFeature,
            MsdialLcmsParameter param, ChromatogramPeaksDataSummary summary,
            IupacDatabase iupac, double targetCE, Ms2DecTimings timings) {
            using (timings.Peak.Measure()) {
                return DeconvolutePeak(file, provider, rawSpectra, chromPeakFeature, param, summary, iupac, targetCE, timings);
            }
        }

        private MSDecResult DeconvolutePeak(AnalysisFileBean file,
            IDataProvider provider, Lazy<RawSpectra> rawSpectra, ChromatogramPeakFeature chromPeakFeature,
            MsdialLcmsParameter param, ChromatogramPeaksDataSummary summary,
            IupacDatabase iupac, double targetCE, Ms2DecTimings timings) {

            //if (Math.Abs(chromPeakFeature.PeakFeature.ChromXsTop.RT.Value - 9.795) < 0.01 && Math.Abs(chromPeakFeature.Mass - 609.59631) < 0.01) {
            //    Console.WriteLine();
            //}

            // check target CE ID
            var targetSpecID = DataAccess.GetTargetCEIndexNearestPeakTop(chromPeakFeature, targetCE, out var isTargetCEMissing);
            if (isTargetCEMissing) {
                if (targetSpecID >= 0) {
                    Interlocked.Increment(ref _featuresSeededFromAnotherEnergy);
                }
                else {
                    Interlocked.Increment(ref _featuresWithoutProductIonScan);
                }
            }

            //first, the MS/MS spectrum at the scan point of peak top is stored.
            if (targetSpecID < 0) return MSDecObjectHandler.GetDefaultMSDecResult(chromPeakFeature);
            RawSpectrum spectrum = provider.LoadMsSpectrumFromIndex(targetSpecID);
            var intensityTop = spectrum.Spectrum.DefaultIfEmpty().Max(p => p.Intensity);
            var cSpectrum = DataAccess.GetCentroidMassSpectra(spectrum, param.MS2DataType,
                Math.Max((float)intensityTop * param.ChromDecBaseParam.RelativeAmplitudeCutoff, param.ChromDecBaseParam.AmplitudeCutoff),
                param.Ms2MassRangeBegin, param.Ms2MassRangeEnd);
            if (cSpectrum.IsEmptyOrNull()) return MSDecObjectHandler.GetDefaultMSDecResult(chromPeakFeature);

            var curatedSpectra = new List<SpectrumPeak>(); // used for normalization of MS/MS intensities
            var precursorMz = chromPeakFeature.PeakFeature.Mass;
            var amplitudeTop = cSpectrum.DefaultIfEmpty().Max(p => p?.Intensity) ?? 0d;
            var threshold = Math.Max(Math.Max(amplitudeTop * param.ChromDecBaseParam.RelativeAmplitudeCutoff, param.ChromDecBaseParam.AmplitudeCutoff), 0.1);

            foreach (var peak in cSpectrum.Where(n => n.Intensity > threshold)) { //preparing MS/MS chromatograms -> peaklistList
                if (param.RemoveAfterPrecursor && precursorMz + param.KeptIsotopeRange < peak.Mass) continue;
                curatedSpectra.Add(peak);
            }
            if (curatedSpectra.IsEmptyOrNull()) return MSDecObjectHandler.GetDefaultMSDecResult(chromPeakFeature);

            if (!file.IsDoMs2ChromDeconvolution) {
                if (param.IsDoAndromedaMs2Deconvolution)
                    return MSDecObjectHandler.GetAndromedaSpectrum(chromPeakFeature, curatedSpectra, param, iupac, Math.Abs(chromPeakFeature.PeakCharacter.Charge));
                else
                    return MSDecObjectHandler.GetMSDecResultByRawSpectrum(chromPeakFeature, curatedSpectra);
            }
            //if (param.AcquisitionType == Common.Enum.AcquisitionType.DDA) {
            //    return MSDecObjectHandler.GetMSDecResultByRawSpectrum(chromPeakFeature, curatedSpectra);
            //}

            //check the RT range to be considered for chromatogram deconvolution
            var (startRt, endRt)= summary.GetPeakRange(chromPeakFeature);

            //preparing MS1 and MS/MS chromatograms
            //note that the MS1 chromatogram trace (i.e. EIC) is also used as the candidate of model chromatogram
            RawSpectra rawSpectrum;
            using (timings.RawSpectraBuild.Measure()) {
                rawSpectrum = rawSpectra.Value;
            }
            var chromatogramRange = new ChromatogramRange(startRt, endRt, ChromXType.RT, ChromXUnit.Min);
            List<ChromatogramPeak> ms1Peaklist;
            using (timings.Ms1Eic.Measure()) {
                ms1Peaklist = ((Chromatogram)rawSpectrum.GetMS1ExtractedChromatogram(new MzRange(precursorMz, param.CentroidMs1Tolerance), chromatogramRange)).AsPeakArray();
            }

            var startIndex = ms1Peaklist[0].ID;
            var endIndex = ms1Peaklist[ms1Peaklist.Count - 1].ID;
            var minimumDiff = double.MaxValue;
            var minimumID = (int)(ms1Peaklist.Count / 2);

            // Define the scan number of peak top in the array of MS1 chromatogram restricted by the retention time range
            foreach (var (peak, index) in ms1Peaklist.WithIndex()) {
                var diff = Math.Abs(peak.ChromXs.Value - chromPeakFeature.ChromXs.Value);
                if (diff < minimumDiff) {
                    minimumDiff = diff; minimumID = index;
                }
            }
            int topScanNum = minimumID;

            List<double> productMzs = curatedSpectra.Select(x => (double)x.Mass).ToList();
            List<ValuePeak[]> ms2ValuePeaksList;
            using (timings.Ms2ValuePeaks.Measure()) {
                ms2ValuePeaksList = DataAccess.GetMs2ValuePeaks(provider, precursorMz, startIndex, endIndex, productMzs, param, file.AcquisitionType, targetCE, ChromXType.RT, ChromXUnit.Min, timings.RetrieveIntensities);
            }
            var sMs2Chromatograms = new List<ExtractedIonChromatogram>();
            using (timings.Ms2Smoothing.Measure()) {
                foreach (var (ms2Peaks, productMz) in ms2ValuePeaksList.ZipInternal(productMzs)) {
                    ExtractedIonChromatogram chromatogram = new ExtractedIonChromatogram(ms2Peaks, ChromXType.RT, ChromXUnit.Min, productMz).ChromatogramSmoothing(param.SmoothingMethod, param.SmoothingLevel);
                    sMs2Chromatograms.Add(chromatogram);
                }
            }

            //Do MS2Dec deconvolution
            if (sMs2Chromatograms.Count > 0) {

                if (ms2ValuePeaksList[0].Length > 1 && ms2ValuePeaksList[0].Length < ms1Peaklist.Count - 1) {
                    var ms2peaklist = ms2ValuePeaksList[0];
                    startIndex = ms2peaklist[0].Id;
                    endIndex = ms2peaklist[ms2peaklist.Length - 1].Id;
                    minimumDiff = double.MaxValue;
                    minimumID = (int)(ms2peaklist.Length / 2);

                    // Define the scan number of peak top in the array of MS1 chromatogram restricted by the retention time range
                    foreach (var (peak, index) in ms2peaklist.WithIndex()) {
                        var diff = Math.Abs(peak.Time - chromPeakFeature.ChromXs.Value);
                        if (diff < minimumDiff) {
                            minimumDiff = diff; minimumID = index;
                        }
                    }
                    topScanNum = minimumID;
                }

                MSDecResult msdecResult;
                using (timings.MsDec.Measure()) {
                    msdecResult = MSDecHandler.GetMSDecResult(sMs2Chromatograms, param, topScanNum);
                }
                if (msdecResult == null) { //if null (any pure chromatogram is not found.)
                    if (param.IsDoAndromedaMs2Deconvolution)
                        return MSDecObjectHandler.GetAndromedaSpectrum(chromPeakFeature, curatedSpectra, param, iupac, Math.Abs(chromPeakFeature.PeakCharacter.Charge));
                    else
                        return MSDecObjectHandler.GetMSDecResultByRawSpectrum(chromPeakFeature, curatedSpectra);
                }
                else {
                    if (param.IsDoAndromedaMs2Deconvolution) {
                        msdecResult.Spectrum = DataAccess.GetAndromedaMS2Spectrum(msdecResult.Spectrum, param, iupac, Math.Abs(chromPeakFeature.PeakCharacter.Charge));
                    }
                    if (param.KeepOriginalPrecursorIsotopes) { //replace deconvoluted precursor isotopic ions by the original precursor ions
                        msdecResult.Spectrum = MSDecObjectHandler.ReplaceDeconvolutedIsopicIonsToOriginalPrecursorIons(msdecResult, curatedSpectra, chromPeakFeature, param);
                    }
                }
                msdecResult.ChromXs = chromPeakFeature.ChromXs;
                msdecResult.RawSpectrumID = targetSpecID;
                msdecResult.PrecursorMz = precursorMz;

                foreach (var chrom in sMs2Chromatograms) {
                    chrom.Dispose();
                }
                return msdecResult;
            }

            //var smoothedMs2ChromPeaksList = new List<List<ChromatogramPeak>>();
            //var ms2ChromPeaksList = DataAccess.GetMs2Peaklistlist(provider, precursorMz, startIndex, endIndex, curatedSpectra.Select(x => (double)x.Mass).ToList(), param, targetCE);

            //foreach (var chromPeaks in ms2ChromPeaksList) {
            //    var sChromPeaks = new Chromatogram(chromPeaks, ChromXType.RT, ChromXUnit.Min).Smoothing(param.SmoothingMethod, param.SmoothingLevel);
            //    smoothedMs2ChromPeaksList.Add(sChromPeaks);
            //}

            //Do MS2Dec deconvolution
            //if (smoothedMs2ChromPeaksList.Count > 0) {
            //    var msdecResult = MSDecHandler.GetMSDecResult(smoothedMs2ChromPeaksList, param, topScanNum);
            //    if (msdecResult == null) { //if null (any pure chromatogram is not found.)
            //        if (param.IsDoAndromedaMs2Deconvolution)
            //            return MSDecObjectHandler.GetAndromedaSpectrum(chromPeakFeature, curatedSpectra, param, iupac, Math.Abs(chromPeakFeature.PeakCharacter.Charge));
            //        else
            //            return MSDecObjectHandler.GetMSDecResultByRawSpectrum(chromPeakFeature, curatedSpectra);
            //    }
            //    else {
            //        if (param.IsDoAndromedaMs2Deconvolution) {
            //            msdecResult.Spectrum = DataAccess.GetAndromedaMS2Spectrum(msdecResult.Spectrum, param, iupac, Math.Abs(chromPeakFeature.PeakCharacter.Charge));
            //        }
            //        if (param.KeepOriginalPrecursorIsotopes) { //replace deconvoluted precursor isotopic ions by the original precursor ions
            //            msdecResult.Spectrum = MSDecObjectHandler.ReplaceDeconvolutedIsopicIonsToOriginalPrecursorIons(msdecResult, curatedSpectra, chromPeakFeature, param);
            //        }
            //    }
            //    msdecResult.ChromXs = chromPeakFeature.ChromXs;
            //    msdecResult.RawSpectrumID = targetSpecID;
            //    msdecResult.PrecursorMz = precursorMz;
            //    return msdecResult;
            //}
            
            return MSDecObjectHandler.GetDefaultMSDecResult(chromPeakFeature);
        }

        /// <summary>
        /// The stage timing (MSDIAL_STAGE_TIMING) of one file at one collision energy: each step of the deconvolution
        /// summed over its peaks and threads, one row per step, with the energy in the detail column. With the timing
        /// off, <see cref="Off"/>, whose steps read no clock.
        /// </summary>
        /// <remarks>
        /// "ms2dec peak" is the whole of each peak's deconvolution. Within it, "ms2dec rawspectra build" is getting the
        /// spectra collection, which the first peak that needs it builds once for the file and energy, so the other peaks
        /// add only their wait for that build; "ms1 eic" extracts the MS1 chromatogram (building the collection's typed spectra on the
        /// first extraction), "ms2 value peaks" reads the product-ion traces, of which "ms2 retrieve intensities" is the
        /// binning of each scan, "ms2 smoothing" smooths the traces, and "msdec" deconvolutes them. A peak that ends
        /// before a step adds nothing to it, so a data-dependent file has only "ms2dec peak".
        /// </remarks>
        private sealed class Ms2DecTimings : IDisposable
        {
            public static readonly Ms2DecTimings Off = new Ms2DecTimings(null, null, false);

            private Ms2DecTimings(string? file, string? detail, bool on) {
                StageAccumulator Step(string stage) => on ? StageTiming.Accumulate(file, stage, detail) : StageAccumulator.Off;
                Peak = Step("ms2dec peak");
                RawSpectraBuild = Step("ms2dec rawspectra build");
                Ms1Eic = Step("ms2dec ms1 eic");
                Ms2ValuePeaks = Step("ms2dec ms2 value peaks");
                RetrieveIntensities = Step("ms2dec ms2 retrieve intensities");
                Ms2Smoothing = Step("ms2dec ms2 smoothing");
                MsDec = Step("ms2dec msdec");
            }

            public StageAccumulator Peak { get; }
            public StageAccumulator RawSpectraBuild { get; }
            public StageAccumulator Ms1Eic { get; }
            public StageAccumulator Ms2ValuePeaks { get; }
            public StageAccumulator RetrieveIntensities { get; }
            public StageAccumulator Ms2Smoothing { get; }
            public StageAccumulator MsDec { get; }

            public static Ms2DecTimings Start(string? file, double targetCE) {
                if (!StageTiming.IsEnabled) {
                    return Off;
                }
                var detail = targetCE >= 0 ? "ce=" + targetCE.ToString("0.##", CultureInfo.InvariantCulture) : null;
                return new Ms2DecTimings(file, detail, true);
            }

            public void Dispose() {
                Peak.Dispose();
                RawSpectraBuild.Dispose();
                Ms1Eic.Dispose();
                Ms2ValuePeaks.Dispose();
                RetrieveIntensities.Dispose();
                Ms2Smoothing.Dispose();
                MsDec.Dispose();
            }
        }
    }
}
