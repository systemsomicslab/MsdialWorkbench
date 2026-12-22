using CompMs.Common.Components;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.Process;
using System;
using System.Collections.Generic;
using System.Threading;

namespace CompMs.MsdialLcMsApi.Algorithm
{
    public sealed class PeakSpotting {

        private readonly double _initialProgress;
        private readonly double _progressMax;
        private readonly AnalysisFileBean _analysisFile;
        private readonly int _numThreads;

        /// <summary>
        /// Peak spotting on <see cref="LcmsThreadBudget.ThreadsPerFile(CompMs.MsdialCore.Parameter.ProcessBaseParameter)"/>
        /// threads of the parameter given to <see cref="Run"/>.
        /// </summary>
        public PeakSpotting(AnalysisFileBean file, double initialProgress, double progressMax) : this(file, initialProgress, progressMax, numThreads: 0) {
        }

        /// <param name="numThreads">
        /// The threads of this file's peak spotting (see <see cref="LcmsThreadBudget"/>): 1 takes the one-thread path,
        /// more run one producer of mass-slice chromatograms and the rest detecting peaks in them. 0 takes
        /// <see cref="LcmsThreadBudget.ThreadsPerFile(CompMs.MsdialCore.Parameter.ProcessBaseParameter)"/> of the
        /// parameter given to <see cref="Run"/>. The peaks do not depend on it.
        /// </param>
        public PeakSpotting(AnalysisFileBean file, double initialProgress, double progressMax, int numThreads) {
            if (numThreads < 0) {
                throw new ArgumentOutOfRangeException(nameof(numThreads), numThreads, "The threads must be 0 (from the parameter) or more.");
            }
            _initialProgress = initialProgress;
            _progressMax = progressMax;
            _analysisFile = file;
            _numThreads = numThreads;
        }

        /// <summary>The peaks that the peak cleanups removed in the last <see cref="Run"/>; null when no cleanup ran.</summary>
        public IReadOnlyList<RemovedPeak>? RemovedPeaks { get; private set; }

        public List<ChromatogramPeakFeature> Run(IDataProvider provider, MsdialLcmsParameter param, IProgress<int>? progress, CancellationToken token) {
            var coreProcess = new PeakSpottingCore(param);
            var chromatogramRange = new ChromatogramRange(param.RetentionTimeBegin, param.RetentionTimeEnd, ChromXType.RT, ChromXUnit.Min);
            //return coreProcess.Execute3DFeatureDetection(provider, param.NumThreads, token, reportAction?.FromRange(_initialProgress, _progressMax), chromatogramRange);
            var numThreads = _numThreads > 0 ? _numThreads : LcmsThreadBudget.ThreadsPerFile(param.ProcessBaseParam);
            var peaks = coreProcess.Execute3DFeatureDetection(_analysisFile, provider, numThreads, token, ReportProgress.FromRange(progress, _initialProgress, _progressMax), chromatogramRange);
            RemovedPeaks = coreProcess.RemovedPeaks;
            return peaks;
        }
    }
}
