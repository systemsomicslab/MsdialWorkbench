using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Algorithm.Tests
{
    [TestClass()]
    public class IonModeCheckTests
    {
        [TestMethod()]
        public void NegativeDataInAPositiveDatasetIsAMismatch() {
            var spectra = Spectra(ScanPolarity.Negative, ScanPolarity.Negative);

            Assert.AreEqual(IonMode.Negative, IonModeCheck.FindMismatch(spectra, IonMode.Positive));
            var ex = Assert.ThrowsException<IonModeMismatchException>(() => IonModeCheck.ThrowIfMismatch("sample.wiff2", spectra, IonMode.Positive));
            Assert.AreEqual("sample.wiff2", ex.FileName);
            Assert.AreEqual(IonMode.Positive, ex.SelectedIonMode);
            Assert.AreEqual(IonMode.Negative, ex.DetectedIonMode);
        }

        [TestMethod()]
        public void PositiveDataInANegativeDatasetIsAMismatch() {
            Assert.AreEqual(IonMode.Positive, IonModeCheck.FindMismatch(Spectra(ScanPolarity.Positive), IonMode.Negative));
        }

        [TestMethod()]
        public void MatchingDataIsNotAMismatch() {
            Assert.IsNull(IonModeCheck.FindMismatch(Spectra(ScanPolarity.Positive, ScanPolarity.Positive), IonMode.Positive));
            Assert.IsNull(IonModeCheck.FindMismatch(Spectra(ScanPolarity.Negative), IonMode.Negative));
        }

        /// <summary>Polarity switching: the scans of the chosen polarity are processed, the others left out.</summary>
        [TestMethod()]
        public void DataWithBothPolaritiesIsNotAMismatch() {
            var spectra = Spectra(ScanPolarity.Negative, ScanPolarity.Positive, ScanPolarity.Negative);

            Assert.IsNull(IonModeCheck.FindMismatch(spectra, IonMode.Positive));
            Assert.IsNull(IonModeCheck.FindMismatch(spectra, IonMode.Negative));
        }

        /// <summary>Data that does not say its polarity, and a file without scans, are not taken for the wrong ion mode.</summary>
        [TestMethod()]
        public void DataWithoutAPolarityIsNotAMismatch() {
            Assert.IsNull(IonModeCheck.FindMismatch(Spectra(ScanPolarity.Undefined, ScanPolarity.Undefined), IonMode.Positive));
            Assert.IsNull(IonModeCheck.FindMismatch(Spectra(ScanPolarity.Alternating), IonMode.Negative));
            Assert.IsNull(IonModeCheck.FindMismatch(Spectra(), IonMode.Positive));
        }

        [TestMethod()]
        public void IonModeBothIsNeverAMismatch() {
            Assert.IsNull(IonModeCheck.FindMismatch(Spectra(ScanPolarity.Negative), IonMode.Both));
        }

        /// <summary>
        /// A file that fails stops the other workers from starting further files: a wrong ion mode would otherwise read
        /// every file in full before the run is refused.
        /// </summary>
        [TestMethod()]
        public async Task AFailedFileStopsTheRunnerFromStartingMoreFiles() {
            var processor = new FailingProcessor();
            var files = Enumerable.Range(0, 10).Select(i => new AnalysisFileBean { AnalysisFileId = i, AnalysisFileName = $"file{i}", }).ToList();

            await Assert.ThrowsExceptionAsync<IonModeMismatchException>(() => new ProcessRunner(processor, 1).RunAllAsync(
                files, ProcessOption.All, Enumerable.Repeat(default(IProgress<int>?), files.Count), null, default));

            Assert.AreEqual(1, processor.Count);
        }

        private static List<RawSpectrum> Spectra(params ScanPolarity[] polarities) {
            return polarities.Select((polarity, i) => new RawSpectrum { Index = i, MsLevel = 1, ScanPolarity = polarity, }).ToList();
        }

        private sealed class FailingProcessor : IFileProcessor
        {
            private int _count;

            public int Count => _count;

            public Task RunAsync(AnalysisFileBean file, ProcessOption option, IProgress<int>? reportAction, CancellationToken token) {
                Interlocked.Increment(ref _count);
                throw new IonModeMismatchException(file.AnalysisFileName, IonMode.Positive, IonMode.Negative);
            }
        }
    }
}
