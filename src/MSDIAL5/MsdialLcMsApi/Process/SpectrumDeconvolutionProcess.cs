using CompMs.Common.Extension;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.Algorithm;
using System;
using System.Collections.Generic;
using System.Threading;

namespace CompMs.MsdialLcMsApi.Process
{
    public sealed class SpectrumDeconvolutionProcess
    {
        private readonly IMsdialDataStorage<MsdialLcmsParameter> _storage;
        private readonly int _numThreads;

        /// <summary>
        /// Deconvolutes on <see cref="LcmsThreadBudget.ThreadsPerFile(CompMs.MsdialCore.Parameter.ProcessBaseParameter)"/>
        /// threads: "Threads per file" when set, otherwise 2 (1 for "Number of threads: 1").
        /// </summary>
        public SpectrumDeconvolutionProcess(IMsdialDataStorage<MsdialLcmsParameter> storage) : this(storage, numThreads: 0) {
        }

        /// <param name="numThreads">The threads of each file's deconvolution; 0 decides as the other constructor does.</param>
        public SpectrumDeconvolutionProcess(IMsdialDataStorage<MsdialLcmsParameter> storage, int numThreads) {
            if (numThreads < 0) {
                throw new ArgumentOutOfRangeException(nameof(numThreads), numThreads, "The threads must be 0 (from the parameter) or more.");
            }
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _numThreads = numThreads;
        }

        public List<MSDecResultCollection> Deconvolute(IDataProvider provider, IReadOnlyList<ChromatogramPeakFeature> chromPeakFeatures, AnalysisFileBean analysisFile, ChromatogramPeaksDataSummaryDto summaryDto, IProgress<int>? progress, CancellationToken token) {
            var mSDecREsultCollections = new List<MSDecResultCollection>();
            var initial_msdec = 30.0;
            var max_msdec = 30.0;
            var ceList = provider.LoadCollisionEnergyTargets();
            var summary = ChromatogramPeaksDataSummary.ConvertFromDto(summaryDto);
            if (analysisFile.AcquisitionType == Common.Enum.AcquisitionType.AIF) {
                for (int i = 0; i < ceList.Count; i++) {
                    var targetCE = Math.Round(ceList[i], 2); // must be rounded by 2 decimal points
                    if (targetCE <= 0) {
                        Console.WriteLine("No correct CE information in AIF-MSDEC");
                        continue;
                    }
                    var max_msdec_aif = max_msdec / ceList.Count;
                    var initial_msdec_aif = initial_msdec + max_msdec_aif * i;
                    var results = new Ms2Dec(initial_msdec_aif, max_msdec_aif, _numThreads).GetMS2DecResults(analysisFile, provider, chromPeakFeatures, _storage.Parameter, summary, _storage.IupacDatabase, progress, token, targetCE);
                    mSDecREsultCollections.Add(new MSDecResultCollection(results, targetCE));
                }
                if (mSDecREsultCollections.Count == 0) {
                    // Without one deconvolution there is no .dcl, and the run would otherwise go on to
                    // fail later, at the first reader of it, with an error that names neither cause.
                    throw new InvalidOperationException(
                        $"AIF file {analysisFile.AnalysisFileName}: no MS2 scan carries a collision energy above 0 " +
                        $"(collision-energy targets read: [{string.Join(", ", ceList)}]), so no AIF deconvolution was made.");
                }
            }
            else {
                var targetCE = ceList.IsEmptyOrNull() ? -1 : ceList[0];
                var results = new Ms2Dec(initial_msdec, max_msdec, _numThreads).GetMS2DecResults(analysisFile, provider, chromPeakFeatures, _storage.Parameter, summary, _storage.IupacDatabase, progress, token);
                mSDecREsultCollections.Add(new MSDecResultCollection(results, targetCE));
            }
            CleanByEntropy(mSDecREsultCollections, analysisFile);
            return mSDecREsultCollections;
        }

        /// <summary>
        /// The optional MS/MS entropy cleanup, on the deconvoluted spectra before they are annotated and saved, so the
        /// library search, the alignment, the exports and the viewers all see the same spectra. DDA and DIA alike. Off,
        /// it does nothing at all.
        /// </summary>
        private void CleanByEntropy(IReadOnlyList<MSDecResultCollection> collections, AnalysisFileBean analysisFile) {
            var parameter = _storage.Parameter.ChromDecBaseParam;
            if (!parameter.IsDoMsmsEntropyCleanup) {
                return;
            }
            foreach (var collection in collections) {
                var summary = MsmsEntropyCleanup.Apply(collection.MSDecResults, parameter.MsmsMaxSpectralEntropy, parameter.MsmsEntropyCleanupProtectedPercentOfBasePeak);
                var energy = collections.Count > 1 ? $", CE {collection.CollisionEnergy}" : string.Empty;
                Console.WriteLine($"MS/MS entropy cleanup ({analysisFile.AnalysisFileName}{energy}, maximum entropy {parameter.MsmsMaxSpectralEntropy}): {summary}");
            }
        }
    }
}
