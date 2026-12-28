using CompMs.Common.DataObj;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Utility;
using CompMs.RawDataHandler.Core;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Algorithm
{
    public abstract class BaseDataProvider : IDataProvider
    {
        private readonly Task<IList<RawSpectrum>> _spectraTask;

        protected BaseDataProvider(IEnumerable<RawSpectrum> spectrums) {
            if (spectrums is null) {
                throw new ArgumentNullException(nameof(spectrums));
            }

            _spectraTask = Task.Run(() => {
                var result = (spectrums as IList<RawSpectrum>) ?? spectrums.ToList();
                foreach (var s in result) {
                    Normalize(s);
                }
                return result;
            });
        }

        protected BaseDataProvider(Task<RawMeasurement> measurementTask) {
            if (measurementTask is null) {
                throw new ArgumentNullException(nameof(measurementTask));
            }

            _spectraTask = Task.Run<IList<RawSpectrum>>(async () =>
            {
                var measurement = await measurementTask.ConfigureAwait(false);
                foreach (var s in measurement.SpectrumList) {
                    Normalize(s);
                }
                return measurement.SpectrumList;
            });
        }

        // mzML records the collision energy under precursor/activation, which is where the PSI-MS
        // mapping rules put it, and RawDataHandler's mzML reader copies it to Precursor only:
        // RawSpectrum.CollisionEnergy is set from a spectrum-level cvParam that a conforming file
        // does not have. Every consumer here (the AIF CE targets, the per-feature MS2 scan per CE,
        // the AIF MS2 chromatogram filter) reads RawSpectrum.CollisionEnergy, so an AIF mzML file
        // presented every MS2 scan as CE 0, was skipped as "No correct CE information", and left no
        // .dcl behind. A product-ion scan whose own field is unset takes its precursor's energy.
        private static void Normalize(RawSpectrum s) {
            if (s.MsLevel == 0) {
                s.MsLevel = 1;
            }
            if (s.MsLevel > 1 && s.CollisionEnergy <= 0 && s.Precursor is { CollisionEnergy: > 0 } precursor) {
                s.CollisionEnergy = precursor.CollisionEnergy;
            }
        }

        protected static async Task<RawMeasurement> LoadMeasurementAsync(AnalysisFileBean file, bool isProfile, bool isImagingMs, bool isGuiProcess, int retry, bool ignoreRtCorrection, CancellationToken token) {
            List<double> correctedRts = ignoreRtCorrection ? null : file.RetentionTimeCorrectionBean.PredictedRt;
            // Taken now, as the provider is made, so a recalibration recorded with the file afterwards applies to the
            // providers made after it and not to one already reading.
            var recalibration = file.MassRecalibration;
            using (var access = new RawDataAccess(file.AnalysisFilePath, 0, isProfile, isImagingMs, isGuiProcess, correctedRts)) {
                for (var i = 0; i < retry; i++) {
                    var rawObj = await Task.Run(() => {
                        using (StageTiming.Measure(file.AnalysisFileName, "decode")) {
                            return access.GetMeasurement();
                        }
                    }, token).ConfigureAwait(false);
                    if (rawObj != null) {
                        recalibration?.ApplyTo(rawObj.SpectrumList);
                        return rawObj;
                    }
                    if (i + 1 < retry) {
                        await Task.Delay(5000, token).ConfigureAwait(false);
                    }
                    token.ThrowIfCancellationRequested();
                }
            }
            throw new FileLoadException($"Loading {file.AnalysisFilePath} failed.");
        }

        protected static RawMeasurement LoadMeasurement(AnalysisFileBean file, bool isProfile, bool isImagingMs, bool isGuiProcess, int retry) {
            using (var access = new RawDataAccess(file.AnalysisFilePath, 0, isProfile, isImagingMs, isGuiProcess, file.RetentionTimeCorrectionBean.PredictedRt)) {
                for (var i = 0; i < retry; i++) {
                    var rawObj = access.GetMeasurement();
                    if (rawObj != null) {
                        file.MassRecalibration?.ApplyTo(rawObj.SpectrumList);
                        return rawObj;
                    }
                    Thread.Sleep(5000);
                }
            }
            throw new FileLoadException($"Loading {file.AnalysisFilePath} failed.");
        }

        protected static IEnumerable<RawSpectrum> FilterByScanTime(IEnumerable<RawSpectrum> spectrums, double timeBegin, double timeEnd) {
            return spectrums.Where(spec => timeBegin <= spec.ScanStartTime && spec.ScanStartTime <= timeEnd);
        }

        public virtual ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() {
            return LoadMs1SpectrumsAsync().Result;
        }

        public virtual ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) {
            return LoadMsNSpectrumsAsync(level).Result;
        }

        public virtual ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() {
            return LoadMsSpectrumsAsync().Result;
        }

        public async Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token = default) {
            var spectra = await WaitWithCancellationAsync(_spectraTask, token).ConfigureAwait(false);
            return new ReadOnlyCollection<RawSpectrum>(spectra);
        }

        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token = default) {
            return LoadMsNSpectrumsAsync(1, token);
        }

        private ConcurrentDictionary<int, Lazy<Task<ReadOnlyCollection<RawSpectrum>>>> cache = new ConcurrentDictionary<int, Lazy<Task<ReadOnlyCollection<RawSpectrum>>>>();
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token = default) {
            var task = cache.GetOrAdd(level,
                i => new Lazy<Task<ReadOnlyCollection<RawSpectrum>>>(async () => 
                {
                    var spectra = _spectraTask.IsCompleted
                        ? _spectraTask.Result
                        : await _spectraTask.ConfigureAwait(false);
                    return spectra.Where(spectrum => spectrum.MsLevel == level).ToList().AsReadOnly();
                })).Value;
            return WaitWithCancellationAsync(task, token);
        }

        private static async Task<T> WaitWithCancellationAsync<T>(Task<T> task, CancellationToken token) {
            if (task.IsCompleted) {
                token.ThrowIfCancellationRequested();
                return await task.ConfigureAwait(false);
            }
            if (!token.CanBeCanceled) {
                return await task.ConfigureAwait(false);
            }
            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true), cancelled)) {
                var completed = await Task.WhenAny(task, cancelled.Task).ConfigureAwait(false);
                if (completed != task) {
                    token.ThrowIfCancellationRequested();
                }
            }
            return await task.ConfigureAwait(false);
        }
    }
}
