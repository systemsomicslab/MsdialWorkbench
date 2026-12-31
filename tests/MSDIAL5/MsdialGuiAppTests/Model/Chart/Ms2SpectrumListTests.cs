using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Information;
using CompMs.App.Msdial.Model.Loader;
using CompMs.App.Msdial.Model.Search;
using CompMs.App.Msdial.ViewModel.Chart;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Interfaces;
using CompMs.Common.Parameter;
using CompMs.Graphics.AxisManager;
using CompMs.Graphics.AxisManager.Generic;
using CompMs.Graphics.Core.Base;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Chart.Tests
{
    [TestClass()]
    public class Ms2SpectrumListTests
    {
        private static List<SpectrumPeak> Peaks(params (double mz, double intensity)[] peaks) => peaks.Select(p => new SpectrumPeak(p.mz, p.intensity)).ToList();

        [TestMethod()]
        public void TheRepresentativeComesFirstAndTheRestKeepTheirOrder() {
            var a = new Ms2SpectrumListItem("A", "", false, Peaks((100, 1)));
            var b = new Ms2SpectrumListItem("B", "", false, Peaks((100, 1)));
            var rep = new Ms2SpectrumListItem("Rep", "", true, Peaks((100, 1)));
            var c = new Ms2SpectrumListItem("C", "", false, Peaks((100, 1)));

            var arranged = Ms2SpectrumList.Arrange([a, b, rep, c], showEmpty: false);

            CollectionAssert.AreEqual(new[] { "Rep", "A", "B", "C" }, arranged.Select(item => item.Title).ToArray());
        }

        [TestMethod()]
        public void SpectraWithoutPeaksAreHiddenUnlessAsked() {
            var a = new Ms2SpectrumListItem("A", "", false, Peaks((100, 1)));
            var empty = new Ms2SpectrumListItem("Empty", "", false, []);
            var noSpectrum = new Ms2SpectrumListItem("Null", "", false, null);
            var rep = new Ms2SpectrumListItem("Rep", "", true, Peaks((100, 1)));

            CollectionAssert.AreEqual(new[] { "Rep", "A" }, Ms2SpectrumList.Arrange([a, empty, noSpectrum, rep], showEmpty: false).Select(item => item.Title).ToArray());
            CollectionAssert.AreEqual(new[] { "Rep", "A", "Empty", "Null" }, Ms2SpectrumList.Arrange([a, empty, noSpectrum, rep], showEmpty: true).Select(item => item.Title).ToArray());
        }

        [TestMethod()]
        public void TheMassRangeCoversEverySpectrum() {
            var spectra = new[] { new MsSpectrum(Peaks((150, 1), (300, 2))), null, new MsSpectrum([]), new MsSpectrum(Peaks((80, 5), (200, 1))) };

            Assert.AreEqual((80d, 300d), Ms2SpectrumList.GetMassRange(spectra));
            Assert.AreEqual((0d, 1d), Ms2SpectrumList.GetMassRange([null, new MsSpectrum([])]));
            Assert.AreEqual((99.5d, 100.5d), Ms2SpectrumList.GetMassRange([new MsSpectrum(Peaks((100, 1)))]));
        }

        [TestMethod()]
        public void TheIntensityRangeCoversTheSpectrum() {
            Assert.AreEqual((50d, 200d), Ms2SpectrumList.GetIntensityRange(new MsSpectrum(Peaks((200, 50), (100, 200), (300, 120)))));
            Assert.AreEqual((0d, 1d), Ms2SpectrumList.GetIntensityRange(new MsSpectrum([])));
            Assert.AreEqual((0d, 1d), Ms2SpectrumList.GetIntensityRange(null));
        }

        [DataTestMethod]
        [DataRow("Relative", "Relative")]
        [DataRow("Absolute", "Absolute")]
        [DataRow("Log10", "Log10")]
        [DataRow("Sqrt", "Sqrt")]
        [DataRow(" absolute ", "Absolute")]
        public void TheAxisLabelsOfTheMainViewAreUnderstood(string label, string expected) {
            Assert.IsTrue(Ms2SpectrumList.TryParseAxisType(label, out var type));
            Assert.AreEqual(expected, type.ToString());
        }

        [DataTestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("Percentile")]
        [DataRow("7")]
        public void UnknownAxisLabelsAreIgnored(string? label) {
            Assert.IsFalse(Ms2SpectrumList.TryParseAxisType(label, out _));
        }

        [TestMethod()]
        public void TheAxisTitlesMatchTheMainView() {
            Assert.AreEqual("Relative abundance", Ms2SpectrumList.GetAxisTitle(Ms2SpectrumAxisType.Relative));
            Assert.AreEqual("Absolute abundance", Ms2SpectrumList.GetAxisTitle(Ms2SpectrumAxisType.Absolute));
            Assert.AreEqual("Relative abundance (log10)", Ms2SpectrumList.GetAxisTitle(Ms2SpectrumAxisType.Log10));
            Assert.AreEqual("Relative abundance (^1/2)", Ms2SpectrumList.GetAxisTitle(Ms2SpectrumAxisType.Sqrt));
        }

        [TestMethod()]
        public void AxesLeaveRoomForThePeakLabels() {
            var horizontal = Ms2SpectrumListViewModel.CreateHorizontalAxis((100d, 900d));
            var horizontalMargin = (ConstantMargin)horizontal.ChartMargin;
            Assert.AreEqual(40d, horizontalMargin.Lower, "Room for the label of the leftmost peak.");
            Assert.AreEqual(40d, horizontalMargin.Upper, "Room for the label of the rightmost peak.");

            foreach (var type in new[] { Ms2SpectrumAxisType.Relative, Ms2SpectrumAxisType.Absolute, Ms2SpectrumAxisType.Log10, Ms2SpectrumAxisType.Sqrt }) {
                var vertical = (BaseAxisManager<double>)Ms2SpectrumListViewModel.CreateVerticalAxis(type, new MsSpectrum(Peaks((100, 20), (200, 5000))));
                var verticalMargin = (ConstantMargin)vertical.ChartMargin;
                Assert.AreEqual(0d, verticalMargin.Lower, type.ToString());
                Assert.AreEqual(30d, verticalMargin.Upper, $"Room above the base peak for its label ({type}).");
            }
        }

        [TestMethod()]
        public void EachAxisTypeGetsItsKindOfAxis() {
            var spectrum = new MsSpectrum(Peaks((100, 20), (200, 5000)));

            var relative = Ms2SpectrumListViewModel.CreateVerticalAxis(Ms2SpectrumAxisType.Relative, spectrum);
            Assert.IsInstanceOfType(relative, typeof(ContinuousAxisManager<double>));
            Assert.AreEqual(LabelType.Percent, ((ContinuousAxisManager<double>)relative).LabelType);
            Assert.AreEqual(0d, relative.Range.Minimum.Value, "Peaks stand on zero.");

            var absolute = Ms2SpectrumListViewModel.CreateVerticalAxis(Ms2SpectrumAxisType.Absolute, spectrum);
            Assert.AreEqual(LabelType.Standard, ((ContinuousAxisManager<double>)absolute).LabelType);
            Assert.AreEqual(5000d, ((ContinuousAxisManager<double>)absolute).InitialRange.Maximum.Value, 1e-9);

            Assert.IsInstanceOfType(Ms2SpectrumListViewModel.CreateVerticalAxis(Ms2SpectrumAxisType.Log10, spectrum), typeof(LogScaleAxisManager<double>));
            Assert.IsInstanceOfType(Ms2SpectrumListViewModel.CreateVerticalAxis(Ms2SpectrumAxisType.Sqrt, spectrum), typeof(SqrtAxisManager));
            Assert.IsInstanceOfType(Ms2SpectrumListViewModel.CreateVerticalAxis(Ms2SpectrumAxisType.Log10, null), typeof(LogScaleAxisManager<double>), "An empty spectrum still gets an axis.");
        }

        [TestMethod()]
        public async Task TheAxisTypeFollowsTheMainViewAndCanBeChangedInTheWindow() {
            var target = new ReactivePropertySlim<string?>("spot");
            var mainAxis = new ReactivePropertySlim<string?>("Absolute");
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>([new Ms2SpectrumListItem("A", "", true, Peaks((120, 4), (130, 8)))]),
                Observable.Return<MsSpectrum?>(null),
                mainAxis);
            using var vm = new Ms2SpectrumListViewModel(model);
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 1);

            Assert.AreEqual(Ms2SpectrumAxisType.Absolute, vm.AxisType.Value, "The window opens with the axis of the main view.");
            Assert.AreEqual(Ms2SpectrumAxisType.Absolute, vm.Tiles.Value[0].AxisType);
            Assert.AreEqual("Absolute abundance", vm.Tiles.Value[0].VerticalTitle);

            vm.AxisType.Value = Ms2SpectrumAxisType.Log10;
            Assert.AreEqual("Relative abundance (log10)", vm.Tiles.Value[0].VerticalTitle);
            Assert.IsInstanceOfType(vm.Tiles.Value[0].VerticalAxis, typeof(LogScaleAxisManager<double>));

            mainAxis.Value = "Sqrt";
            Assert.AreEqual(Ms2SpectrumAxisType.Sqrt, vm.AxisType.Value, "Changing the main view changes the window too.");
            Assert.IsInstanceOfType(vm.Tiles.Value[0].VerticalAxis, typeof(SqrtAxisManager));

            mainAxis.Value = "Unknown";
            Assert.AreEqual(Ms2SpectrumAxisType.Sqrt, vm.AxisType.Value);
            CollectionAssert.AreEqual(new[] { Ms2SpectrumAxisType.Relative, Ms2SpectrumAxisType.Absolute, Ms2SpectrumAxisType.Log10, Ms2SpectrumAxisType.Sqrt }, vm.AxisTypes.ToArray());
        }

        [TestMethod()]
        public void AlignedSamplesAreMarkedByTheRepresentativeFile() {
            var items = Ms2SpectrumList.FromAlignedSamples(
                [
                    new AlignedSampleMs2(0, "QC_01", "QC", Peaks((100, 1), (120, 2)), collisionEnergy: 35d),
                    new AlignedSampleMs2(1, "Sample_01", "", Peaks((100, 1))),
                    new AlignedSampleMs2(2, "Blank_01", "Blank", null, collisionEnergy: 35d),
                ],
                representativeFileId: 1);

            CollectionAssert.AreEqual(new[] { "QC_01", "Sample_01", "Blank_01" }, items.Select(item => item.Title).ToArray());
            CollectionAssert.AreEqual(new[] { false, true, false }, items.Select(item => item.IsRepresentative).ToArray());
            CollectionAssert.AreEqual(new[] { "Class: QC, 2 peaks", "1 peak", "Class: Blank, no MS2" }, items.Select(item => item.Detail).ToArray());
            // The collision energy is kept apart from the detail, for every sample with MS2; "n/a" when the raw data did not record it.
            CollectionAssert.AreEqual(new[] { "CE 35 eV", "CE n/a", null }, items.Select(item => item.CollisionEnergy).ToArray());
            CollectionAssert.AreEqual(new[] { true, true, false }, items.Select(item => item.HasSpectrum).ToArray());
            Assert.AreEqual("2 of 3 samples have an MS2 spectrum.", Ms2SpectrumList.Summarize(items.ToList(), "samples"));
        }

        [TestMethod()]
        public void ASampleWithMs2CanBeMadeTheRepresentativeFromItsTile() {
            var items = Ms2SpectrumList.FromAlignedSamples([
                new AlignedSampleMs2(5, "QC_1", "QC", Peaks((100, 1))),
                new AlignedSampleMs2(7, "QC_2", "QC", Peaks((100, 1))),
                new AlignedSampleMs2(9, "QC_3", "QC", null),
            ], representativeFileId: 5);
            var made = new List<int>();
            var tiles = items.Select(item => Tile(item, id => { made.Add(id); return Task.CompletedTask; })).ToArray();
            Assert.IsTrue(tiles.All(tile => tile.CanSetRepresentative));
            Assert.IsFalse(tiles[0].SetAsRepresentativeCommand.CanExecute(null), "QC_1 is the representative already");
            Assert.IsTrue(tiles[1].SetAsRepresentativeCommand.CanExecute(null));
            Assert.IsFalse(tiles[2].SetAsRepresentativeCommand.CanExecute(null), "QC_3 has no MS2 to stand for the spot");
            tiles[1].SetAsRepresentativeCommand.Execute(null);
            CollectionAssert.AreEqual(new[] { 7 }, made, "by the sample's analysis file");

            Assert.IsFalse(Tile(items[1], null).CanSetRepresentative, "not where the method does not offer it, such as GC-MS");
            var scan = Ms2SpectrumList.FromAlignedSamples([new AlignedSampleMs2(1, "x", "", Peaks((100, 1)))], 0)[0];
            Assert.IsFalse(Tile(new Ms2SpectrumListItem("Scan 1", "", false, scan.Spectrum.Spectrum), _ => Task.CompletedTask).CanSetRepresentative, "a scan is not a sample");

            static Ms2SpectrumListTileViewModel Tile(Ms2SpectrumListItem item, Func<int, Task>? set) {
                return new Ms2SpectrumListTileViewModel(item, (100d, 200d), Ms2SpectrumListViewModel.CreateHorizontalAxis((100d, 200d)),
                    Ms2SpectrumListViewModel.CreateVerticalAxis(Ms2SpectrumAxisType.Relative, item.Spectrum), Ms2SpectrumListViewModel.CreateVerticalAxis(Ms2SpectrumAxisType.Relative, null),
                    null, Ms2SpectrumAxisType.Relative, "Relative abundance", setRepresentative: set);
            }
        }

        [TestMethod()]
        public void EachSampleIsLabeledWithHowItsFileWasAcquired() {
            var items = Ms2SpectrumList.FromAlignedSamples([
                new AlignedSampleMs2(1, "QC_DIA", "QC", Peaks((100, 1)), acquisitionType: AcquisitionType.SWATH),
                new AlignedSampleMs2(2, "QC", "QC", Peaks((100, 1)), acquisitionType: AcquisitionType.DDA),
                new AlignedSampleMs2(3, "Unset", "QC", Peaks((100, 1)), acquisitionType: AcquisitionType.None),
                new AlignedSampleMs2(4, "Unknown", "QC", Peaks((100, 1))),
            ], representativeFileId: 1);
            CollectionAssert.AreEqual(new[] { "SWATH", "DDA", null, null }, items.Select(item => item.Acquisition).ToArray());

            var tile = new Ms2SpectrumListTileViewModel(items[0], (100d, 200d), Ms2SpectrumListViewModel.CreateHorizontalAxis((100d, 200d)),
                Ms2SpectrumListViewModel.CreateVerticalAxis(Ms2SpectrumAxisType.Relative, items[0].Spectrum), Ms2SpectrumListViewModel.CreateVerticalAxis(Ms2SpectrumAxisType.Relative, null),
                null, Ms2SpectrumAxisType.Relative, "Relative abundance");
            Assert.AreEqual("SWATH", tile.Acquisition);
        }

        [TestMethod()]
        public void TheMainViewsLabelTheFileShownWithHowItWasAcquired() {
            var dda = CompMs.App.Msdial.Model.DataObj.Tests.AnalysisFileBeanModelTestHelper.Create();
            dda.AcquisitionType = AcquisitionType.DDA;
            var swath = CompMs.App.Msdial.Model.DataObj.Tests.AnalysisFileBeanModelTestHelper.Create();
            swath.AcquisitionType = AcquisitionType.SWATH;
            var shown = new ReactivePropertySlim<AnalysisFileBeanModel?>(dda);
            using var label = Ms2SpectrumList.ObserveAcquisition(shown).ToReadOnlyReactivePropertySlim();
            Assert.AreEqual("DDA", label.Value);

            shown.Value = swath;
            Assert.AreEqual("SWATH", label.Value, "The label follows the file shown.");
            swath.AcquisitionType = AcquisitionType.AIF;
            Assert.AreEqual("AIF", label.Value, "and its properties as they are changed.");
            dda.AcquisitionType = AcquisitionType.SWATH;
            Assert.AreEqual("AIF", label.Value, "A file no longer shown is not followed.");
            swath.AcquisitionType = AcquisitionType.None;
            Assert.IsNull(label.Value);
            shown.Value = null;
            Assert.IsNull(label.Value);
        }

        [TestMethod()]
        public void TheCollisionEnergyOfASampleIsThatOfItsRepresentativeScan() {
            var scanToCe = new Dictionary<int, double> { [12] = 40d, [10] = 20d, [11] = 30d };

            Assert.AreEqual(30d, Ms2SpectrumList.GetCollisionEnergy(11, scanToCe));
            Assert.AreEqual(20d, Ms2SpectrumList.GetCollisionEnergy(-1, scanToCe), "Without the representative scan, the first scan is used.");
            Assert.IsNull(Ms2SpectrumList.GetCollisionEnergy(10, new Dictionary<int, double>()));
            Assert.IsNull(Ms2SpectrumList.GetCollisionEnergy(10, null), "A gap-filled peak has no MS2 scans.");
        }

        [TestMethod()]
        public void PeakScansAreDescribedByTimePrecursorAndCollisionEnergy() {
            var items = Ms2SpectrumList.FromPeakScans(
                [
                    new PeakMs2Scan(10, 35d, 5.1234, 760.5851, Peaks((184.07, 100))),
                    new PeakMs2Scan(12, 0d, null, null, null),
                    new PeakMs2Scan(14, -42d, null, null, null),
                ],
                representativeScanId: 10);

            CollectionAssert.AreEqual(new[] { "Scan 10", "Scan 12", "Scan 14" }, items.Select(item => item.Title).ToArray());
            Assert.AreEqual("RT 5.123 min, Precursor m/z 760.5851, 1 peak", items[0].Detail);
            Assert.AreEqual("no MS2", items[1].Detail);
            CollectionAssert.AreEqual(new[] { "CE 35 eV", "CE 0 eV", "CE -42 eV" }, items.Select(item => item.CollisionEnergy).ToArray(), "Energies are shown as recorded, below zero too.");
            CollectionAssert.AreEqual(new[] { true, false, false }, items.Select(item => item.IsRepresentative).ToArray());
        }

        [TestMethod()]
        public void AnEnergyOf0IsShownOnlyWhereTheRawDataRecordsEnergies() {
            // A Shimadzu targeted method stepping through 0, 5 and 10 eV records 0 for the first.
            var stepped = Ms2SpectrumList.FromPeakScans(
                [new PeakMs2Scan(1, 0d, null, null, Peaks((100, 1))), new PeakMs2Scan(2, 5d, null, null, Peaks((100, 1))), new PeakMs2Scan(3, 10d, null, null, Peaks((100, 1)))],
                representativeScanId: 1);
            CollectionAssert.AreEqual(new[] { "CE 0 eV", "CE 5 eV", "CE 10 eV" }, stepped.Select(item => item.CollisionEnergy).ToArray());

            // Raw data that records no energy holds 0 for every scan.
            var unrecorded = Ms2SpectrumList.FromPeakScans(
                [new PeakMs2Scan(1, 0d, null, null, Peaks((100, 1))), new PeakMs2Scan(2, 0d, null, null, Peaks((100, 1)))],
                representativeScanId: 1);
            CollectionAssert.AreEqual(new[] { "CE n/a", "CE n/a" }, unrecorded.Select(item => item.CollisionEnergy).ToArray());

            var samples = Ms2SpectrumList.FromAlignedSamples(
                [new AlignedSampleMs2(0, "A", "", Peaks((100, 1)), 0d), new AlignedSampleMs2(1, "B", "", Peaks((100, 1)), 5d)],
                representativeFileId: 0);
            CollectionAssert.AreEqual(new[] { "CE 0 eV", "CE 5 eV" }, samples.Select(item => item.CollisionEnergy).ToArray());
        }

        [TestMethod()]
        public async Task TheListFollowsTheSelectedSpot() {
            var target = new ReactivePropertySlim<string?>(null);
            var reference = new ReactivePropertySlim<MsSpectrum?>(null);
            var loaded = new List<string>();
            Task<IReadOnlyList<Ms2SpectrumListItem>> Load(string t) {
                lock (loaded) { loaded.Add(t); }
                IReadOnlyList<Ms2SpectrumListItem> items = t == "spot1"
                    ? [new Ms2SpectrumListItem("S1", "", false, Peaks((100, 1))), new Ms2SpectrumListItem("S2", "", true, Peaks((300, 1))), new Ms2SpectrumListItem("S3", "", false, [])]
                    : [new Ms2SpectrumListItem("T1", "", true, Peaks((50, 1)))];
                return Task.FromResult(items);
            }
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => $"Header {t}", Load, reference);

            Assert.AreEqual(0, model.VisibleItems.Value.Count);
            Assert.AreEqual("No spot is selected.", model.Header.Value);

            target.Value = "spot1";
            await WaitUntilAsync(() => !model.IsLoading.Value && model.Items.Value.Count == 3);
            Assert.AreEqual("Header spot1", model.Header.Value);
            CollectionAssert.AreEqual(new[] { "S2", "S1" }, model.VisibleItems.Value.Select(item => item.Title).ToArray());
            Assert.AreEqual("2 of 3 samples have an MS2 spectrum.", model.Summary.Value);
            Assert.AreEqual((100d, 300d), model.MassRange.Value);

            model.ShowEmpty.Value = true;
            CollectionAssert.AreEqual(new[] { "S2", "S1", "S3" }, model.VisibleItems.Value.Select(item => item.Title).ToArray());

            reference.Value = new MsSpectrum(Peaks((40, 1), (500, 1)));
            Assert.IsTrue(model.HasReference.Value);
            Assert.AreEqual(Ms2SpectrumReferenceMode.Panel, model.ReferenceMode.Value, "The reference is drawn once, on its own, unless asked otherwise.");
            Assert.AreEqual((40d, 500d), model.MassRange.Value);
            model.ReferenceMode.Value = Ms2SpectrumReferenceMode.Mirror;
            Assert.AreEqual((40d, 500d), model.MassRange.Value, "The reference is drawn either way, so the range covers it.");

            target.Value = "spot2";
            await WaitUntilAsync(() => !model.IsLoading.Value && model.Items.Value.Count == 1);
            Assert.AreEqual("Header spot2", model.Header.Value);
            CollectionAssert.AreEqual(new[] { "T1" }, model.VisibleItems.Value.Select(item => item.Title).ToArray());

            target.Value = null;
            await WaitUntilAsync(() => model.Items.Value.Count == 0);
            Assert.AreEqual(0, model.VisibleItems.Value.Count);
            CollectionAssert.AreEqual(new[] { "spot1", "spot2" }, loaded);
        }

        [TestMethod()]
        public async Task AFailedReadIsReportedAndTheNextSpotStillLoads() {
            var target = new ReactivePropertySlim<string?>(null);
            Task<IReadOnlyList<Ms2SpectrumListItem>> Load(string t) {
                if (t == "broken") {
                    throw new InvalidOperationException("no dcl");
                }
                return Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>([new Ms2SpectrumListItem("OK", "", true, Peaks((100, 1)))]);
            }
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t, Load, Observable.Return<MsSpectrum?>(null));

            target.Value = "broken";
            await WaitUntilAsync(() => model.Error.Value is not null);
            StringAssert.Contains(model.Error.Value, "no dcl");
            Assert.AreEqual(0, model.Items.Value.Count);

            target.Value = "fine";
            await WaitUntilAsync(() => model.Items.Value.Count == 1);
            Assert.IsNull(model.Error.Value);
        }

        [TestMethod()]
        public async Task TheViewModelMirrorsTheReferenceOnlyWhenAsked() {
            var target = new ReactivePropertySlim<string?>("spot");
            var reference = new ReactivePropertySlim<MsSpectrum?>(new MsSpectrum(Peaks((100, 10), (150, 5))));
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>([new Ms2SpectrumListItem("A", "", false, Peaks((120, 4), (130, 8))), new Ms2SpectrumListItem("Rep", "", true, Peaks((110, 2)))]),
                reference);
            using var vm = new Ms2SpectrumListViewModel(model);
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 2);

            CollectionAssert.AreEqual(new[] { "Rep", "A" }, vm.Tiles.Value.Select(tile => tile.Title).ToArray());
            Assert.IsTrue(vm.Tiles.Value.All(tile => tile.ReferencePeaks.Count == 0));
            // Each tile has an m/z axis of its own, so that laying out one does not redraw the others, but they zoom together.
            var axes = vm.Tiles.Value.Select(tile => (ContinuousAxisManager<double>)tile.HorizontalAxis).ToList();
            Assert.AreNotSame(axes[0], axes[1]);
            foreach (var axis in axes) {
                // As each chart lays out its axis when shown: the whole range for its width, then a reset to it.
                axis.Recalculate(400d);
                axis.Reset();
            }
            axes[0].Focus(new AxisRange(115d, 125d));
            Assert.AreEqual(115d, axes[1].Range.Minimum.Value, 1e-9, "Zooming one tile zooms the others.");
            Assert.AreEqual(125d, axes[1].Range.Maximum.Value, 1e-9);
            axes[1].Reset();
            Assert.AreEqual(axes[0].InitialRange.Minimum.Value, axes[0].Range.Minimum.Value, 1e-9, "Returning one to the whole range returns the others.");
            Assert.AreEqual(axes[0].InitialRange.Maximum.Value, axes[0].Range.Maximum.Value, 1e-9);
            CollectionAssert.AreEqual(new[] { 4d, 8d }, vm.Tiles.Value[1].Peaks.Select(p => p.Intensity).ToArray());
            Assert.AreEqual(0d, vm.Tiles.Value[0].VerticalAxis.Range.Minimum.Value);
            Assert.AreNotSame(vm.Tiles.Value[0].VerticalAxis, vm.Tiles.Value[1].VerticalAxis, "Each spectrum is scaled to its own intensities.");

            Assert.IsTrue(vm.Tiles.Value.All(tile => !tile.IsMirrored));

            Assert.AreEqual("Reference", vm.ReferenceTile.Value?.Title, "By default the reference is drawn once, ahead of the spectra.");
            CollectionAssert.AreEqual(new[] { "Reference", "Rep", "A" }, vm.DisplayedTiles.Value.Select(tile => tile.Title).ToArray());

            vm.ReferenceMode.Value = Ms2SpectrumReferenceMode.Mirror;
            Assert.IsNull(vm.ReferenceTile.Value);
            Assert.IsTrue(vm.Tiles.Value.All(tile => tile.IsMirrored));
            // The reference is drawn downward in its own pane, so its values stay positive and the m/z axis stays at the baseline of both.
            CollectionAssert.AreEqual(new[] { 10d, 5d }, vm.Tiles.Value[0].ReferencePeaks.Select(p => p.Intensity).ToArray());
            Assert.AreEqual(0d, vm.Tiles.Value[0].VerticalAxis.Range.Minimum.Value);
            Assert.AreEqual(0d, vm.Tiles.Value[0].ReferenceVerticalAxis.Range.Minimum.Value);
            Assert.AreNotSame(vm.Tiles.Value[0].VerticalAxis, vm.Tiles.Value[0].ReferenceVerticalAxis);

            reference.Value = null;
            Assert.IsFalse(vm.HasReference.Value);
            Assert.IsTrue(vm.Tiles.Value.All(tile => !tile.IsMirrored && tile.ReferencePeaks.Count == 0));
        }

        [TestMethod()]
        public void ThreeTilesShareARowAndFollowTheWidthOfTheWindow() {
            var (width, height) = Ms2SpectrumListViewModel.GetTileSize(1600d);
            Assert.IsTrue(3 * (width + Ms2SpectrumListViewModel.TileSpacing) <= 1600d, "Three tiles fit in a row.");
            Assert.IsTrue(4 * (width + Ms2SpectrumListViewModel.TileSpacing) > 1600d, "and fill it.");
            Assert.AreEqual(Math.Round(width * Ms2SpectrumListViewModel.TileAspectRatio), height, "The height follows the width.");

            var (mirroredWidth, mirroredHeight) = Ms2SpectrumListViewModel.GetTileSize(1600d, mirrored: true);
            Assert.AreEqual(width, mirroredWidth, "A mirrored tile keeps its place in the row,");
            Assert.IsTrue(mirroredHeight >= 1.5d * height, "and is taller, as its two panes share the height.");

            var (wider, _) = Ms2SpectrumListViewModel.GetTileSize(2400d);
            Assert.IsTrue(wider > width, "A wider window draws larger tiles.");

            Assert.AreEqual(3, Ms2SpectrumListViewModel.FitColumns(1600d));
            Assert.AreEqual(3, Ms2SpectrumListViewModel.FitColumns(4000d), "A row holds three tiles at most.");
            Assert.AreEqual(2, Ms2SpectrumListViewModel.FitColumns(700d), "A narrow window holds fewer tiles in a row rather than cutting them off.");
            Assert.AreEqual(1, Ms2SpectrumListViewModel.FitColumns(100d));
            var (narrow, _) = Ms2SpectrumListViewModel.GetTileSize(200d);
            Assert.IsTrue(narrow + Ms2SpectrumListViewModel.TileSpacing <= 200d, "Even one tile fits in a very narrow window.");
        }

        [TestMethod()]
        public void TheTileSizeSliderSetsHowManyTilesARowHolds() {
            var (three, _) = Ms2SpectrumListViewModel.GetTileSize(1600d, columns: 3);
            var (two, _) = Ms2SpectrumListViewModel.GetTileSize(1600d, columns: 2);
            var (one, oneHeight) = Ms2SpectrumListViewModel.GetTileSize(1600d, columns: 1);
            Assert.IsTrue(one > two && two > three, "Fewer tiles in a row are larger.");
            Assert.IsTrue(2 * (two + Ms2SpectrumListViewModel.TileSpacing) <= 1600d, "Two tiles still fit in a row.");
            Assert.IsTrue(one + Ms2SpectrumListViewModel.TileSpacing <= 1600d && one + Ms2SpectrumListViewModel.TileSpacing > 1590d, "One tile fills the row.");
            Assert.AreEqual(Math.Round(one * Ms2SpectrumListViewModel.TileAspectRatio), oneHeight, "A large tile keeps its proportions.");

            Assert.AreEqual(5, Ms2SpectrumListViewModel.FitColumns(1800d, 5), "Smaller tiles share a wide row.");
            Assert.AreEqual(3, Ms2SpectrumListViewModel.FitColumns(1000d, 5), "but never get narrower than the least width.");
            Assert.AreEqual(Ms2SpectrumListViewModel.MaximumColumns, Ms2SpectrumListViewModel.FitColumns(8000d, 99));
            Assert.AreEqual(1, Ms2SpectrumListViewModel.FitColumns(1600d, 0));
        }

        [TestMethod()]
        public async Task SpectraCanBeGroupedByTheClassOfTheirSamples() {
            var target = new ReactivePropertySlim<string?>("spot");
            var reference = new ReactivePropertySlim<MsSpectrum?>(new MsSpectrum(Peaks((100, 10))));
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>(Ms2SpectrumList.FromAlignedSamples(
                    [
                        new AlignedSampleMs2(0, "QC_01", "QC", Peaks((100, 1))),
                        new AlignedSampleMs2(1, "A_01", "A", Peaks((100, 1))),
                        new AlignedSampleMs2(2, "QC_02", "QC", Peaks((100, 1))),
                        new AlignedSampleMs2(3, "B_01", "B", Peaks((100, 1))),
                        new AlignedSampleMs2(4, "A_02", "A", Peaks((100, 1))),
                    ],
                    representativeFileId: 1)),
                reference);
            using var vm = new Ms2SpectrumListViewModel(model);
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 5);

            Assert.IsTrue(vm.CanGroupByClass.Value);
            Assert.AreEqual(1, vm.Groups.Value.Count, "Not grouped unless asked.");
            Assert.IsFalse(vm.Groups.Value[0].HasHeading);
            CollectionAssert.AreEqual(new[] { "Reference", "A_01", "QC_01", "QC_02", "B_01", "A_02" }, vm.Groups.Value[0].Tiles.Select(t => t.Title).ToArray());

            vm.GroupByClass.Value = true;
            // The class of the representative comes first, the reference on its own ahead of them all.
            CollectionAssert.AreEqual(new[] { "Reference", "A (2)", "QC (2)", "B (1)" }, vm.Groups.Value.Select(g => g.Heading).ToArray());
            CollectionAssert.AreEqual(new[] { "A_01", "A_02" }, vm.Groups.Value[1].Tiles.Select(t => t.Title).ToArray());
            CollectionAssert.AreEqual(new[] { "Reference", "A_01", "A_02", "QC_01", "QC_02", "B_01" }, vm.DisplayedTiles.Value.Select(t => t.Title).ToArray());

            // The arrows of the enlarged view step through the tiles as they are drawn.
            vm.EnlargeCommand.Execute(vm.DisplayedTiles.Value[2]);
            vm.ShowNextCommand.Execute();
            Assert.AreEqual("QC_01", vm.EnlargedTile.Value?.Title);
            Assert.AreEqual("4 / 6", vm.EnlargedPosition.Value);
            vm.CloseEnlargedCommand.Execute();

            // Mirrored under the spectra, the reference has no group of its own.
            vm.ReferenceMode.Value = Ms2SpectrumReferenceMode.Mirror;
            CollectionAssert.AreEqual(new[] { "A (2)", "QC (2)", "B (1)" }, vm.Groups.Value.Select(g => g.Heading).ToArray());

            // The view draws the groups in rows: a heading band, then as many tiles as a row holds.
            vm.TileColumns.Value = 1;
            CollectionAssert.AreEqual(new[] { "A:heading", "A:A_01", "A:A_02", "QC:heading", "QC:QC_01", "QC:QC_02", "B:heading", "B:B_01" },
                vm.Rows.Value.Select(r => $"{r.Group.Name}:{(r.IsHeading ? "heading" : string.Join(",", r.Tiles.Select(t => t.Title)))}").ToArray());
            CollectionAssert.AreEqual(new[] { false, false, true, false, false, true, false, true }, vm.Rows.Value.Select(r => r.IsLast).ToArray(), "The last row of a group closes its frame.");
        }

        [TestMethod()]
        public async Task TheTilesAreCutIntoRowsAsWideAsTheList() {
            var target = new ReactivePropertySlim<string?>("spot");
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>(Enumerable.Range(1, 7).Select(i => new Ms2SpectrumListItem($"S{i}", "", i == 1, Peaks((100, 1)))).ToList()),
                Observable.Return<MsSpectrum?>(null));
            using var vm = new Ms2SpectrumListViewModel(model);
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 7);
            var tiles = vm.Tiles.Value;

            // Before the view is laid out, a row holds the tiles the slider asks for.
            CollectionAssert.AreEqual(new[] { 3, 3, 1 }, vm.Rows.Value.Select(r => r.Tiles.Count).ToArray());
            Assert.IsTrue(vm.Rows.Value.All(r => !r.IsHeading && !r.IsFramed), "Not grouped, the list has no headings or frames.");

            vm.TileColumns.Value = 5;
            vm.AvailableWidth.Value = 1600d;
            CollectionAssert.AreEqual(new[] { 5, 2 }, vm.Rows.Value.Select(r => r.Tiles.Count).ToArray());
            vm.AvailableWidth.Value = 700d;
            CollectionAssert.AreEqual(new[] { 2, 2, 2, 1 }, vm.Rows.Value.Select(r => r.Tiles.Count).ToArray(), "A narrow list holds fewer in a row.");

            Assert.AreSame(tiles, vm.Tiles.Value, "Cutting the rows again keeps the tiles, and so their zoom.");
            CollectionAssert.AreEqual(tiles.ToArray(), vm.Rows.Value.SelectMany(r => r.Tiles).ToArray());
        }

        [TestMethod()]
        public async Task EveryMirroredTileHasAReferenceAxisOfItsOwn() {
            var target = new ReactivePropertySlim<string?>("spot");
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>(Enumerable.Range(1, 3).Select(i => new Ms2SpectrumListItem($"S{i}", "", i == 1, Peaks((100, 1)))).ToList()),
                Observable.Return<MsSpectrum?>(new MsSpectrum(Peaks((100, 1)))));
            using var vm = new Ms2SpectrumListViewModel(model);
            vm.ReferenceMode.Value = Ms2SpectrumReferenceMode.Mirror;
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 3);

            // A chart resets its axes as it is laid out; one shared by every tile redrew them all at each reset.
            Assert.AreEqual(3, vm.Tiles.Value.Select(t => t.ReferenceVerticalAxis).Distinct().Count());
        }

        [TestMethod()]
        public void SpectraWithoutAClassAreGroupedTogether() {
            var items = new[] {
                new Ms2SpectrumListItem("S1", "", true, Peaks((100, 1)), group: "QC"),
                new Ms2SpectrumListItem("S2", "", false, Peaks((100, 1)), group: null),
                new Ms2SpectrumListItem("S3", "", false, Peaks((100, 1)), group: ""),
            };
            var groups = Ms2SpectrumList.Group(items, item => item.Group, byClass: true);
            CollectionAssert.AreEqual(new[] { "QC", Ms2SpectrumList.NoClass }, groups.Select(g => g.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "S2", "S3" }, groups[1].Items.Select(item => item.Title).ToArray());
            Assert.AreEqual(0, Ms2SpectrumList.Group(Array.Empty<Ms2SpectrumListItem>(), item => item.Group, byClass: true).Count);
        }

        [TestMethod()]
        public async Task TheScansOfAPeakCannotBeGroupedByClass() {
            var target = new ReactivePropertySlim<string?>("peak");
            using var model = Ms2SpectrumListModel.Create("title", "scans", target, t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>([new Ms2SpectrumListItem("Scan 1", "", true, Peaks((100, 1)))]),
                Observable.Return<MsSpectrum?>(null));
            using var vm = new Ms2SpectrumListViewModel(model);
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 1);
            Assert.IsFalse(vm.CanGroupByClass.Value);
            Assert.IsNull(vm.ReferenceTile.Value, "There is no reference to draw.");
        }

        [TestMethod()]
        public async Task AReferenceCandidateCanBeChosenInTheWindow() {
            var target = new ReactivePropertySlim<string?>("spot");
            var first = new ReferedReference(null, new MsScanMatchResult { Name = "PC 34:1", TotalScore = .9f }, null);
            var second = new ReferedReference(null, new MsScanMatchResult { Name = "PE 36:2", TotalScore = .7f }, null);
            var candidates = new ReactivePropertySlim<IReadOnlyList<ReferedReference>>([first, second]);
            var selected = new ReactivePropertySlim<ReferedReference?>(first);
            // The reference follows the chosen candidate, as the main window's reference does.
            var reference = selected.Select(c => c == second ? new MsSpectrum(Peaks((200, 1))) : new MsSpectrum(Peaks((100, 1))));
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>([new Ms2SpectrumListItem("Rep", "", true, Peaks((150, 1)))]),
                reference, null, candidates, selected);
            using var vm = new Ms2SpectrumListViewModel(model);
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 1);

            Assert.IsTrue(vm.HasCandidates.Value);
            CollectionAssert.AreEqual(new[] { first, second }, vm.Candidates.Value.ToArray());
            Assert.AreEqual("PC 34:1", vm.ReferenceTile.Value?.Title);
            Assert.IsTrue(vm.ReferenceTile.Value!.IsReference);

            vm.SelectedCandidate.Value = second;
            Assert.AreSame(second, selected.Value, "The choice is shared with the main window.");
            Assert.AreEqual("PE 36:2", vm.ReferenceTile.Value?.Title);
            CollectionAssert.AreEqual(new[] { 200d }, vm.ReferenceTile.Value!.Peaks.Select(p => p.Mass).ToArray());

            candidates.Value = [];
            Assert.IsFalse(vm.HasCandidates.Value);
        }

        [TestMethod()]
        public void SpectraAreScoredAgainstTheReferenceAsAnAnnotationIs() {
            var reference = new MsSpectrum(Peaks((100, 100), (150, 50), (200, 20)));
            var measured = new MsSpectrum(Peaks((100, 100), (150, 50), (200, 20)));
            var same = Ms2SpectrumSimilarity.Calculate(measured, reference, .025d);
            Assert.IsNotNull(same);
            // The same numbers as an annotation shows: the square roots of the scores MS-DIAL stores. For a spectrum
            // with few peaks they stay a little under 1 even for a perfect match.
            var scan = new MSScanProperty { Spectrum = measured.Spectrum };
            var library = new MSScanProperty { Spectrum = reference.Spectrum };
            Assert.AreEqual(Math.Sqrt(CompMs.Common.Algorithm.Scoring.MsScanMatching.GetWeightedDotProduct(scan, library, .025d, 0d, double.MaxValue)), same!.DotProduct, 1e-9);
            Assert.AreEqual(Math.Sqrt(CompMs.Common.Algorithm.Scoring.MsScanMatching.GetReverseDotProduct(scan, library, .025d, 0d, double.MaxValue)), same.ReverseDotProduct, 1e-9);
            Assert.IsTrue(same.DotProduct > .95d);
            Assert.AreEqual(1d, same.MatchedPeaksRatio, 1e-6);

            // Extra peaks lower the dot product, but not the reverse dot product, which looks at the reference's peaks only.
            var extra = Ms2SpectrumSimilarity.Calculate(new MsSpectrum(Peaks((100, 100), (150, 50), (200, 20), (300, 90))), reference, .025d)!;
            Assert.IsTrue(extra.DotProduct < same.DotProduct - .1d);
            Assert.AreEqual(same.ReverseDotProduct, extra.ReverseDotProduct, .01d);

            var third = Ms2SpectrumSimilarity.Calculate(new MsSpectrum(Peaks((100, 100), (260, 50))), reference, .025d)!;
            Assert.AreEqual(1d / 3d, third.MatchedPeaksRatio, 1e-6);

            Assert.IsNull(Ms2SpectrumSimilarity.Calculate(new MsSpectrum([]), reference, .025d), "No peaks, no score.");
            Assert.IsNull(Ms2SpectrumSimilarity.Calculate(new MsSpectrum(Peaks((100, 1))), null, .025d));
        }

        [TestMethod()]
        public void ScoresAreShownAsMsDialShowsThem() {
            Assert.AreEqual("Dot 945  Rev 969  Matched 83%", new Ms2SpectrumSimilarity(.9454d, .9686d, 5d / 6d).Describe(), "The products times 1000, the share in percent.");
            Assert.AreEqual("Dot 0  Rev 0  Matched 0%", new Ms2SpectrumSimilarity(0d, 0d, 0d).Describe());

            // Colored by the dot product: green from 800, amber from 600, red below.
            Assert.AreEqual("High", Ms2SpectrumListTileViewModel.GetScoreLevel(.8d));
            Assert.AreEqual("Medium", Ms2SpectrumListTileViewModel.GetScoreLevel(.799d));
            Assert.AreEqual("Medium", Ms2SpectrumListTileViewModel.GetScoreLevel(.6d));
            Assert.AreEqual("Low", Ms2SpectrumListTileViewModel.GetScoreLevel(.599d));
        }

        [TestMethod()]
        public async Task EveryTileShowsItsScoresAgainstTheReference() {
            var target = new ReactivePropertySlim<string?>("spot");
            var reference = new ReactivePropertySlim<MsSpectrum?>(new MsSpectrum(Peaks((100, 100), (150, 50), (200, 20))));
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>([
                    new Ms2SpectrumListItem("Rep", "", true, Peaks((100, 100), (150, 50), (200, 20))),
                    new Ms2SpectrumListItem("Empty", "", false, null),
                ]),
                reference,
                ms2Tolerance: Observable.Return<double?>(.025d));
            using var vm = new Ms2SpectrumListViewModel(model);
            vm.ShowEmpty.Value = true;
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 2);

            var expected = Ms2SpectrumSimilarity.Calculate(vm.Tiles.Value[0].Item.Spectrum, reference.Value, .025d)!.Describe();
            Assert.AreEqual(expected, vm.Tiles.Value[0].ScoreText);
            StringAssert.EndsWith(vm.Tiles.Value[0].ScoreText, "Matched 100%");
            Assert.AreEqual("High", vm.Tiles.Value[0].ScoreLevel);
            Assert.IsNull(vm.Tiles.Value[1].ScoreText, "A sample without MS2 has no score.");
            Assert.IsNull(vm.Tiles.Value[1].ScoreLevel);
            Assert.IsNull(vm.ReferenceTile.Value?.ScoreText, "The reference is not scored against itself.");

            reference.Value = null;
            Assert.IsTrue(vm.Tiles.Value.All(t => t.ScoreText is null), "Without a reference, no scores.");
        }

        [TestMethod()]
        public async Task TilesAreScoredWithTheToleranceOfTheChosenCandidatesAnnotator() {
            // Two databases searched with their own MS2 tolerance, neither the project's default of 0.025 Da.
            var searchers = new CompoundSearcherCollection([
                new CompoundSearcher(new ToleranceOnlyQueryFactory("Wide", .1f), new NoRefer()),
                new CompoundSearcher(new ToleranceOnlyQueryFactory("Narrow", .01f), new NoRefer()),
            ]);
            var container = new MsScanMatchResultContainer();
            container.AddResults([
                new MsScanMatchResult { Name = "PC 34:1", AnnotatorID = "Wide", TotalScore = 1f, Source = SourceType.MspDB, },
                new MsScanMatchResult { Name = "PE 36:2", AnnotatorID = "Narrow", TotalScore = .9f, Source = SourceType.MspDB, },
                new MsScanMatchResult { Name = "PS 36:1", AnnotatorID = "Unknown", TotalScore = .8f, Source = SourceType.MspDB, },
            ]);
            var spot = new ReactivePropertySlim<MsScanMatchResultContainerModel?>(new MsScanMatchResultContainerModel(container));
            using var candidates = new MatchResultCandidatesModel(spot, new NoRefer());
            // Every peak 0.05 Da off the reference: matched within 0.1 Da, not within 0.01 or 0.025 Da.
            var reference = Observable.Return<MsSpectrum?>(new MsSpectrum(Peaks((100, 100), (150, 50))));
            using var model = Ms2SpectrumListModel.Create("title", "samples", spot.Select(s => s is null ? null : "spot"), t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>([new Ms2SpectrumListItem("Rep", "", true, Peaks((100.05, 100), (150.05, 50)))]),
                reference, null, candidates, candidates.GetCandidatesMs2Tolerance(searchers));
            using var vm = new Ms2SpectrumListViewModel(model);
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 1);

            Assert.AreEqual("PC 34:1", candidates.SelectedCandidate.Value?.MatchResult.Name);
            Assert.AreEqual(.1d, model.Ms2Tolerance.Value!.Value, 1e-6, "The annotated candidate's database gives the tolerance.");
            StringAssert.EndsWith(vm.Tiles.Value[0].ScoreText, "Matched 100%");

            candidates.SelectedCandidate.Value = candidates.Candidates.Value.Single(c => c.MatchResult.Name == "PE 36:2");
            await WaitUntilAsync(() => model.Ms2Tolerance.Value is double t && Math.Abs(t - .01d) < 1e-6);
            StringAssert.EndsWith(vm.Tiles.Value[0].ScoreText, "Matched 0%", "Another candidate is scored with its own database's tolerance.");

            candidates.SelectedCandidate.Value = candidates.Candidates.Value.Single(c => c.MatchResult.Name == "PS 36:1");
            await WaitUntilAsync(() => model.Ms2Tolerance.Value is null);
            Assert.IsNull(vm.Tiles.Value[0].ScoreText, "No scores for a candidate whose database is not known.");
        }

        [TestMethod()]
        public async Task WithoutAToleranceTheTilesShowNoScores() {
            // As in GC-MS, whose EI spectra are scored differently from what the list could show.
            var target = new ReactivePropertySlim<string?>("spot");
            var reference = Observable.Return<MsSpectrum?>(new MsSpectrum(Peaks((100, 100), (150, 50))));
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>([new Ms2SpectrumListItem("Rep", "", true, Peaks((100, 100), (150, 50)))]),
                reference);
            using var vm = new Ms2SpectrumListViewModel(model);
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 1);

            Assert.IsNull(model.Ms2Tolerance.Value);
            Assert.IsNull(vm.Tiles.Value[0].ScoreText);
            Assert.IsNull(vm.Tiles.Value[0].ScoreLevel);
        }

        private sealed class ToleranceOnlyQueryFactory(string annotatorId, float ms2Tolerance) : IAnnotationQueryFactory<MsScanMatchResult>
        {
            public string AnnotatorId { get; } = annotatorId;
            public int Priority => 0;
            public MsRefSearchParameterBase PrepareParameter() => new MsRefSearchParameterBase { Ms2Tolerance = ms2Tolerance, };
            public IAnnotationQuery<MsScanMatchResult> Create(IMSIonProperty property, IMSScanProperty scan, IReadOnlyList<RawPeakElement> spectrum, IonFeatureCharacter ionFeature, MsRefSearchParameterBase parameter) => throw new NotSupportedException();
            public IMatchResultEvaluator<MsScanMatchResult> CreateEvaluator() => throw new NotSupportedException();
        }

        private sealed class NoRefer : IMatchResultRefer<MoleculeMsReference?, MsScanMatchResult?>
        {
            public string Key => string.Empty;
            public MoleculeMsReference? Refer(MsScanMatchResult? result) => null;
        }

        [TestMethod()]
        public async Task TilesShowTheCollisionEnergyApart() {
            var target = new ReactivePropertySlim<string?>("spot");
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>(Ms2SpectrumList.FromAlignedSamples(
                    [
                        new AlignedSampleMs2(0, "QC_01", "QC", Peaks((100, 1)), collisionEnergy: 20d),
                        new AlignedSampleMs2(1, "QC_02", "QC", Peaks((100, 1))),
                        new AlignedSampleMs2(2, "Blank_01", "Blank", null),
                    ],
                    representativeFileId: 0)),
                Observable.Return<MsSpectrum?>(null));
            using var vm = new Ms2SpectrumListViewModel(model);
            vm.ShowEmpty.Value = true;
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 3);

            CollectionAssert.AreEqual(new[] { "CE 20 eV", "CE n/a", null }, vm.Tiles.Value.Select(tile => tile.CollisionEnergy).ToArray());
            CollectionAssert.AreEqual(new[] { true, false, false }, vm.Tiles.Value.Select(tile => tile.IsCollisionEnergyKnown).ToArray());
            Assert.AreEqual("Class: QC, 1 peak", vm.Tiles.Value[0].Detail);
        }

        [TestMethod()]
        public async Task AClickedTileIsEnlargedAndTheArrowsStepThroughTheTiles() {
            var target = new ReactivePropertySlim<string?>("spot1");
            Task<IReadOnlyList<Ms2SpectrumListItem>> Load(string t) => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>(t == "spot1"
                ? [new Ms2SpectrumListItem("A", "", false, Peaks((100, 1))), new Ms2SpectrumListItem("Rep", "", true, Peaks((110, 1))), new Ms2SpectrumListItem("B", "", false, Peaks((120, 1)))]
                : [new Ms2SpectrumListItem("B", "", true, Peaks((130, 1))), new Ms2SpectrumListItem("C", "", false, Peaks((140, 1)))]);
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t, Load, Observable.Return<MsSpectrum?>(null));
            using var vm = new Ms2SpectrumListViewModel(model);
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 3);

            Assert.IsFalse(vm.IsEnlarged.Value);
            Assert.IsFalse(vm.ShowNextCommand.CanExecute(), "The arrows do nothing while the tiles are shown.");

            vm.EnlargeCommand.Execute(vm.Tiles.Value[1]);
            Assert.IsTrue(vm.IsEnlarged.Value);
            Assert.AreEqual("A", vm.EnlargedTile.Value?.Title);
            Assert.AreEqual("2 / 3", vm.EnlargedPosition.Value);

            vm.ShowNextCommand.Execute();
            Assert.AreEqual("B", vm.EnlargedTile.Value?.Title);
            Assert.AreEqual("3 / 3", vm.EnlargedPosition.Value);
            vm.ShowNextCommand.Execute();
            Assert.AreEqual("Rep", vm.EnlargedTile.Value?.Title, "Stepping past the last tile wraps around to the first.");
            vm.ShowPreviousCommand.Execute();
            Assert.AreEqual("B", vm.EnlargedTile.Value?.Title);

            // The enlarged chart draws the same spectrum on axes of its own, laid out for its larger size.
            Assert.AreEqual("B", vm.EnlargedChart.Value?.Title);
            Assert.AreNotSame(vm.EnlargedTile.Value!.HorizontalAxis, vm.EnlargedChart.Value!.HorizontalAxis);
            Assert.AreNotSame(vm.EnlargedTile.Value.VerticalAxis, vm.EnlargedChart.Value.VerticalAxis);
            CollectionAssert.AreEqual(vm.EnlargedTile.Value.Peaks, vm.EnlargedChart.Value.Peaks);

            // A change made here keeps the same spectrum enlarged.
            vm.AxisType.Value = Ms2SpectrumAxisType.Absolute;
            Assert.AreEqual("B", vm.EnlargedTile.Value?.Title);
            Assert.AreSame(vm.Tiles.Value[2], vm.EnlargedTile.Value);

            vm.CloseEnlargedCommand.Execute();
            Assert.IsFalse(vm.IsEnlarged.Value);
            Assert.IsNull(vm.EnlargedChart.Value);
            Assert.AreEqual(string.Empty, vm.EnlargedPosition.Value);

            // Selecting another spot always brings back the tiles, though the same sample is listed there.
            vm.EnlargeCommand.Execute(vm.Tiles.Value[2]);
            target.Value = "spot2";
            await WaitUntilAsync(() => !vm.IsLoading.Value && vm.Tiles.Value.Count == 2);
            Assert.IsTrue(vm.Tiles.Value.Any(tile => tile.Title == "B"));
            Assert.IsFalse(vm.IsEnlarged.Value);
            Assert.IsNull(vm.EnlargedChart.Value);
        }

        [TestMethod()]
        public async Task TheEnlargedChartStartsFromTheZoomOfTheTilesAndHandsItsOwnBack() {
            var target = new ReactivePropertySlim<string?>("spot1");
            Task<IReadOnlyList<Ms2SpectrumListItem>> Load(string t) => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>(
                [new Ms2SpectrumListItem("Rep", "", true, Peaks((100, 1), (300, 1))), new Ms2SpectrumListItem("A", "", false, Peaks((150, 1), (250, 1)))]);
            using var model = Ms2SpectrumListModel.Create("title", "samples", target, t => t, Load, Observable.Return<MsSpectrum?>(null));
            using var vm = new Ms2SpectrumListViewModel(model);
            await WaitUntilAsync(() => vm.Tiles.Value.Count == 2);
            ContinuousAxisManager<double> Axis(Ms2SpectrumListTileViewModel tile) => (ContinuousAxisManager<double>)tile.HorizontalAxis;
            // As a chart lays out its axis when it is shown: the whole range for its width, then a reset to it.
            void LayOut(ContinuousAxisManager<double> axis, double width) {
                axis.Recalculate(width);
                axis.Reset();
            }
            void AssertRange(double min, double max, ContinuousAxisManager<double> axis, string message) {
                Assert.AreEqual(min, axis.Range.Minimum.Value, 1e-6, message);
                Assert.AreEqual(max, axis.Range.Maximum.Value, 1e-6, message);
            }
            foreach (var tile in vm.Tiles.Value) {
                LayOut(Axis(tile), 400d);
            }

            // Zoomed in the tiles, the enlarged chart shows the same m/z, even after it lays itself out.
            Axis(vm.Tiles.Value[0]).Focus(new AxisRange(140d, 260d));
            vm.EnlargeCommand.Execute(vm.Tiles.Value[1]);
            var enlarged = (ContinuousAxisManager<double>)vm.EnlargedChart.Value!.HorizontalAxis;
            LayOut(enlarged, 1500d);
            AssertRange(140d, 260d, enlarged, "The enlarged chart starts from the zoom of the tiles.");

            // Zooming the enlarged chart leaves the hidden tiles until it is closed, then zooms them alike.
            enlarged.Focus(new AxisRange(180d, 220d));
            AssertRange(140d, 260d, Axis(vm.Tiles.Value[0]), "The tiles are not redrawn while hidden.");
            vm.CloseEnlargedCommand.Execute();
            foreach (var tile in vm.Tiles.Value) {
                AssertRange(180d, 220d, Axis(tile), "Closing hands the zoom to the tiles.");
            }

            // Stepping on keeps the zoom; returning to the whole range there returns the tiles too.
            vm.EnlargeCommand.Execute(vm.Tiles.Value[0]);
            LayOut((ContinuousAxisManager<double>)vm.EnlargedChart.Value!.HorizontalAxis, 1500d);
            vm.ShowNextCommand.Execute();
            enlarged = (ContinuousAxisManager<double>)vm.EnlargedChart.Value!.HorizontalAxis;
            LayOut(enlarged, 1500d);
            AssertRange(180d, 220d, enlarged, "The next spectrum shows the same m/z.");
            enlarged.Reset();
            vm.CloseEnlargedCommand.Execute();
            foreach (var tile in vm.Tiles.Value) {
                Assert.AreEqual(Axis(tile).InitialRange.Minimum.Value, Axis(tile).Range.Minimum.Value, 1e-6, "Returned to the whole range.");
                Assert.AreEqual(Axis(tile).InitialRange.Maximum.Value, Axis(tile).Range.Maximum.Value, 1e-6);
            }

            // A zoom left in the enlarged chart is dropped when another spot is selected.
            vm.EnlargeCommand.Execute(vm.Tiles.Value[0]);
            ((ContinuousAxisManager<double>)vm.EnlargedChart.Value!.HorizontalAxis).Focus(new AxisRange(180d, 220d));
            target.Value = "spot2";
            await WaitUntilAsync(() => !vm.IsLoading.Value && vm.Tiles.Value.Count == 2);
            Assert.IsFalse(vm.IsEnlarged.Value);
            foreach (var tile in vm.Tiles.Value) {
                LayOut(Axis(tile), 400d);
                Assert.AreEqual(Axis(tile).InitialRange.Minimum.Value, Axis(tile).Range.Minimum.Value, 1e-6, "The next spot's tiles show their whole range.");
            }
        }

        [TestMethod()]
        public async Task EveryMs2ScanOfThePeakIsRead() {
            var spectra = Enumerable.Range(0, 5).Select(i => new RawSpectrum
            {
                Index = i,
                MsLevel = i == 0 ? 1 : 2,
                ScanStartTime = 5d + i * .01d,
                Precursor = new RawPrecursorIon { SelectedIonMz = 500d },
                Spectrum = [new RawPeakElement { Mz = 100d + i, Intensity = 10d }, new RawPeakElement { Mz = 600d, Intensity = 5d }],
            }).ToList();
            var parameter = new ParameterBase { MS2DataType = MSDataType.Centroid, RemoveAfterPrecursor = false };
            using var loader = new MultiMsmsRawSpectrumLoader(new StubProvider(spectra), parameter);
            var feature = new ChromatogramPeakFeature
            {
                Mass = 500d,
                MS2RawSpectrumID = 3,
                MS2RawSpectrumID2CE = new Dictionary<int, double> { [3] = 20d, [1] = 35d, [42] = 20d },
            };
            var peak = new ChromatogramPeakFeatureModel(feature);

            var items = await loader.LoadMs2SpectrumListAsync(peak);

            CollectionAssert.AreEqual(new[] { "Scan 1", "Scan 3", "Scan 42" }, items.Select(item => item.Title).ToArray());
            CollectionAssert.AreEqual(new[] { false, true, false }, items.Select(item => item.IsRepresentative).ToArray());
            CollectionAssert.AreEqual(new[] { 101d, 600d }, items[0].Spectrum.Spectrum.Select(p => p.Mass).ToArray());
            Assert.AreEqual("RT 5.010 min, Precursor m/z 500.0000, 2 peaks", items[0].Detail);
            Assert.AreEqual("CE 35 eV", items[0].CollisionEnergy);
            Assert.IsFalse(items[2].HasSpectrum, "A scan the raw data does not have is listed with no spectrum.");

            parameter.RemoveAfterPrecursor = true;
            parameter.KeptIsotopeRange = 5f;
            items = await loader.LoadMs2SpectrumListAsync(peak);
            CollectionAssert.AreEqual(new[] { 101d }, items[0].Spectrum.Spectrum.Select(p => p.Mass).ToArray());

            Assert.AreEqual(0, (await loader.LoadMs2SpectrumListAsync(new ChromatogramPeakFeatureModel(new ChromatogramPeakFeature()))).Count);
        }

        private static async Task WaitUntilAsync(Func<bool> condition) {
            var watch = Stopwatch.StartNew();
            while (!condition()) {
                if (watch.Elapsed > TimeSpan.FromSeconds(10)) {
                    Assert.Fail("Timed out.");
                }
                await Task.Delay(10).ConfigureAwait(false);
            }
        }

        private sealed class StubProvider : IDataProvider
        {
            private readonly ReadOnlyCollection<RawSpectrum> _spectra;

            public StubProvider(List<RawSpectrum> spectra) {
                _spectra = spectra.AsReadOnly();
            }

            public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => _spectra;
            public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => _spectra.Where(s => s.MsLevel == 1).ToList().AsReadOnly();
            public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => _spectra.Where(s => s.MsLevel == level).ToList().AsReadOnly();
            public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.FromResult(LoadMsSpectrums());
            public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.FromResult(LoadMs1Spectrums());
            public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.FromResult(LoadMsNSpectrums(level));
        }
    }
}
