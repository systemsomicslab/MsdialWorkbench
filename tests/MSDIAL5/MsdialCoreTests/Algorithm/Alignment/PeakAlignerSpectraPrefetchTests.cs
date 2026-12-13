using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Interfaces;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialCore.Utility;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CompMs.MsdialCore.Algorithm.Alignment.Tests
{
    /// <summary>
    /// The collect step's raw-spectra prefetch, with fake decodes (<see cref="PeakAligner.LoadSpectra"/>): the alignment
    /// is the same at every depth, each file is gap-filled with its own spectra, the bounds hold, a failure at file j
    /// fails as it does without the prefetch, and decodes still running are cancelled and finished before the spills are
    /// deleted.
    /// </summary>
    [TestClass()]
    public class PeakAlignerSpectraPrefetchTests
    {
        private const int FileCount = 6;
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
        private string _folder = string.Empty;

        [TestInitialize()]
        public void Initialize() {
            _folder = Path.Combine(Path.GetTempPath(), $"msdial-aligner-prefetch-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_folder);
        }

        [TestCleanup()]
        public void Cleanup() {
            if (Directory.Exists(_folder)) {
                Directory.Delete(_folder, recursive: true);
            }
        }

        [TestMethod()]
        public void EveryDepthGivesTheAlignmentOfDecodingInOrder() {
            var (expected, expectedEic, inOrder) = Align(depth: 0, "d0");
            Assert.IsTrue(inOrder.LoadThreads.All(id => id == Environment.CurrentManagedThreadId), "Depth 0 decodes on the aligning thread, as before.");

            foreach (var depth in new[] { 1, 3, 5, 9 }) {
                var (actual, actualEic, recorder) = Align(depth, "d" + depth);

                Assert.AreEqual(expected, actual, $"depth {depth}");
                CollectionAssert.AreEqual(expectedEic, actualEic, $"EIC file at depth {depth}");
                Assert.IsTrue(recorder.LoadThreads.All(id => id != Environment.CurrentManagedThreadId), "The decodes ran on background threads.");
                // Each file was gap-filled with its own spectra.
                Assert.IsTrue(recorder.SpectraSeen.Count > 0);
                foreach (var (file, tag) in recorder.SpectraSeen) {
                    Assert.AreEqual(Tag(file), tag, $"depth {depth}: file {file} was given another file's spectra");
                }
                CollectionAssert.AreEqual(Enumerable.Range(0, FileCount).ToList(), recorder.Collected.ToList());
            }
            Assert.IsTrue(Regex.IsMatch(expected, @"isotopes=\d"), "The summary covers the representative files' isotopic peaks, which are read from the spectra.");
        }

        [TestMethod()]
        public void NothingIsDecodedAheadBeforeTheFirstFileAndNeverMoreThanTheDepth() {
            const int depth = 2;
            var recorder = new Recorder();
            var aligner = CreateAligner(recorder, depth, (file, _) => {
                Thread.Sleep(30);
                return Spectra(file);
            });

            aligner.Alignment(AnalysisFiles(), new AlignmentFileBean { FileID = 0, EicFilePath = Path.Combine(_folder, "AlignResult-bound.EIC.aef") }, ChromatogramSerializerFactory.CreateSpotSerializer("CSS1"));

            Assert.AreEqual(FileCount, recorder.LoadStarts.Count);
            foreach (var start in recorder.LoadStarts) {
                if (start.File > 0) {
                    Assert.IsTrue(start.FirstFileDone, $"File {start.File} began decoding before the first file was decoded.");
                    Assert.IsTrue(start.File <= start.InHand + depth, $"File {start.File} was decoded while file {start.InHand} was in hand.");
                }
            }
        }

        [TestMethod()]
        public void NullSpectraAtFileJFailAsTheyDoWithoutThePrefetch() {
            // RawDataAccess returns null when a decode fails; the collect step then fails on it. The prefetch must not
            // retry, skip or wrap it.
            var outcomes = new[] { 0, 3 }.Select(depth => {
                var recorder = new Recorder();
                var aligner = CreateAligner(recorder, depth, (file, _) => file == 3 ? null : Spectra(file));
                var thrown = Catch(() => aligner.Alignment(AnalysisFiles(), new AlignmentFileBean { FileID = 0, EicFilePath = Path.Combine(_folder, $"AlignResult-null{depth}.EIC.aef") }, ChromatogramSerializerFactory.CreateSpotSerializer("CSS1")));
                return (Depth: depth, Thrown: thrown, Collected: recorder.Collected.ToList());
            }).ToList();

            Assert.IsInstanceOfType(outcomes[0].Thrown, typeof(ArgumentNullException), "The base behaviour: RawSpectra refuses a null list.");
            foreach (var outcome in outcomes) {
                Assert.AreEqual(outcomes[0].Thrown!.GetType(), outcome.Thrown!.GetType(), $"depth {outcome.Depth}");
                CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, outcome.Collected, $"depth {outcome.Depth}: files 0-2 are collected, then file 3 fails");
            }
            Assert.AreEqual(0, Directory.GetFiles(_folder, "*.tmp").Length, "The spills are deleted.");
        }

        [TestMethod()]
        public void ADecodeThatThrowsAtFileJThrowsAsItDoesWithoutThePrefetch() {
            // The GUI's provider throws an AggregateException around a FileLoadException after its retries.
            var outcomes = new[] { 0, 1, 3 }.Select(depth => {
                var recorder = new Recorder();
                var aligner = CreateAligner(recorder, depth, (file, _) => file == 4 ? throw new AggregateException(new FileLoadException($"Loading file {file} failed.")) : Spectra(file));
                var thrown = Catch(() => aligner.Alignment(AnalysisFiles(), new AlignmentFileBean { FileID = 0, EicFilePath = Path.Combine(_folder, $"AlignResult-throw{depth}.EIC.aef") }, ChromatogramSerializerFactory.CreateSpotSerializer("CSS1")));
                return (Depth: depth, Thrown: thrown, Collected: recorder.Collected.ToList());
            }).ToList();

            foreach (var outcome in outcomes) {
                Assert.IsInstanceOfType(outcome.Thrown, typeof(AggregateException), $"depth {outcome.Depth}");
                var aggregate = (AggregateException)outcome.Thrown!;
                Assert.AreEqual(1, aggregate.InnerExceptions.Count, $"depth {outcome.Depth}: not wrapped again");
                Assert.IsInstanceOfType(aggregate.InnerException, typeof(FileLoadException));
                CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, outcome.Collected, $"depth {outcome.Depth}");
            }
            Assert.AreEqual(0, Directory.GetFiles(_folder, "*.tmp").Length);
        }

        [TestMethod()]
        public void WhenAFileFailsTheDecodesAheadAreCancelledAndFinishBeforeTheSpillsAreDeleted() {
            var recorder = new Recorder();
            var ends = new ConcurrentBag<(int File, bool SawCancellation, int SpillsLeft)>();
            var aligner = CreateAligner(recorder, depth: 3, (file, token) => {
                if (file >= 2) {
                    // A slow decode: it runs until cancelled, then takes a moment to stop.
                    token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
                    Thread.Sleep(300);
                    ends.Add((file, token.IsCancellationRequested, Directory.GetFiles(_folder, "*.tmp").Length));
                }
                return Spectra(file);
            });
            aligner.FailCollectAt = 1;
            // File 1 fails only once the decodes of files 2 and 3 are running, so that both are in flight.
            aligner.BeforeFailing = () => Assert.IsTrue(recorder.WaitLoadStarted(2, Patience) && recorder.WaitLoadStarted(3, Patience));

            Assert.ThrowsException<InvalidOperationException>(() => aligner.Alignment(AnalysisFiles(), new AlignmentFileBean { FileID = 0, EicFilePath = Path.Combine(_folder, "AlignResult-fail.EIC.aef") }, ChromatogramSerializerFactory.CreateSpotSerializer("CSS1")));

            var finished = ends.OrderBy(end => end.File).ToList();
            CollectionAssert.AreEqual(new[] { 2, 3 }, finished.Select(end => end.File).ToList(), "Both decodes in flight had finished when the alignment threw.");
            Assert.IsTrue(finished.All(end => end.SawCancellation), "The failure cancelled them.");
            Assert.IsTrue(finished.All(end => end.SpillsLeft == FileCount), "They finished before the spills were deleted.");
            Assert.AreEqual(0, Directory.GetFiles(_folder, "*.tmp").Length, "Then the spills were deleted.");
            Assert.AreEqual(recorder.LoadStarts.Count, recorder.LoadsFinished, "No decode is left running.");
        }

        [TestMethod()]
        public void SharedStateFormatsAndAlignersThatReadTheirOwnDataAreNotPrefetched() {
            foreach (var extension in new[] { ".wiff2", ".WIFF2", ".cdf", ".CDF" }) {
                var recorder = new Recorder();
                var aligner = CreateAligner(recorder, depth: 3, (file, _) => Spectra(file));
                var files = AnalysisFiles();
                files[2].AnalysisFilePath = Path.Combine(_folder, "file2" + extension);

                aligner.Alignment(files, new AlignmentFileBean { FileID = 0 }, null);

                Assert.IsTrue(recorder.LoadThreads.All(id => id == Environment.CurrentManagedThreadId), extension);
            }

            var own = new Recorder();
            var reader = CreateAligner(own, depth: 3, (file, _) => Spectra(file));
            reader.Prefetchable = false;
            reader.Alignment(AnalysisFiles(), new AlignmentFileBean { FileID = 0 }, null);
            Assert.IsTrue(own.LoadThreads.All(id => id == Environment.CurrentManagedThreadId));
        }

        [TestMethod()]
        public void AlignersAreMadeWithoutPrefetchByDefault() {
            var aligner = new PeakAligner(Factory(new Recorder()), null);

            Assert.AreSame(PrefetchSettings.Off, aligner.SpectraPrefetch);
        }

        [TestMethod()]
        public void TheDepthIsThePerFileWorkerCountLessTheFileInHand() {
            Assert.AreEqual(0, AlignmentSpectraPrefetch.DefaultDepth(1));
            Assert.AreEqual(0, AlignmentSpectraPrefetch.DefaultDepth(2), "The GUI default of 2 threads prefetches nothing.");
            Assert.AreEqual(0, AlignmentSpectraPrefetch.DefaultDepth(3));
            Assert.AreEqual(1, AlignmentSpectraPrefetch.DefaultDepth(4));
            Assert.AreEqual(3, AlignmentSpectraPrefetch.DefaultDepth(8));
            Assert.AreEqual(7, AlignmentSpectraPrefetch.DefaultDepth(16));
            Assert.AreEqual(0, AlignmentSpectraPrefetch.DefaultDepth(0));
        }

        [TestMethod()]
        public void TheBenchOverrideIsAWholeNumberOfZeroOrMore() {
            Assert.AreEqual(3, AlignmentSpectraPrefetch.ParseDepth("3"));
            Assert.AreEqual(0, AlignmentSpectraPrefetch.ParseDepth(" 0 "));
            Assert.AreEqual(12, AlignmentSpectraPrefetch.ParseDepth("12"));
            Assert.IsNull(AlignmentSpectraPrefetch.ParseDepth(null));
            Assert.IsNull(AlignmentSpectraPrefetch.ParseDepth(""));
            Assert.IsNull(AlignmentSpectraPrefetch.ParseDepth("-1"));
            Assert.IsNull(AlignmentSpectraPrefetch.ParseDepth("1.5"));
            Assert.IsNull(AlignmentSpectraPrefetch.ParseDepth("three"));
        }

        [TestMethod()]
        public void TheDecodedSizeIsEstimatedFromSpectraAndPeaks() {
            Assert.AreEqual(0, AlignmentSpectraPrefetch.EstimateDecodedBytes(null));
            Assert.AreEqual(0, AlignmentSpectraPrefetch.EstimateDecodedBytes(new List<RawSpectrum>()));
            var spectra = new List<RawSpectrum>
            {
                new RawSpectrum { Spectrum = new RawPeakElement[10] },
                new RawSpectrum { Spectrum = new RawPeakElement[0] },
                new RawSpectrum { Spectrum = null },
            };
            Assert.AreEqual(3 * 256 + 10 * 16, AlignmentSpectraPrefetch.EstimateDecodedBytes(spectra));
        }

        [TestMethod()]
        public void OnlyWiff2AndNetCdfAreSharedStateFormats() {
            Assert.IsTrue(AlignmentSpectraPrefetch.IsSharedStateFormat(@"D:\data\a.wiff2"));
            Assert.IsTrue(AlignmentSpectraPrefetch.IsSharedStateFormat("a.CDF"));
            Assert.IsFalse(AlignmentSpectraPrefetch.IsSharedStateFormat("a.wiff"));
            Assert.IsFalse(AlignmentSpectraPrefetch.IsSharedStateFormat("a.mzML"));
            Assert.IsFalse(AlignmentSpectraPrefetch.IsSharedStateFormat("a.raw"));
            Assert.IsFalse(AlignmentSpectraPrefetch.IsSharedStateFormat(null));
            Assert.IsFalse(AlignmentSpectraPrefetch.IsSharedStateFormat(""));
        }

        private (string Summary, byte[] Eic, Recorder Recorder) Align(int depth, string label) {
            var recorder = new Recorder();
            var aligner = CreateAligner(recorder, depth, (file, _) => Spectra(file));
            var alignmentFile = new AlignmentFileBean { FileID = 0, EicFilePath = Path.Combine(_folder, $"AlignResult-{label}.EIC.aef") };
            var container = aligner.Alignment(AnalysisFiles(), alignmentFile, ChromatogramSerializerFactory.CreateSpotSerializer("CSS1"));
            return (Summary(container), File.ReadAllBytes(alignmentFile.EicFilePath), recorder);
        }

        private static Exception? Catch(Action action) {
            try {
                action();
                return null;
            }
            catch (Exception ex) {
                return ex;
            }
        }

        private static string Summary(AlignmentResultContainer container) {
            var culture = CultureInfo.InvariantCulture;
            var builder = new StringBuilder();
            foreach (var spot in container.AlignmentSpotProperties) {
                builder.Append(string.Format(culture, "spot {0} rt={1:R} mz={2:R} rep={3} h={4:R}", spot.MasterAlignmentID, spot.TimesCenter.Value, spot.MassCenter, spot.RepresentativeFileID, spot.HeightAverage));
                builder.Append(" isotopes=").Append(string.Join("|", (spot.IsotopicPeaks ?? new List<IsotopicPeak>()).Select(p => string.Format(culture, "{0:R}:{1:R}", p.Mass, p.AbsoluteAbundance))));
                foreach (var peak in spot.AlignedPeakProperties) {
                    builder.Append(string.Format(culture, " [{0} {1} {2} {3:R} {4:R}]", peak.FileID, peak.PeakID, peak.MasterPeakID, peak.ChromXsTop.Value, peak.PeakHeightTop));
                }
                builder.AppendLine();
            }
            return builder.ToString();
        }

        private static string Tag(int file) => "file" + file;

        /// <summary>
        /// Ten MS1 scans; scan 3 is the file's richest, carrying its tag, and holds an isotope pattern at each joined
        /// mass whose abundances depend on the file, so a file given another's spectra gets other isotopic peaks.
        /// </summary>
        private static List<RawSpectrum> Spectra(int file) {
            var spectra = new List<RawSpectrum>();
            for (var scan = 0; scan < 10; scan++) {
                var peaks = scan == 3
                    ? new[] { 100d, 200d, 300d }.SelectMany(mz => new[]
                    {
                        new RawPeakElement { Mz = mz, Intensity = 1000 + 10 * file },
                        new RawPeakElement { Mz = mz + 1.00335, Intensity = 100 + 7 * file },
                        new RawPeakElement { Mz = mz + 2.0067, Intensity = 10 + 3 * file },
                    }).ToArray()
                    : new[] { new RawPeakElement { Mz = 50, Intensity = 1 } };
                spectra.Add(new RawSpectrum
                {
                    Index = scan,
                    ScanNumber = scan,
                    Id = scan == 3 ? Tag(file) : $"{Tag(file)}-scan{scan}",
                    MsLevel = 1,
                    ScanStartTime = 0.5 * scan,
                    Spectrum = peaks,
                });
            }
            return spectra;
        }

        private static List<AnalysisFileBean> AnalysisFiles() {
            return Enumerable.Range(0, FileCount)
                .Select(i => new AnalysisFileBean { AnalysisFileId = i, AnalysisFileClass = i.ToString(CultureInfo.InvariantCulture), AnalysisFileName = Tag(i), AnalysisFilePath = Path.Combine("raw", Tag(i) + ".mzML") })
                .ToList();
        }

        private static FakeFactory Factory(Recorder recorder) {
            static ChromatogramPeakFeature Peak(double mass, double time, double height) {
                return new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { Mass = mass, ChromXsLeft = new ChromXs(time), ChromXsTop = new ChromXs(time), ChromXsRight = new ChromXs(time), PeakHeightTop = height }) { MS1RawSpectrumIdTop = 3 };
            }
            // Files 2 and 5 miss some peaks, so those cells are gap-filled; the heights make different files representative.
            var scans = Enumerable.Range(0, FileCount).Select(file => new List<IMSScanProperty>
            {
                Peak(100, 0.1 * file, 1000 + 97 * ((file * 3) % FileCount)),
                Peak(200, 1.0 + 0.05 * file, 1000 + 89 * ((file * 5 + 1) % FileCount)),
                Peak(300, 1.5, 1000 + 83 * ((file + 4) % FileCount)),
            }.Where((_, index) => !(file == 2 && index == 1) && !(file == 5 && index != 0)).ToList()).ToList();
            var parameter = new MockParameter
            {
                FileID_ClassName = Enumerable.Range(0, FileCount).ToDictionary(i => i, i => i.ToString(CultureInfo.InvariantCulture)),
            };
            var iupac = new IupacDatabase();
            return new FakeFactory(parameter, iupac, new MockJoiner(), new MockFiller(parameter), new MockRefiner(iupac, new FacadeMatchResultEvaluator()), new RecordingAccessor(scans, recorder));
        }

        private static FakeLoadAligner CreateAligner(Recorder recorder, int depth, Func<int, CancellationToken, IReadOnlyList<RawSpectrum>?> load) {
            return new FakeLoadAligner(Factory(recorder), recorder, load)
            {
                SpectraPrefetch = new PrefetchSettings(depth, () => long.MaxValue / 4, interactiveHost: false),
            };
        }

        private sealed class Recorder
        {
            private readonly ConcurrentDictionary<int, ManualResetEventSlim> _loadStarted = new ConcurrentDictionary<int, ManualResetEventSlim>();
            private int _inHand = -1;
            private int _firstDone;
            private int _loadsFinished;

            public ConcurrentQueue<int> Collected { get; } = new ConcurrentQueue<int>();
            public ConcurrentQueue<int> LoadThreads { get; } = new ConcurrentQueue<int>();
            public ConcurrentQueue<(int File, int InHand, bool FirstFileDone)> LoadStarts { get; } = new ConcurrentQueue<(int, int, bool)>();
            public ConcurrentQueue<(int File, string? Tag)> SpectraSeen { get; } = new ConcurrentQueue<(int, string?)>();
            public int LoadsFinished => Volatile.Read(ref _loadsFinished);
            public int InHand => Volatile.Read(ref _inHand);

            public void Collecting(int file) {
                Volatile.Write(ref _inHand, file);
                Collected.Enqueue(file);
            }

            public void LoadStarting(int file) {
                LoadThreads.Enqueue(Environment.CurrentManagedThreadId);
                LoadStarts.Enqueue((file, Volatile.Read(ref _inHand), Volatile.Read(ref _firstDone) == 1));
                _loadStarted.GetOrAdd(file, _ => new ManualResetEventSlim(false)).Set();
            }

            public void LoadFinished(int file) {
                if (file == 0) {
                    Volatile.Write(ref _firstDone, 1);
                }
                Interlocked.Increment(ref _loadsFinished);
            }

            public bool WaitLoadStarted(int file, TimeSpan timeout) {
                return _loadStarted.GetOrAdd(file, _ => new ManualResetEventSlim(false)).Wait(timeout);
            }
        }

        private sealed class RecordingAccessor : MockAccessor
        {
            private readonly Recorder _recorder;

            public RecordingAccessor(List<List<IMSScanProperty>> scans, Recorder recorder) : base(scans) {
                _recorder = recorder;
            }

            public override ChromatogramPeakInfo AccumulateChromatogram(AlignmentChromPeakFeature peak, AlignmentSpotProperty spot, Ms1Spectra ms1Spectra, float ms1MassTolerance) {
                _recorder.SpectraSeen.Enqueue((_recorder.InHand, ms1Spectra.GetRepresentativeSpectrum()?.Id));
                return base.AccumulateChromatogram(peak, spot, ms1Spectra, ms1MassTolerance);
            }
        }

        private sealed class FakeLoadAligner : PeakAligner
        {
            private readonly Recorder _recorder;
            private readonly Func<int, CancellationToken, IReadOnlyList<RawSpectrum>?> _load;

            public FakeLoadAligner(AlignmentProcessFactory factory, Recorder recorder, Func<int, CancellationToken, IReadOnlyList<RawSpectrum>?> load) : base(factory, null) {
                _recorder = recorder;
                _load = load;
            }

            public int? FailCollectAt { get; set; }
            public Action? BeforeFailing { get; set; }
            public bool Prefetchable { get; set; } = true;

            protected override bool SupportsSpectraPrefetch => Prefetchable;

            protected override IReadOnlyList<RawSpectrum>? LoadSpectra(AnalysisFileBean analysisFile, CancellationToken token) {
                _recorder.LoadStarting(analysisFile.AnalysisFileId);
                try {
                    return _load(analysisFile.AnalysisFileId, token);
                }
                finally {
                    _recorder.LoadFinished(analysisFile.AnalysisFileId);
                }
            }

            protected override string CollectAlignmentPeaks(
                AnalysisFileBean analysisFile, List<AlignmentChromPeakFeature> peaks, List<AlignmentSpotProperty> spots,
                string tempFile, ChromatogramSerializer<ChromatogramPeakInfo> serializer = null) {
                _recorder.Collecting(analysisFile.AnalysisFileId);
                if (analysisFile.AnalysisFileId == FailCollectAt) {
                    BeforeFailing?.Invoke();
                    throw new InvalidOperationException("Simulated failure while collecting the peaks of one file.");
                }
                return base.CollectAlignmentPeaks(analysisFile, peaks, spots, tempFile, serializer);
            }
        }
    }
}
