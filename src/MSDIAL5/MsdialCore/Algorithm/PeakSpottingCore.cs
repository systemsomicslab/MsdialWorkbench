using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.FormulaGenerator.Function;
using CompMs.Common.Interfaces;
using CompMs.Common.Utility;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Algorithm {
    public sealed class PeakSpottingCore {
        private readonly ParameterBase _parameter;
        private readonly bool _applyTailingCleanup;

        public PeakSpottingCore(ParameterBase parameter) : this(parameter, applyTailingCleanup: true) {
        }

        /// <param name="applyTailingCleanup">
        /// Whether the peak cleanups that the parameter asks for, the tail spike and the ladder noise cleanup, run. False
        /// where a given ion is looked for, such as an RT anchor.
        /// </param>
        public PeakSpottingCore(ParameterBase parameter, bool applyTailingCleanup) {
            _parameter = parameter;
            _applyTailingCleanup = applyTailingCleanup;
        }

        /// <summary>
        /// The detected peaks that the peak cleanups removed in the last detection; null when no cleanup ran, which is
        /// not the same as a cleanup that found nothing.
        /// </summary>
        public IReadOnlyList<RemovedPeak> RemovedPeaks { get; private set; }

        // feature detection for rt (or ion mobility), m/z, and intensity (3D) data 
        // this method can be used in GC-MS, LC-MS, and IM-MS project
        public List<ChromatogramPeakFeature> Execute3DFeatureDetection(AnalysisFileBean file, IDataProvider provider, int numThreads, CancellationToken token, ReportProgress reporter, ChromatogramRange chromatogramRange) {
            var isTargetedMode = !_parameter.CompoundListInTargetMode.IsEmptyOrNull();
            if (isTargetedMode) {
                return Execute3DFeatureDetectionTargetMode(file, provider, numThreads, token, chromatogramRange);
            }
            return Execute3DFeatureDetectionNormalMode(file, provider, numThreads, token, reporter, chromatogramRange);
        }

        public List<ChromatogramPeakFeature> Execute3DFeatureDetectionTargetMode(AnalysisFileBean file, IDataProvider provider, int numThreads, CancellationToken token, ChromatogramRange chromatogramRange) {
            token.ThrowIfCancellationRequested();
            if (numThreads <= 1) {
                return Execute3DFeatureDetectionTargetMode(file, provider, _parameter.CompoundListInTargetMode, chromatogramRange, token);
            }
            else {
                return Execute3DFeatureDetectionTargetModeByMultiThread(file, provider, numThreads, token, chromatogramRange);
            }
        }

        public List<ChromatogramPeakFeature> Execute3DFeatureDetectionNormalMode(AnalysisFileBean file, IDataProvider provider, int numThreads, CancellationToken token, ReportProgress reporter, ChromatogramRange chromatogramRange) {
            token.ThrowIfCancellationRequested();
            if (numThreads <= 1) {
                return Execute3DFeatureDetectionNormalModeBySingleThread(file, provider, token, reporter, chromatogramRange);
            }
            else {
                return Execute3DFeatureDetectionNormalModeByMultiThread(file, provider, numThreads, token, reporter, chromatogramRange);
            }
        }

        public List<ChromatogramPeakFeature> GetCombinedChromPeakFeatures(List<List<ChromatogramPeakFeature>> featuresList, IDataProvider provider, AcquisitionType type, int numThreads = 1, CancellationToken token = default) {
            token.ThrowIfCancellationRequested();
            var cmbinedFeatures = GetCombinedChromPeakFeatures(featuresList);
            cmbinedFeatures = GetRecalculatedChromPeakFeaturesByMs1MsTolerance(cmbinedFeatures, provider, type, token);

            // test
            cmbinedFeatures = cmbinedFeatures.OrderBy(n => n.PeakFeature.Mass).ThenBy(n => n.PeakFeature.ChromXsTop.Value).ToList();
            cmbinedFeatures = GetFurtherCleanupedChromPeakFeatures(cmbinedFeatures, token);
            if (_applyTailingCleanup && _parameter.MachineCategory == MachineCategory.LCMS) {
                // A targeted compound's peak stays however it looks; the detection was asked for it.
                var removeLadderNoise = _parameter.PeakPickBaseParam.RemoveLadderNoise && _parameter.CompoundListInTargetMode.IsEmptyOrNull();
                var removedPeaks = _parameter.RemoveTailingPeakArtifacts || removeLadderNoise ? new List<RemovedPeak>() : null;
                if (_parameter.RemoveTailingPeakArtifacts) {
                    cmbinedFeatures = FinalTailingPeakCleanup.Filter(cmbinedFeatures, provider, type, _parameter, removedPeaks);
                }
                if (removeLadderNoise) {
                    cmbinedFeatures = FinalLadderNoiseCleanup.Filter(cmbinedFeatures, provider, type, _parameter, numThreads, removedPeaks);
                }
                RemovedPeaks = removedPeaks;
            }
            cmbinedFeatures = GetOtherChromPeakFeatureProperties(cmbinedFeatures);

            return cmbinedFeatures;
        }

        // The single-thread path visits exactly the mass slices of the multi-thread path
        // (GetMassSlices, whose list includes the end of the MS1 range), extracts them with the
        // same EIC routine and finalizes them with the same FinalizePeakSpottingResult, so
        // NumThreads = 1 gives the same peak list as any other thread count. It used to stop at
        // 'focusedMass < endMass' and so dropped the last slice (for nominal-mass GC-MS, m/z 600
        // when the MS1 range ends at 600).
        private List<ChromatogramPeakFeature> Execute3DFeatureDetectionNormalModeBySingleThread(AnalysisFileBean file, IDataProvider provider, CancellationToken token, ReportProgress reporter, ChromatogramRange chromatogramRange) {
            var (targetMasses, massStep) = GetMassSlices(provider);
            var chromPeakFeaturesArray = new List<ChromatogramPeakFeature>[targetMasses.Count];

            var rawSpectra = new RawSpectra(provider.LoadMs1Spectrums(), _parameter.IonMode, file.AcquisitionType);
            var detector = new PeakDetection(_parameter.MinimumDatapoints, _parameter.MinimumAmplitude);
            foreach (var (chromatogram, index) in rawSpectra.GetMS1ExtractedChromatograms(targetMasses, _parameter.MassSliceWidth, chromatogramRange).WithIndex()) {
                using (chromatogram) {
                    token.ThrowIfCancellationRequested();
                    chromPeakFeaturesArray[index] = GetChromatogramPeakFeatures_Temp2(provider, detector, chromatogram, file.AcquisitionType);
                }
                reporter?.Report(index + 1, targetMasses.Count);
            }

            token.ThrowIfCancellationRequested();
            return FinalizePeakSpottingResult(chromPeakFeaturesArray, massStep, provider, file.AcquisitionType, token: token);
        }

        private List<ChromatogramPeakFeature> Execute3DFeatureDetectionNormalModeByMultiThread(AnalysisFileBean file, IDataProvider provider, int numThreads, CancellationToken token, ReportProgress reporter, ChromatogramRange chromatogramRange) {
            var (targetMasses, massStep) = GetMassSlices(provider);
            var chromPeakFeaturesArray = new List<ChromatogramPeakFeature>[targetMasses.Count];

            numThreads = Math.Max(2, numThreads);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            using (var bc = new BlockingCollection<(ExtractedIonChromatogram, int)>(numThreads * 4)) {
                var counter = 0;
                var rawSpectra = new RawSpectra(provider.LoadMs1Spectrums(), _parameter.IonMode, file.AcquisitionType);
                var tasks = new Task[numThreads];
                tasks[0] = ProduceChromatogramAsync(bc, rawSpectra, chromatogramRange, targetMasses, linkedCts);
                for (int i = 1; i < numThreads; i++) {
                    var detector = new PeakDetection(_parameter.MinimumDatapoints, _parameter.MinimumAmplitude);
                    tasks[i] = ConsumeChromatogramAsync(bc, provider, detector, chromPeakFeaturesArray, file.AcquisitionType, () => reporter?.Report(Interlocked.Increment(ref counter), targetMasses.Count), linkedCts);
                }
                try {
                    Task.WaitAll(tasks);
                }
                catch (AggregateException ex) when (token.IsCancellationRequested
                    && ex.InnerExceptions.All(error => error is OperationCanceledException canceled
                        && (canceled.CancellationToken == linkedCts.Token || canceled.CancellationToken == token))) {
                    throw new OperationCanceledException(token);
                }
                finally {
                    while (bc.TryTake(out var item)) {
                        item.Item1.Dispose();
                    }
                }
            }

            token.ThrowIfCancellationRequested();
            return FinalizePeakSpottingResult(chromPeakFeaturesArray, massStep, provider, file.AcquisitionType, numThreads, token);
        }

        private Task ProduceChromatogramAsync(BlockingCollection<(ExtractedIonChromatogram, int)> bc, RawSpectra rawSpectra, ChromatogramRange range, IEnumerable<double> targetMasses, CancellationTokenSource linkedCts) {
            var linkedToken = linkedCts.Token;
            // Always run the producer so that it completes adding even if cancellation comes first.
            return Task.Run(() =>
            {
                try {
                    linkedToken.ThrowIfCancellationRequested();
                    foreach (var (chromatogram, index) in rawSpectra.GetMS1ExtractedChromatograms(targetMasses, _parameter.MassSliceWidth, range).WithIndex()) {
                        try {
                            bc.Add((chromatogram, index), linkedToken);
                        }
                        catch {
                            chromatogram.Dispose();
                            throw;
                        }
                    }
                }
                catch {
                    linkedCts.Cancel();
                    throw;
                }
                finally {
                    bc.CompleteAdding();
                }
            });
        }

        private Task ConsumeChromatogramAsync(BlockingCollection<(ExtractedIonChromatogram, int)> bc, IDataProvider provider, PeakDetection detector, List<ChromatogramPeakFeature>[] chromPeakFeaturesArray, AcquisitionType type, Action report, CancellationTokenSource linkedCts) {
            var linkedToken = linkedCts.Token;
            return Task.Run(() =>
            {
                try {
                    foreach (var (chromatogram, index) in bc.GetConsumingEnumerable(linkedToken)) {
                        using (chromatogram) {
                            chromPeakFeaturesArray[index] = GetChromatogramPeakFeatures_Temp2(provider, detector, chromatogram, type);
                            report?.Invoke();
                        }
                    }
                }
                catch {
                    linkedCts.Cancel();
                    throw;
                }
            });
        }

        public List<ChromatogramPeakFeature> FinalizePeakSpottingResult(List<ChromatogramPeakFeature>[] chromPeakFeaturesArray, float massStep, IDataProvider provider, AcquisitionType type, int numThreads = 1, CancellationToken token = default) {
            var chromPeakFeaturesList = new List<List<ChromatogramPeakFeature>>();
            foreach (var features in chromPeakFeaturesArray.OrEmptyIfNull()) {
                token.ThrowIfCancellationRequested();
                if (features.IsEmptyOrNull()) {
                    continue;
                }

                var filteredFeatures = RemovePeakAreaBeanRedundancy(chromPeakFeaturesList, features, massStep);
                if (filteredFeatures.IsEmptyOrNull()) {
                    continue;
                }
                chromPeakFeaturesList.Add(filteredFeatures);
            }
            return GetCombinedChromPeakFeatures(chromPeakFeaturesList, provider, type, numThreads, token);
        }

        /// <summary>
        /// The mass slices peak spotting visits, shared by the single-thread and the multi-thread
        /// paths: the MS1 range of the file clipped to [MassRangeBegin, MassRangeEnd], widened to
        /// whole numbers with a step of 1 for nominal-mass data, from start to end inclusive.
        /// </summary>
        internal (List<double> TargetMasses, float MassStep) GetMassSlices(IDataProvider provider) {
            var (startMass, endMass) = provider.GetMs1Range(_parameter.IonMode);
            startMass = Math.Max(startMass, _parameter.MassRangeBegin);
            endMass = Math.Min(endMass, _parameter.MassRangeEnd);
            float massStep = _parameter.MassSliceWidth;
            if (_parameter.AccuracyType == AccuracyType.IsNominal) {
                massStep = 1.0F;
                System.Diagnostics.Debug.Assert(_parameter.MassSliceWidth == .5f);
                startMass = (float)Math.Floor(startMass);
                endMass = (float)Math.Ceiling(endMass);
            }
            return (GetFocusedMassList(startMass, endMass, massStep), massStep);
        }

        public List<double> GetFocusedMassList(float startMass, float endMass, float massStep) {
            var massList = new List<double>();
            var focusedMass = startMass;
            while (focusedMass <= endMass) {
                massList.Add(focusedMass);
                focusedMass += massStep;
            }
            return massList;
        }

        public List<ChromatogramPeakFeature> Execute3DFeatureDetectionTargetModeBySingleThread(AnalysisFileBean file, IDataProvider provider, ChromatogramRange chromatogramRange) {
            return Execute3DFeatureDetectionTargetMode(file, provider, _parameter.CompoundListInTargetMode, chromatogramRange);
        }

        public List<ChromatogramPeakFeature> Execute3DFeatureDetectionTargetMode(AnalysisFileBean file, IDataProvider provider, List<MoleculeMsReference> targetedScans, ChromatogramRange chromatogramRange, CancellationToken token = default) {
            var chromPeakFeaturesList = new List<List<ChromatogramPeakFeature>>();
            if (targetedScans.IsEmptyOrNull()) return null;
            var rawSpectra = new RawSpectra(provider.LoadMs1Spectrums(), _parameter.IonMode, file.AcquisitionType);
            foreach (var targetComp in targetedScans) {
                token.ThrowIfCancellationRequested();
                var chromPeakFeatures = GetChromatogramPeakFeatures(rawSpectra, provider, (float)targetComp.PrecursorMz, chromatogramRange);
                if (!chromPeakFeatures.IsEmptyOrNull())
                    chromPeakFeaturesList.Add(chromPeakFeatures);
            }

            return GetCombinedChromPeakFeatures(chromPeakFeaturesList, provider, file.AcquisitionType, token: token);
        }

        public List<ChromatogramPeakFeature> Execute3DFeatureDetectionTargetModeByMultiThread(AnalysisFileBean file, IDataProvider provider, int numThreads, CancellationToken token, ChromatogramRange chromatogramRange) {
            var targetedScans = _parameter.CompoundListInTargetMode;
            return Execute3DFeatureDetectionTargetModeByMultiThread(file, provider, targetedScans, numThreads, token, chromatogramRange);
        }

        public List<ChromatogramPeakFeature> Execute3DFeatureDetectionTargetModeByMultiThread(AnalysisFileBean file, IDataProvider provider, List<MoleculeMsReference> targetedScans, int numThreads, CancellationToken token, ChromatogramRange chromatogramRange) {
            token.ThrowIfCancellationRequested();
            var spectrumList = provider.LoadMs1Spectrums();
            if (targetedScans.IsEmptyOrNull()) return null;
            var rawSpectra = new RawSpectra(provider.LoadMs1Spectrums(), _parameter.IonMode, file.AcquisitionType);
            var chromPeakFeaturesList = targetedScans
                .AsParallel()
                .AsOrdered()
                .WithCancellation(token)
                .WithDegreeOfParallelism(numThreads)
                .Select(targetedScan => GetChromatogramPeakFeatures(rawSpectra, provider, (float)targetedScan.PrecursorMz, chromatogramRange))
                .Where(features => !features.IsEmptyOrNull())
                .ToList();
            return GetCombinedChromPeakFeatures(chromPeakFeaturesList, provider, file.AcquisitionType, token: token);
        }

        public List<ChromatogramPeakFeature> GetChromatogramPeakFeatures(RawSpectra rawSpectra, IDataProvider provider, float focusedMass, ChromatogramRange chromatogramRange) {

            //get EIC chromatogram
            var chromatogram = rawSpectra.GetMS1ExtractedChromatogram(new MzRange(focusedMass, _parameter.MassSliceWidth), chromatogramRange);
            if (chromatogram.IsEmpty) return null;

            //get peak detection result
            var chromPeakFeatures = GetChromatogramPeakFeatures(chromatogram);
            if (chromPeakFeatures == null || chromPeakFeatures.Count == 0) return null;
            var peaks = ((Chromatogram)chromatogram).AsPeakArray();
            SetRawDataAccessID2ChromatogramPeakFeatures(chromPeakFeatures, provider, peaks, rawSpectra.AcquisitionType);

            //filtering out noise peaks considering smoothing effects and baseline effects
            chromPeakFeatures = GetBackgroundSubtractedPeaks(chromPeakFeatures, peaks);
            if (chromPeakFeatures == null || chromPeakFeatures.Count == 0) return null;

            return chromPeakFeatures;
        }

        public ExtractedIonChromatogram GetChromatogram(RawSpectra rawSpectra, float focusedMass, ChromatogramRange chromatogramRange) {
            //get EIC chromatogram
            return rawSpectra.GetMS1ExtractedChromatogram(new MzRange(focusedMass, _parameter.MassSliceWidth), chromatogramRange);
        }

        public List<ChromatogramPeakFeature> GetChromatogramPeakFeatures_Temp2(IDataProvider provider, PeakDetection detector, ExtractedIonChromatogram chromatogram, AcquisitionType type) {
            if (chromatogram.IsEmpty) return null;

            //get peak detection result
            var chromPeakFeatures = GetChromatogramPeakFeatures(chromatogram, detector);
            if (chromPeakFeatures == null || chromPeakFeatures.Count == 0) return null;
            SetRawDataAccessID2ChromatogramPeakFeatures(chromPeakFeatures, provider, type);

            //filtering out noise peaks considering smoothing effects and baseline effects
            chromPeakFeatures = GetBackgroundSubtractedPeaks(chromPeakFeatures, chromatogram);
            if (chromPeakFeatures == null || chromPeakFeatures.Count == 0) return null;

            return chromPeakFeatures;
        }

        #region ion mobility utilities
        public List<ChromatogramPeakFeature> ExecutePeakDetectionOnDriftTimeAxis(List<ChromatogramPeakFeature> chromPeakFeatures, RawSpectra rawSpectra, float accumulatedRtRange, bool matchAifDrift = false) {
            var newSpots = new List<ChromatogramPeakFeature>();
            foreach (var peakSpot in chromPeakFeatures) {
                peakSpot.DriftChromFeatures = new List<ChromatogramPeakFeature>();

                //var rtWidth = peakSpot.PeakWidth();
                //if (rtWidth > 0.6) rtWidth = 0.6F;
                //if (rtWidth < 0.2) rtWidth = 0.2F;

                // accumulatedRtRange can be replaced by rtWidth actually, but for alignment results, we have to adjust the RT range to equally estimate the peaks on drift axis
                var chromatogram = rawSpectra.GetDriftChromatogramByScanRtMz(peakSpot.MS1RawSpectrumIdTop, (float)peakSpot.ChromXs.Value, accumulatedRtRange, (float)peakSpot.PeakFeature.Mass, _parameter.CentroidMs1Tolerance);
                if (chromatogram.IsEmpty) continue;
                var peaksOnDriftTime = GetPeakAreaBeanListOnDriftTimeAxis(chromatogram, peakSpot, rawSpectra, accumulatedRtRange, matchAifDrift);
                if (peaksOnDriftTime == null || peaksOnDriftTime.Count == 0) continue;
                peakSpot.DriftChromFeatures = peaksOnDriftTime;
                newSpots.Add(peakSpot);
            }
            return newSpots;
        }

        private List<ChromatogramPeakFeature> GetPeakAreaBeanListOnDriftTimeAxis(Chromatogram chromatogram, ChromatogramPeakFeature rtPeakFeature, RawSpectra rawSpectra, double accumulatedRtRange, bool matchAifDrift) {

            var smoothedPeaklist = chromatogram.ChromatogramSmoothing(_parameter.SmoothingMethod, _parameter.SmoothingLevel).AsPeakArray();
            var detectedPeaks = PeakDetection.PeakDetectionVS1(smoothedPeaklist, _parameter.MinimumDatapoints, _parameter.MinimumAmplitude * 0.25) ?? new List<PeakDetectionResult>(0);
            var maxIntensityAtPeaks = detectedPeaks.DefaultIfEmpty().Max(n => n?.IntensityAtPeakTop) ?? 0d;

            var peaks = new List<ChromatogramPeakFeature>();
            var counter = 0;
            foreach (var result in detectedPeaks) {
                if (result.IsWeakCompareTo(maxIntensityAtPeaks)) {
                    continue;
                }

                var driftFeature = BuildDriftPeakFeature(result, rtPeakFeature, counter, chromatogram, rawSpectra, accumulatedRtRange, matchAifDrift);
                peaks.Add(driftFeature);
                counter++;
            }
            peaks = GetBackgroundSubtractedPeaks(peaks, chromatogram);
            if (peaks == null || peaks.Count == 0) return null;
            return peaks;
        }

        private ChromatogramPeakFeature BuildDriftPeakFeature(PeakDetectionResult result, ChromatogramPeakFeature rtPeakFeature, int peakId, Chromatogram chromatogram, RawSpectra rawSpectra, double accumulatedRtRange, bool matchAifDrift) {
            var driftFeature = ChromatogramPeakFeature.FromPeakDetectionResult(result, chromatogram, rtPeakFeature.PeakFeature.Mass);
            driftFeature.PeakID = peakId;
            driftFeature.ParentPeakID = rtPeakFeature.PeakID;
            driftFeature.IonMode = rtPeakFeature.IonMode;
            driftFeature.PeakFeature.ChromXsLeft.RT = new RetentionTime(rtPeakFeature.PeakFeature.ChromXsTop.RT.Value - accumulatedRtRange * 0.5, unit: driftFeature.PeakFeature.ChromXsLeft.RT.Unit);
            driftFeature.PeakFeature.ChromXsTop.RT = new RetentionTime(rtPeakFeature.PeakFeature.ChromXsTop.RT.Value, unit: driftFeature.PeakFeature.ChromXsTop.RT.Unit);
            driftFeature.PeakFeature.ChromXsRight.RT = new RetentionTime(rtPeakFeature.PeakFeature.ChromXsTop.RT.Value + accumulatedRtRange * 0.5, unit: driftFeature.PeakFeature.ChromXsRight.RT.Unit);
            var ms2Tol = MolecularFormulaUtility.FixMassTolerance(_parameter.CentroidMs2Tolerance, rtPeakFeature.PeakFeature.Mass);
            var spectra = matchAifDrift
                ? rawSpectra.GetPeakMs2SpectraForDriftPeak(rtPeakFeature, driftFeature, ms2Tol)
                : rawSpectra.GetPeakMs2Spectra(rtPeakFeature, ms2Tol, rawSpectra.AcquisitionType, driftFeature.ChromXs.Drift);
            driftFeature.SetMs2SpectrumId(spectra);
            return driftFeature;
        }
        #endregion

        #region peak detection utilities
        public List<ChromatogramPeakFeature> GetChromatogramPeakFeatures(Chromatogram chromatogram) {
            using var smoothed = chromatogram.ChromatogramSmoothing(_parameter.SmoothingMethod, _parameter.SmoothingLevel);
            var smoothedPeaklist = smoothed.AsPeakArray();
            //var detectedPeaks = PeakDetection.GetDetectedPeakInformationCollectionFromDifferentialBasedPeakDetectionAlgorithm(analysisParametersBean.MinimumDatapoints, analysisParametersBean.MinimumAmplitude, analysisParametersBean.AmplitudeNoiseFactor, analysisParametersBean.SlopeNoiseFactor, analysisParametersBean.PeaktopNoiseFactor, smoothedPeaklist);
            var minDatapoints = _parameter.MinimumDatapoints;
            var minAmps = _parameter.MinimumAmplitude;
            var detectedPeaks = PeakDetection.PeakDetectionVS1(smoothedPeaklist, minDatapoints, minAmps);
            if (detectedPeaks == null || detectedPeaks.Count == 0) return null;

            var chromPeakFeatures = new List<ChromatogramPeakFeature>();

            var peaks = chromatogram.AsPeakArray();
            foreach (var result in detectedPeaks) {
                if (result.IntensityAtPeakTop <= 0) continue;
                var mass = peaks[result.ScanNumAtPeakTop].Mass;

                //option
                //this method is currently used in LC/MS project.
                //Users can prepare their-own 'exclusion mass' list to exclude unwanted peak features
                var excludeChecker = false;
                foreach (var pair in _parameter.ExcludedMassList.OrEmptyIfNull()) {
                    if (Math.Abs(pair.Mass - mass) < pair.MassTolerance) {
                        excludeChecker = true;
                        break;
                    }
                }
                if (excludeChecker) continue;
                var chromPeakFeature = ChromatogramPeakFeature.FromPeakDetectionResult(result, chromatogram, mass);
                chromPeakFeature.IonMode = _parameter.IonMode;
                chromPeakFeatures.Add(chromPeakFeature);
            }
            return chromPeakFeatures;
        }

        public List<ChromatogramPeakFeature> GetChromatogramPeakFeatures(ExtractedIonChromatogram chromatogram, PeakDetection detector) {
            using ExtractedIonChromatogram smoothedChromatogram = chromatogram.ChromatogramSmoothing(_parameter.SmoothingMethod, _parameter.SmoothingLevel);
            var detectedPeaks = detector.PeakDetectionVS1(smoothedChromatogram);
            if (detectedPeaks == null || detectedPeaks.Count == 0) return null;

            var chromPeakFeatures = new List<ChromatogramPeakFeature>();

            foreach (var result in detectedPeaks) {
                if (result.IntensityAtPeakTop <= 0) continue;
                var mass = smoothedChromatogram.Mz(result.ScanNumAtPeakTop);

                //option
                //this method is currently used in LC/MS project.
                //Users can prepare their-own 'exclusion mass' list to exclude unwanted peak features
                var excludeChecker = false;
                foreach (var pair in _parameter.ExcludedMassList.OrEmptyIfNull()) {
                    if (Math.Abs(pair.Mass - mass) < pair.MassTolerance) {
                        excludeChecker = true;
                        break;
                    }
                }
                if (excludeChecker) continue;
                var chromPeakFeature = ChromatogramPeakFeature.FromPeakDetectionResult(result, chromatogram, mass, _parameter.IonMode);
                chromPeakFeatures.Add(chromPeakFeature);
            }
            return chromPeakFeatures;
        }

        /// <summary>
        /// peak list should contain the original raw spectrum ID
        /// </summary>
        /// <param name="chromPeakFeatures"></param>
        /// <param name="accSpecList"></param>
        /// <param name="peaklist"></param>
        public void SetRawDataAccessID2ChromatogramPeakFeaturesFor4DChromData(List<ChromatogramPeakFeature> chromPeakFeatures, IReadOnlyList<RawSpectrum> accSpecList, IReadOnlyList<IChromatogramPeak> peaklist) {
            foreach (var feature in chromPeakFeatures) {
                SetRawDataAccessID2ChromatogramPeakFeatureFor4DChromData(feature, accSpecList, peaklist);
            }
        }

        public void SetRawDataAccessID2ChromatogramPeakFeaturesFor4DChromData(List<ChromatogramPeakFeature> chromPeakFeatures, IDataProvider provider) {
            foreach (var feature in chromPeakFeatures) {
                SetRawDataAccessID2ChromatogramPeakFeatureFor4DChromData(feature, provider);
            }
        }

        private void SetRawDataAccessID2ChromatogramPeakFeatureFor4DChromData(ChromatogramPeakFeature feature, IReadOnlyList<RawSpectrum> accSpecList, IReadOnlyList<IChromatogramPeak> peaklist) {

            var chromLeftID = feature.PeakFeature.ChromScanIdLeft;
            var chromTopID = feature.PeakFeature.ChromScanIdTop;
            var chromRightID = feature.PeakFeature.ChromScanIdRight;

            feature.MS1AccumulatedMs1RawSpectrumIdLeft = peaklist[chromLeftID].ID;
            feature.MS1AccumulatedMs1RawSpectrumIdTop = peaklist[chromTopID].ID;
            feature.MS1AccumulatedMs1RawSpectrumIdRight = peaklist[chromRightID].ID;

            feature.MS1RawSpectrumIdLeft = accSpecList[peaklist[chromLeftID].ID].OriginalIndex;
            feature.MS1RawSpectrumIdTop = accSpecList[peaklist[chromTopID].ID].OriginalIndex;
            feature.MS1RawSpectrumIdRight = accSpecList[peaklist[chromRightID].ID].OriginalIndex;

            feature.MS2RawSpectrumID = -1; // at this moment, zero must be inserted for deconvolution process
        }

        private void SetRawDataAccessID2ChromatogramPeakFeatureFor4DChromData(ChromatogramPeakFeature feature, IDataProvider provider) {

            var chromLeftID = feature.PeakFeature.ChromScanIdLeft;
            var chromTopID = feature.PeakFeature.ChromScanIdTop;
            var chromRightID = feature.PeakFeature.ChromScanIdRight;

            feature.MS1AccumulatedMs1RawSpectrumIdLeft = provider.LoadMs1SpectrumFromIndex(chromLeftID).Index;
            feature.MS1AccumulatedMs1RawSpectrumIdTop = provider.LoadMs1SpectrumFromIndex(chromTopID).Index;
            feature.MS1AccumulatedMs1RawSpectrumIdRight = provider.LoadMs1SpectrumFromIndex(chromRightID).Index;

            feature.MS1RawSpectrumIdLeft = provider.LoadMs1SpectrumFromIndex(chromLeftID).OriginalIndex;
            feature.MS1RawSpectrumIdTop = provider.LoadMs1SpectrumFromIndex(chromTopID).OriginalIndex;
            feature.MS1RawSpectrumIdRight = provider.LoadMs1SpectrumFromIndex(chromRightID).OriginalIndex;

            feature.MS2RawSpectrumID = -1; // at this moment, zero must be inserted for deconvolution process
        }

        /// <summary>
        /// peak list should contain the original raw spectrum ID
        /// </summary>
        /// <param name="chromPeakFeatures"></param>
        /// <param name="spectrumList"></param>
        /// <param name="peaklist"></param>
        /// <param name="param"></param>
        public void SetRawDataAccessID2ChromatogramPeakFeatures(List<ChromatogramPeakFeature> chromPeakFeatures, IDataProvider provider, IReadOnlyList<IChromatogramPeak> peaklist, AcquisitionType type) {
            foreach (var feature in chromPeakFeatures) {
                SetRawDataAccessID2ChromatogramPeakFeature(feature, provider, peaklist, type);
            }
        }

        public void SetRawDataAccessID2ChromatogramPeakFeatures(List<ChromatogramPeakFeature> chromPeakFeatures, IDataProvider provider, IReadOnlyList<double[]> peaklist, AcquisitionType type) {
            foreach (var feature in chromPeakFeatures) {
                SetRawDataAccessID2ChromatogramPeakFeature(feature, provider, peaklist, type);
            }
        }

        public void SetRawDataAccessID2ChromatogramPeakFeatures(List<ChromatogramPeakFeature> chromPeakFeatures, IDataProvider provider, AcquisitionType type) {
            foreach (var feature in chromPeakFeatures) {
                SetRawDataAccessID2ChromatogramPeakFeature(feature, provider, type);
            }
        }

        public void SetRawDataAccessID2ChromatogramPeakFeature(ChromatogramPeakFeature feature, IDataProvider provider, IReadOnlyList<IChromatogramPeak> peaklist, AcquisitionType type) {
            var chromLeftID = feature.PeakFeature.ChromScanIdLeft;
            var chromTopID = feature.PeakFeature.ChromScanIdTop;
            var chromRightID = feature.PeakFeature.ChromScanIdRight;

            feature.MS1RawSpectrumIdLeft = peaklist[chromLeftID].ID;
            feature.MS1RawSpectrumIdTop = peaklist[chromTopID].ID;
            feature.MS1RawSpectrumIdRight = peaklist[chromRightID].ID;

            SetMS2RawSpectrumIDs2ChromatogramPeakFeature(feature, provider, peaklist[chromLeftID].ID, peaklist[chromTopID].ID, peaklist[chromRightID].ID, type);
        }

        public void SetRawDataAccessID2ChromatogramPeakFeature(ChromatogramPeakFeature feature, IDataProvider provider, IReadOnlyList<double[]> peaklist, AcquisitionType type) {
            var chromLeftID = feature.PeakFeature.ChromScanIdLeft;
            var chromTopID = feature.PeakFeature.ChromScanIdTop;
            var chromRightID = feature.PeakFeature.ChromScanIdRight;

            feature.MS1RawSpectrumIdLeft = (int)peaklist[chromLeftID][0];
            feature.MS1RawSpectrumIdTop = (int)peaklist[chromTopID][0];
            feature.MS1RawSpectrumIdRight = (int)peaklist[chromRightID][0];

            SetMS2RawSpectrumIDs2ChromatogramPeakFeature(feature, provider, feature.MS1RawSpectrumIdLeft, feature.MS1RawSpectrumIdTop, feature.MS1RawSpectrumIdRight, type);
        }

        public void SetRawDataAccessID2ChromatogramPeakFeature(ChromatogramPeakFeature feature, IDataProvider provider, AcquisitionType type) {
            var chromLeftID = feature.PeakFeature.ChromScanIdLeft;
            var chromTopID = feature.PeakFeature.ChromScanIdTop;
            var chromRightID = feature.PeakFeature.ChromScanIdRight;

            feature.MS1RawSpectrumIdLeft = provider.LoadMs1SpectrumFromIndex(chromLeftID).Index;
            feature.MS1RawSpectrumIdTop = provider.LoadMs1SpectrumFromIndex(chromTopID).Index;
            feature.MS1RawSpectrumIdRight = provider.LoadMs1SpectrumFromIndex(chromRightID).Index;

            SetMS2RawSpectrumIDs2ChromatogramPeakFeature(feature, provider, feature.MS1RawSpectrumIdLeft, feature.MS1RawSpectrumIdTop, feature.MS1RawSpectrumIdRight, type);
        }

        /// <summary>
        /// Links the product-ion scans of the peak to <paramref name="feature"/>: every scan that fits is kept in
        /// <see cref="ChromatogramPeakFeature.MS2RawSpectrumID2CE"/>, and one is the representative,
        /// <see cref="ChromatogramPeakFeature.MS2RawSpectrumID"/>.
        /// </summary>
        /// <remarks>
        /// The representative is the scan nearest the peak top. In DDA a scan whose isolation window holds the peak's m/z
        /// comes before one that was isolated on an isotope of it only (see <see cref="IsIsolated"/>), which represents the
        /// peak when there is no other. The peak detection calls this twice, the second time with the final range of the
        /// peak. A scan linked before that holds the ion stays the representative when the final range has only scans that
        /// leave it out.
        /// </remarks>
        public void SetMS2RawSpectrumIDs2ChromatogramPeakFeature(ChromatogramPeakFeature feature, IDataProvider provider, int scanBegin, int scanTop, int scanEnd, AcquisitionType type) {

            var mass = feature.PeakFeature.Mass;
            var minDiff = int.MaxValue;
            var msSpectrumList = provider.LoadMsSpectrums();
            var ms2SpectrumList = provider.LoadMsNSpectrums(level:2);
            var ce2MinDiff = new Dictionary<double, double>(); // ce to diff

            var scanPolarity = _parameter.IonMode == IonMode.Positive ? ScanPolarity.Positive : ScanPolarity.Negative;
            if (scanBegin < 0) scanBegin = 0;
            var ms2Tol = _parameter.CentroidMs2Tolerance;
            var ppm = Math.Abs(MolecularFormulaUtility.PpmCalculator(500.00, 500.00 + ms2Tol));
            #region // practical parameter changes
            if (mass > 500) {
                ms2Tol = (float)MolecularFormulaUtility.ConvertPpmToMassAccuracy(mass, ppm);
            }
            #endregion

            var linkedBefore = type == AcquisitionType.DDA ? provider.LoadMsSpectrumFromIndex(feature.MS2RawSpectrumID)?.Precursor : null;
            var isRepresentativeIsolated = linkedBefore != null && IsIsolated(mass, linkedBefore, ms2Tol);

            var ms1Begin = SearchCollection.LowerBound(ms2SpectrumList, provider.LoadMsSpectrumFromIndex(scanBegin), (a, b) => a.Index.CompareTo(b.Index));
            var ms1End = SearchCollection.UpperBound(ms2SpectrumList, provider.LoadMsSpectrumFromIndex(scanEnd), (a, b) => a.Index.CompareTo(b.Index));
            var ms1TopIndex = provider.LoadMsSpectrumFromIndex(scanTop).Index;
            for (int i = ms1Begin; i < ms1End; i++) {
                var spec = ms2SpectrumList[i];
                if (spec.MsLevel <= 1) continue;
                // for tsugawa own research
                // if (spec.ExperimentID != 3) continue;

                if (spec.MsLevel == 2 && spec.Precursor != null && scanPolarity == spec.ScanPolarity) {
                    if (IsInMassWindow(mass, spec, ms2Tol, type) && spec.Spectrum.Length > 0) {
                        var ce = spec.CollisionEnergy;

                        if (type == AcquisitionType.AIF) {
                            var ceRounded = Math.Round(ce, 2); // must be rounded by 2 decimal points
                            if (!ce2MinDiff.ContainsKey(ceRounded) || ce2MinDiff[ceRounded] > Math.Abs(spec.Index - ms1TopIndex)) {
                                ce2MinDiff[ceRounded] = Math.Abs(spec.Index - ms1TopIndex);
                                feature.MS2RawSpectrumID2CE[spec.Index] = ce;
                            }
                        }
                        else {
                            feature.MS2RawSpectrumID2CE[spec.Index] = ce;
                        }

                        var diff = Math.Abs(spec.Index - ms1TopIndex);
                        var isIsolated = type != AcquisitionType.DDA || IsIsolated(mass, spec.Precursor, ms2Tol);
                        if (isIsolated == isRepresentativeIsolated ? diff < minDiff : isIsolated) {
                            minDiff = diff;
                            isRepresentativeIsolated = isIsolated;
                            feature.MS2RawSpectrumID = spec.Index;
                        }
                    }
                }
            }
        }

        public List<ChromatogramPeakFeature> GetBackgroundSubtractedPeaks(List<ChromatogramPeakFeature> chromPeakFeatures, IReadOnlyList<IChromatogramPeak> peaklist) {
            var counterThreshold = 15;
            var sPeakAreaList = new List<ChromatogramPeakFeature>();

            foreach (var feature in chromPeakFeatures) {
                var peakTop = feature.PeakFeature.ChromScanIdTop;
                var peakLeft = feature.PeakFeature.ChromScanIdLeft;
                var peakRight = feature.PeakFeature.ChromScanIdRight;

                if (peakTop - 1 < 0 || peakTop + 1 > peaklist.Count - 1) continue;
                if (peaklist[peakTop - 1].Intensity <= 0 || peaklist[peakTop + 1].Intensity <= 0) continue;

                var trackingNumber = 10 * (peakRight - peakLeft); if (trackingNumber > 50) trackingNumber = 50;

                var ampDiff = Math.Max(feature.PeakFeature.PeakHeightTop - feature.PeakFeature.PeakHeightLeft, feature.PeakFeature.PeakHeightTop - feature.PeakFeature.PeakHeightRight);
                var counter = 0;

                double spikeMax = -1, spikeMin = -1;
                for (int i = peakLeft - trackingNumber; i <= peakLeft; i++) {
                    if (i - 1 < 0) continue;

                    if (peaklist[i - 1].Intensity < peaklist[i].Intensity && peaklist[i].Intensity > peaklist[i + 1].Intensity)
                        spikeMax = peaklist[i].Intensity;
                    else if (peaklist[i - 1].Intensity > peaklist[i].Intensity && peaklist[i].Intensity < peaklist[i + 1].Intensity)
                        spikeMin = peaklist[i].Intensity;

                    if (spikeMax != -1 && spikeMin != -1) {
                        var noise = 0.5 * Math.Abs(spikeMax - spikeMin);
                        if (noise * 3 > ampDiff) counter++;
                        spikeMax = -1; spikeMin = -1;
                    }
                }

                for (int i = peakRight; i <= peakRight + trackingNumber; i++) {
                    if (i + 1 > peaklist.Count - 1) break;

                    if (peaklist[i - 1].Intensity < peaklist[i].Intensity && peaklist[i].Intensity > peaklist[i + 1].Intensity)
                        spikeMax = peaklist[i].Intensity;
                    else if (peaklist[i - 1].Intensity > peaklist[i].Intensity && peaklist[i].Intensity < peaklist[i + 1].Intensity)
                        spikeMin = peaklist[i].Intensity;

                    if (spikeMax != -1 && spikeMin != -1) {
                        var noise = 0.5 * Math.Abs(spikeMax - spikeMin);
                        if (noise * 3 > ampDiff) counter++;
                        spikeMax = -1; spikeMin = -1;
                    }
                }

                if (counter < counterThreshold) sPeakAreaList.Add(feature);
            }
            return sPeakAreaList;
        }

        public List<ChromatogramPeakFeature> GetBackgroundSubtractedPeaks(List<ChromatogramPeakFeature> chromPeakFeatures, IReadOnlyList<double[]> peaklist) {
            var counterThreshold = 15;
            var sPeakAreaList = new List<ChromatogramPeakFeature>();

            foreach (var feature in chromPeakFeatures) {
                var peakTop = feature.PeakFeature.ChromScanIdTop;
                var peakLeft = feature.PeakFeature.ChromScanIdLeft;
                var peakRight = feature.PeakFeature.ChromScanIdRight;

                if (peakTop - 1 < 0 || peakTop + 1 > peaklist.Count - 1) continue;
                if (peaklist[peakTop - 1][3] <= 0 || peaklist[peakTop + 1][3] <= 0) continue;

                var trackingNumber = 10 * (peakRight - peakLeft); if (trackingNumber > 50) trackingNumber = 50;

                var ampDiff = Math.Max(feature.PeakFeature.PeakHeightTop - feature.PeakFeature.PeakHeightLeft, feature.PeakFeature.PeakHeightTop - feature.PeakFeature.PeakHeightRight);
                var counter = 0;

                double spikeMax = -1, spikeMin = -1;
                for (int i = peakLeft - trackingNumber; i <= peakLeft; i++) {
                    if (i - 1 < 0) continue;

                    if (peaklist[i - 1][3] < peaklist[i][3] && peaklist[i][3] > peaklist[i + 1][3])
                        spikeMax = peaklist[i][3];
                    else if (peaklist[i - 1][3] > peaklist[i][3] && peaklist[i][3] < peaklist[i + 1][3])
                        spikeMin = peaklist[i][3];

                    if (spikeMax != -1 && spikeMin != -1) {
                        var noise = 0.5 * Math.Abs(spikeMax - spikeMin);
                        if (noise * 3 > ampDiff) counter++;
                        spikeMax = -1; spikeMin = -1;
                    }
                }

                for (int i = peakRight; i <= peakRight + trackingNumber; i++) {
                    if (i + 1 > peaklist.Count - 1) break;

                    if (peaklist[i - 1][3] < peaklist[i][3] && peaklist[i][3] > peaklist[i + 1][3])
                        spikeMax = peaklist[i][3];
                    else if (peaklist[i - 1][3] > peaklist[i][3] && peaklist[i][3] < peaklist[i + 1][3])
                        spikeMin = peaklist[i][3];

                    if (spikeMax != -1 && spikeMin != -1) {
                        var noise = 0.5 * Math.Abs(spikeMax - spikeMin);
                        if (noise * 3 > ampDiff) counter++;
                        spikeMax = -1; spikeMin = -1;
                    }
                }

                if (counter < counterThreshold) sPeakAreaList.Add(feature);
            }
            return sPeakAreaList;
        }

        public List<ChromatogramPeakFeature> GetBackgroundSubtractedPeaks(List<ChromatogramPeakFeature> chromPeakFeatures, Chromatogram chromatogram) {
            var counterThreshold = 15;
            var sPeakAreaList = new List<ChromatogramPeakFeature>();

            foreach (var feature in chromPeakFeatures) {
                var peakTop = feature.PeakFeature.ChromScanIdTop;
                var peakLeft = feature.PeakFeature.ChromScanIdLeft;
                var peakRight = feature.PeakFeature.ChromScanIdRight;

                if (!chromatogram.IsValidPeakTop(peakTop)) continue;

                var trackingNumber = 10 * (peakRight - peakLeft); if (trackingNumber > 50) trackingNumber = 50;
                var ampDiff = Math.Max(feature.PeakFeature.PeakHeightTop - feature.PeakFeature.PeakHeightLeft, feature.PeakFeature.PeakHeightTop - feature.PeakFeature.PeakHeightRight);
                var counter = 0;
                counter += chromatogram.CountSpikes(peakLeft - trackingNumber, peakLeft, ampDiff / 3d);
                counter += chromatogram.CountSpikes(peakRight, peakRight + trackingNumber, ampDiff / 3d);

                if (counter < counterThreshold) sPeakAreaList.Add(feature);
            }
            return sPeakAreaList;
        }

        public List<ChromatogramPeakFeature> GetFurtherCleanupedChromPeakFeatures(List<ChromatogramPeakFeature> cmbinedFeatures, CancellationToken token = default) {
            if (cmbinedFeatures.IsEmptyOrNull()) return cmbinedFeatures;
            var curatedSpots = new List<ChromatogramPeakFeature>();
            var massTolerance = _parameter.CentroidMs1Tolerance * 0.5;
            var rtTolerance = 0.03;
            var excludeList = new List<int>();
            for (int i = 0; i < cmbinedFeatures.Count; i++) {
                token.ThrowIfCancellationRequested();
                var targetSpot = cmbinedFeatures[i];
                for (int j = i + 1; j < cmbinedFeatures.Count; j++) {
                    var searchedSpot = cmbinedFeatures[j];
                    if ((searchedSpot.PeakFeature.Mass - targetSpot.PeakFeature.Mass) > massTolerance) break;
                    if (Math.Abs(targetSpot.PeakFeature.ChromXsTop.Value - searchedSpot.PeakFeature.ChromXsTop.Value) < rtTolerance) {
                        if ((targetSpot.PeakFeature.PeakHeightTop - searchedSpot.PeakFeature.PeakHeightTop) > 0) {
                            if (!excludeList.Contains(j))
                                excludeList.Add(j);
                        }
                        else {
                            if (!excludeList.Contains(i))
                                excludeList.Add(i);
                        }
                    }
                }
            }

            for (int i = 0; i < cmbinedFeatures.Count; i++) {
                if (excludeList.Contains(i)) continue;
                curatedSpots.Add(cmbinedFeatures[i]);
            }
            return curatedSpots;
        }

        public List<ChromatogramPeakFeature> RemovePeakAreaBeanRedundancy(List<List<ChromatogramPeakFeature>> chromPeakFeaturesList, List<ChromatogramPeakFeature> chromPeakFeatures, float massStep) {
            if (chromPeakFeaturesList == null || chromPeakFeaturesList.Count == 0) return chromPeakFeatures;

            var parentPeakAreaBeanList = chromPeakFeaturesList[chromPeakFeaturesList.Count - 1];

            for (int i = 0; i < chromPeakFeatures.Count; i++) {
                //if (Math.Abs(chromPeakFeatures[i].Mass - 443.99816) < 0.01 && Math.Abs(chromPeakFeatures[i].ChromXs.RT.Value - 100.021) < 0.05) {
                //    Console.WriteLine();
                //}
                for (int j = 0; j < parentPeakAreaBeanList.Count; j++) {
                    if (Math.Abs(parentPeakAreaBeanList[j].PeakFeature.Mass - chromPeakFeatures[i].PeakFeature.Mass) <=
                        massStep * 0.5) {

                        var isOverlaped = isOverlapedChecker(parentPeakAreaBeanList[j], chromPeakFeatures[i]);
                        if (!isOverlaped) continue;
                        var hwhm = ((parentPeakAreaBeanList[j].PeakFeature.ChromXsRight.Value - parentPeakAreaBeanList[j].PeakFeature.ChromXsLeft.Value) +
                            (chromPeakFeatures[i].PeakFeature.ChromXsRight.Value - chromPeakFeatures[i].PeakFeature.ChromXsLeft.Value)) * 0.25;

                        var tolerance = Math.Min(hwhm, 0.03);
                        if (Math.Abs(parentPeakAreaBeanList[j].ChromXs.Value - chromPeakFeatures[i].ChromXs.Value) <= tolerance) {
                            if (chromPeakFeatures[i].PeakFeature.PeakHeightTop > parentPeakAreaBeanList[j].PeakFeature.PeakHeightTop) {
                                parentPeakAreaBeanList.RemoveAt(j);
                                j--;
                                continue;
                            }
                            else {
                                chromPeakFeatures.RemoveAt(i);
                                i--;
                                break;
                            }
                        }
                    }
                }
                if (parentPeakAreaBeanList == null || parentPeakAreaBeanList.Count == 0) return chromPeakFeatures;
                if (chromPeakFeatures == null || chromPeakFeatures.Count == 0) return null;
            }
            return chromPeakFeatures;
        }

        private bool isOverlapedChecker(ChromatogramPeakFeature peak1, ChromatogramPeakFeature peak2) {
            if (peak1.ChromXs.Value > peak2.ChromXs.Value) {
                if (peak1.PeakFeature.ChromXsLeft.Value < peak2.ChromXs.Value) return true;
            }
            else {
                if (peak2.PeakFeature.ChromXsLeft.Value < peak1.ChromXs.Value) return true;
            }
            return false;
        }

        public List<ChromatogramPeakFeature> GetCombinedChromPeakFeatures(List<List<ChromatogramPeakFeature>> chromPeakFeaturesList) {
            var combinedFeatures = new List<ChromatogramPeakFeature>();

            for (int i = 0; i < chromPeakFeaturesList.Count; i++) {
                if (chromPeakFeaturesList[i].Count == 0) continue;
                for (int j = 0; j < chromPeakFeaturesList[i].Count; j++)
                    combinedFeatures.Add(chromPeakFeaturesList[i][j]);
            }

            return combinedFeatures;
        }

        public List<ChromatogramPeakFeature> GetRecalculatedChromPeakFeaturesByMs1MsTolerance(List<ChromatogramPeakFeature> chromPeakFeatures, IDataProvider provider, AcquisitionType type, CancellationToken token = default) {
            // var spectrumList = param.MachineCategory == MachineCategory.LCIMMS ? rawObj.AccumulatedSpectrumList : rawObj.SpectrumList;
            var recalculatedPeakspots = new List<ChromatogramPeakFeature>();
            var minimumDatapoints = Math.Max(1, (int)Math.Ceiling(_parameter.MinimumDatapoints));
            var minDatapoint = Math.Max(3, (int)Math.Ceiling((minimumDatapoints - 1) * 0.5));
            // var counter = 0;
            var rawSpectra = new RawSpectra(provider.LoadMs1Spectrums(), _parameter.IonMode, type);
            foreach ((ChromatogramPeakFeature peakFeature, IChromatogramPeakFeature peak) in chromPeakFeatures.ZipInternal(chromPeakFeatures)) {
                token.ThrowIfCancellationRequested();
                //get EIC chromatogram
                var peakWidth = peak.PeakWidth();
                var peakWidthMargin = peakWidth * .5;
                var chromatogramRange = new ChromatogramRange(peak.ChromXsLeft.Value - peakWidthMargin, peak.ChromXsRight.Value + peakWidthMargin, peak.ChromXsTop.Type, peak.ChromXsTop.Unit);
                var chromatogram = rawSpectra.GetMS1ExtractedChromatogram(new MzRange(peak.Mass, _parameter.CentroidMs1Tolerance), chromatogramRange);

                var sPeaklist = ((Chromatogram)chromatogram.ChromatogramSmoothing(_parameter.SmoothingMethod, _parameter.SmoothingLevel)).AsPeakArray();
                // The search below needs at least two points to pick a top, and a peak
                // narrower than minimumDatapoints is dropped later anyway.
                if (sPeaklist.Count < Math.Max(2, minimumDatapoints)) continue;
                var maxID = -1;
                var maxInt = double.MinValue;
                var minRtId = -1;
                var minRtValue = double.MaxValue;
                var peakAreaAboveZero = 0.0;
                var peakAreaAboveBaseline = 0.0;
                for (int i = 0; i < sPeaklist.Count - 1; i++) {
                    if (Math.Abs(sPeaklist[i].ChromXs.Value - peak.ChromXsTop.Value) < minRtValue) {
                        minRtValue = Math.Abs(sPeaklist[i].ChromXs.Value - peak.ChromXsTop.Value);
                        minRtId = i;
                    }
                }

                //finding local maximum within -2 ~ +2
                for (int i = minRtId - 2; i <= minRtId + 2; i++) {
                    if (i - 1 < 0) continue;
                    if (i > sPeaklist.Count - 2) break;
                    if (sPeaklist[i].Intensity > maxInt &&
                        sPeaklist[i - 1].Intensity <= sPeaklist[i].Intensity &&
                        sPeaklist[i].Intensity >= sPeaklist[i + 1].Intensity) {
                        maxInt = sPeaklist[i].Intensity;
                        maxID = i;
                    }
                }

                //for (int i = minRtId - 2; i <= minRtId + 2; i++) {
                //    if (i < 0) continue;
                //    if (i > sPeaklist.Count - 1) break;
                //    if (sPeaklist[i].Intensity > maxInt) {
                //        maxInt = sPeaklist[i].Intensity;
                //        maxID = i;
                //    }
                //}

                if (maxID == -1) {
                    maxInt = sPeaklist[minRtId].Intensity;
                    maxID = minRtId;
                }

                //finding left edge;
                //seeking left edge
                var minLeftInt = sPeaklist[maxID].Intensity;
                var minLeftId = -1;
                for (int i = maxID - minDatapoint; i >= 0; i--) {

                    if (i < maxID && minLeftInt < sPeaklist[i].Intensity) {
                        break;
                    }
                    if (sPeaklist[maxID].ChromXs.Value - peakWidth > sPeaklist[i].ChromXs.Value) break;

                    if (minLeftInt >= sPeaklist[i].Intensity) {
                        minLeftInt = sPeaklist[i].Intensity;
                        minLeftId = i;
                    }
                }
                if (minLeftId == -1) {

                    var minOriginalLeftRtDiff = double.MaxValue;
                    var minOriginalLeftID = maxID - minDatapoint;
                    if (minOriginalLeftID < 0) minOriginalLeftID = 0;
                    for (int i = maxID; i >= 0; i--) {
                        var diff = Math.Abs(sPeaklist[i].ChromXs.Value - peak.ChromXsLeft.Value);
                        if (diff < minOriginalLeftRtDiff) {
                            minOriginalLeftRtDiff = diff;
                            minOriginalLeftID = i;
                        }
                    }

                    minLeftId = minOriginalLeftID;
                }

                //finding right edge;
                var minRightInt = sPeaklist[maxID].Intensity;
                var minRightId = -1;
                for (int i = maxID + minDatapoint; i < sPeaklist.Count - 1; i++) {

                    if (i > maxID && minRightInt < sPeaklist[i].Intensity) {
                        break;
                    }
                    if (sPeaklist[maxID].ChromXs.Value + peakWidth < sPeaklist[i].ChromXs.Value) break;
                    if (minRightInt >= sPeaklist[i].Intensity) {
                        minRightInt = sPeaklist[i].Intensity;
                        minRightId = i;
                    }
                }
                if (minRightId == -1) {

                    var minOriginalRightRtDiff = double.MaxValue;
                    var minOriginalRightID = maxID + minDatapoint;
                    if (minOriginalRightID > sPeaklist.Count - 1) minOriginalRightID = sPeaklist.Count - 1;
                    for (int i = maxID; i < sPeaklist.Count; i++) {
                        var diff = Math.Abs(sPeaklist[i].ChromXs.Value - peak.ChromXsRight.Value);
                        if (diff < minOriginalRightRtDiff) {
                            minOriginalRightRtDiff = diff;
                            minOriginalRightID = i;
                        }
                    }

                    minRightId = minOriginalRightID;
                }

                if (Math.Max(sPeaklist[minLeftId].Intensity, sPeaklist[minRightId].Intensity) >= sPeaklist[maxID].Intensity) continue;
                if (sPeaklist[maxID].Intensity - Math.Min(sPeaklist[minLeftId].Intensity, sPeaklist[minRightId].Intensity) < _parameter.MinimumAmplitude) continue;
                if (minRightId - minLeftId + 1 < minimumDatapoints) continue;

                //calculating peak area and finding real max ID
                var realMaxInt = double.MinValue;
                var realMaxID = maxID;
                for (int i = minLeftId; i <= minRightId - 1; i++) {
                    if (realMaxInt < sPeaklist[i].Intensity) {
                        realMaxInt = sPeaklist[i].Intensity;
                        realMaxID = i;
                    }

                    peakAreaAboveZero += (sPeaklist[i].Intensity + sPeaklist[i + 1].Intensity) * (sPeaklist[i + 1].ChromXs.Value - sPeaklist[i].ChromXs.Value) * 0.5;
                }


                maxID = realMaxID;

                peakAreaAboveBaseline = peakAreaAboveZero - (sPeaklist[minLeftId].Intensity + sPeaklist[minRightId].Intensity) *
                    (sPeaklist[minRightId].ChromXs.Value - sPeaklist[minLeftId].ChromXs.Value) / 2;

                if (sPeaklist[maxID].ChromXs.MainType == ChromXType.RT) {
                    peakAreaAboveBaseline *= 60.0;
                    peakAreaAboveZero *= 60.0;
                }
                peak.PeakAreaAboveBaseline = peakAreaAboveBaseline;
                peak.PeakAreaAboveZero = peakAreaAboveZero;

                peak.ChromXsTop = sPeaklist[maxID].ChromXs;
                peak.ChromXsLeft = sPeaklist[minLeftId].ChromXs;
                peak.ChromXsRight = sPeaklist[minRightId].ChromXs;

                peak.PeakHeightTop = sPeaklist[maxID].Intensity;
                peak.PeakHeightLeft = sPeaklist[minLeftId].Intensity;
                peak.PeakHeightRight = sPeaklist[minRightId].Intensity;

                peak.ChromScanIdTop = sPeaklist[maxID].ID;
                peak.ChromScanIdLeft = sPeaklist[minLeftId].ID;
                peak.ChromScanIdRight = sPeaklist[minRightId].ID;

                var peakHeightFromBaseline = Math.Max(sPeaklist[maxID].Intensity - sPeaklist[minLeftId].Intensity, sPeaklist[maxID].Intensity - sPeaklist[minRightId].Intensity);
                peakFeature.PeakShape.SignalToNoise = (float)(peakHeightFromBaseline / peakFeature.PeakShape.EstimatedNoise);

                var peaks = chromatogram.AsPeakArray();
                if (peakFeature.DriftChromFeatures == null) { // meaning not ion mobility data
                    SetMS2RawSpectrumIDs2ChromatogramPeakFeature(peakFeature, provider, peaks[minLeftId].Id, peaks[maxID].Id, peaks[minRightId].Id, type);
                }

                peakFeature.MS1RawSpectrumIdLeft = peaks[minLeftId].Id;
                peakFeature.MS1RawSpectrumIdTop = peaks[maxID].Id;
                peakFeature.MS1RawSpectrumIdRight = peaks[minRightId].Id;

                recalculatedPeakspots.Add(peakFeature);
            }
            return recalculatedPeakspots;
        }

        public List<ChromatogramPeakFeature> GetOtherChromPeakFeatureProperties(List<ChromatogramPeakFeature> chromPeakFeatures) {
            chromPeakFeatures = chromPeakFeatures.OrderBy(n => n.ChromXs.Value).ThenBy(n => n.PeakFeature.Mass).ToList();

            var masterPeakID = 0; // used for LC-IM-MS/MS project
            for (int i = 0; i < chromPeakFeatures.Count; i++) {
                var peakSpot = chromPeakFeatures[i];
                peakSpot.PeakID = i;
                peakSpot.MasterPeakID = masterPeakID;
                masterPeakID++;

                if (peakSpot.DriftChromFeatures != null && peakSpot.DriftChromFeatures.Count > 0) {
                    foreach (var driftSpot in peakSpot.DriftChromFeatures) {
                        driftSpot.ParentPeakID = i;
                        driftSpot.MasterPeakID = masterPeakID;
                        masterPeakID++;
                    }
                }
            }

            chromPeakFeatures = chromPeakFeatures.OrderBy(n => n.PeakFeature.PeakHeightTop).ToList();

            if (chromPeakFeatures.Count - 1 > 0) {
                for (int i = 0; i < chromPeakFeatures.Count; i++) {
                    chromPeakFeatures[i].PeakShape.AmplitudeScoreValue = (float)((double)i / (double)(chromPeakFeatures.Count - 1));
                    chromPeakFeatures[i].PeakShape.AmplitudeOrderValue = i;
                }
            }

            return chromPeakFeatures.OrderBy(n => n.MasterPeakID).ToList();
        }
        #endregion

        /// <summary>
        /// Whether the ion of m/z <paramref name="mass"/> itself was isolated for a DDA scan that names it as its selected ion.
        /// </summary>
        /// <remarks>
        /// The selected ion of an mzML scan can be the monoisotopic m/z the instrument worked out, while it isolated M+1 or
        /// M+2. When the isolation window leaves the monoisotopic ion out, the fragments carry the heavy atoms and are
        /// shifted or doubled. The readers of the vendor formats give the isolation target as the selected ion, so there the
        /// answer is always yes, and it is yes when the target is not recorded. An ion at the very edge of the window counts
        /// as left out: a window of +/- 1.0 on M+1 ends 0.003 above M, and the error of the mass would decide. The margin
        /// for this is the MS2 tolerance, but not more than <see cref="IsolationEdgeMargin"/>, because a wide tolerance for
        /// fragments says nothing about the isolation.
        /// </remarks>
        private static bool IsIsolated(double mass, RawPrecursorIon precursor, double ms2Tol) {
            var target = precursor.IsolationTargetMz;
            if (target <= 0d || Math.Abs(target - mass) < ms2Tol) {
                return true;
            }
            var margin = Math.Min(ms2Tol, IsolationEdgeMargin);
            return target - precursor.IsolationWindowLowerOffset + margin <= mass
                && mass <= target + precursor.IsolationWindowUpperOffset - margin;
        }

        /// <summary>The largest margin, in m/z, at the edge of an isolation window; see <see cref="IsIsolated"/>.</summary>
        private const double IsolationEdgeMargin = 0.05d;

        private static bool IsInMassWindow(double mass, RawSpectrum spec, double ms2Tol, AcquisitionType type) {
            var specPrecMz = spec.Precursor.SelectedIonMz;
            switch (type) {
                case AcquisitionType.AIF:
                case AcquisitionType.SWATH:
                    var lowerOffset = spec.Precursor.IsolationWindowLowerOffset;
                    var upperOffset = spec.Precursor.IsolationWindowUpperOffset;
                    return specPrecMz - lowerOffset - ms2Tol < mass && mass < specPrecMz + upperOffset + ms2Tol;
                case AcquisitionType.DDA:
                    return Math.Abs(specPrecMz - mass) < ms2Tol;
                default:
                    throw new NotSupportedException(nameof(type));
            }
        }
    }
}
