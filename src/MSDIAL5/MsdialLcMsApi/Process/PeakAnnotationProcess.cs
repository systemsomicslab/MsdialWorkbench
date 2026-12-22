using CompMs.Common.DataObj.Result;
using CompMs.Common.Extension;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialLcMsApi.Process
{
    internal sealed class PeakAnnotationProcess
    {
        private readonly IAnnotationProcess _annotationProcess;
        private readonly IMsdialDataStorage<MsdialLcmsParameter> _storage;
        private readonly IMatchResultEvaluator<MsScanMatchResult> _evaluator;
        private readonly int _numThreads;

        /// <param name="numThreads">
        /// The threads of each file's annotation (see <see cref="LcmsThreadBudget"/>); 0 takes
        /// <see cref="LcmsThreadBudget.ThreadsPerFile(CompMs.MsdialCore.Parameter.ProcessBaseParameter)"/> of the
        /// storage's parameter at each call. Each peak's matches are written to that peak.
        /// </param>
        public PeakAnnotationProcess(IAnnotationProcess annotationProcess, IMsdialDataStorage<MsdialLcmsParameter> storage, IMatchResultEvaluator<MsScanMatchResult> evaluator, int numThreads) {
            if (numThreads < 0) {
                throw new ArgumentOutOfRangeException(nameof(numThreads), numThreads, "The threads must be 0 (from the parameter) or more.");
            }
            _annotationProcess = annotationProcess ?? throw new ArgumentNullException(nameof(annotationProcess));
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _evaluator = evaluator ?? throw new ArgumentNullException(nameof(evaluator));
            _numThreads = numThreads;
        }

        public async Task AnnotateAsync(AnalysisFileBean file, IReadOnlyList<MSDecResultCollection> mSDecResultCollections, IReadOnlyList<ChromatogramPeakFeature> chromPeakFeatures, IDataProvider provider, IProgress<int>? progress, CancellationToken token) {
            var initial_annotation = 60.0;
            var max_annotation = 30.0;
            var max_annotation_local = max_annotation / mSDecResultCollections.Count;
            var numThreads = _numThreads > 0 ? _numThreads : LcmsThreadBudget.ThreadsPerFile(_storage.Parameter.ProcessBaseParam);
            using (StageTiming.Measure(file.AnalysisFileName, "annotation")) {
                foreach (var (ce2msdecs, index) in mSDecResultCollections.WithIndex()) {
                    var initial_annotation_local = initial_annotation + max_annotation_local * index;
                    var reporter = ReportProgress.FromLength(progress, initial_annotation_local, max_annotation_local);
                    await _annotationProcess.RunAnnotationAsync(
                            chromPeakFeatures,
                            ce2msdecs,
                            provider,
                            numThreads,
                            reporter.Report,
                            token).ConfigureAwait(false);
                }
            }

            // characterizatin
            using (StageTiming.Measure(file.AnalysisFileName, "character estimation")) {
                new PeakCharacterEstimator(90, 10).Process(file, provider, chromPeakFeatures, mSDecResultCollections.Any() ? mSDecResultCollections.Argmin(kvp => kvp.CollisionEnergy).MSDecResults : null, _evaluator, _storage.Parameter, progress);
            }
        }
    }
}
