using CompMs.App.Msdial.Model.Chart;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Loader;
using CompMs.App.Msdial.Model.Search;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Interfaces;
using CompMs.Graphics.Design;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Export;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.ViewModel.Chart.Tests;

/// <summary>
/// The samples offered for the upper MS2 spectrum of an alignment spot (Rep. vs. Ref.): those with MS2 first, the
/// representative sample at their head, and those without MS2 set apart.
/// </summary>
[TestClass]
public class Ms2FileChoicesTests
{
    [TestInitialize]
    public void Setup() {
        TestApplication.Ensure();
    }

    [TestMethod]
    public void ASampleHasMs2WhenItsPeakHoldsAnMs2Scan() {
        var peaks = new[]
        {
            Peak(0, new Dictionary<int, double> { [10] = 35d }),
            Peak(1, null), // gap-filled
            Peak(2, new Dictionary<int, double>()), // detected, no MS2 scan in the peak
        };

        var acquisition = SpotMs2Acquisition.Of(2, peaks);

        Assert.IsTrue(acquisition.HasMs2(0));
        Assert.IsFalse(acquisition.HasMs2(1), "a gap-filled peak has no MS2");
        Assert.IsFalse(acquisition.HasMs2(2));
        Assert.AreEqual(2, acquisition.RepresentativeFileId);
    }

    [TestMethod]
    public void TheMs2SpectrumModelTellsWhichSamplesOfTheSelectedSpotHaveMs2() {
        var files = new AnalysisFileBeanModelCollection(new[]
        {
            new AnalysisFileBean { AnalysisFileId = 0, AnalysisFileName = "A" },
            new AnalysisFileBean { AnalysisFileId = 1, AnalysisFileName = "B" },
        });
        var target = new ReactivePropertySlim<AlignmentSpotPropertyModel?>(null);
        var loader = new AlignmentSpotSpectraLoader(files, new NoReferenceLoader(), new CompoundSearcherCollection([]), files);
        var hue = new ChartHueItem(nameof(SpectrumPeak.SpectrumComment), new ConstantBrushMapper(Brushes.Blue));
        using var model = new AlignmentMs2SpectrumModel(
            target,
            Observable.Return<MsScanMatchResult?>(null),
            files,
            new PropertySelector<SpectrumPeak, double>(peak => peak.Mass),
            new PropertySelector<SpectrumPeak, double>(peak => peak.Intensity),
            hue,
            hue,
            new GraphLabels("Representative vs. Reference", "m/z", "Relative abundance", nameof(SpectrumPeak.Mass), nameof(SpectrumPeak.Intensity)),
            Observable.Never<ISpectraExporter>(),
            Observable.Never<ISpectraExporter>(),
            null,
            loader);
        var told = new List<SpotMs2Acquisition?>();
        using var subscription = model.Ms2Acquisition.Subscribe(acquisition => { lock (told) { told.Add(acquisition); } });

        target.Value = new AlignmentSpotPropertyModel(new AlignmentSpotProperty
        {
            RepresentativeFileID = 1,
            AlignedPeakProperties = new List<AlignmentChromPeakFeature>
            {
                new AlignmentChromPeakFeature { FileID = 0, MS2RawSpectrumID2CE = null! },
                new AlignmentChromPeakFeature { FileID = 1, MS2RawSpectrumID2CE = new Dictionary<int, double> { [5] = 30d } },
            },
        });

        Assert.IsTrue(SpinWait.SpinUntil(() => { lock (told) { return told.LastOrDefault() is not null; } }, TimeSpan.FromSeconds(10)), "told once the aligned peaks load");
        var last = told.Last()!;
        Assert.IsFalse(last.HasMs2(0));
        Assert.IsTrue(last.HasMs2(1));
        Assert.AreEqual(1, last.RepresentativeFileId);
    }

    private sealed class NoReferenceLoader : IMsSpectrumLoader<MsScanMatchResult>
    {
        public IObservable<IMSScanProperty?> LoadScanAsObservable(MsScanMatchResult target) => Observable.Return<IMSScanProperty?>(null);
    }

    [TestMethod]
    public void TheSamplesWithMs2ComeFirstTheRepresentativeAtTheirHeadAndTheOthersAreSetApart() {
        var shown = OnDispatcher(() => {
            var choices = Choices("A", "B", "C", "D");
            choices.Apply(new SpotMs2Acquisition(representativeFileId: 2, fileIdsWithMs2: new[] { 1, 2 }));
            return choices;
        }, Describe);

        CollectionAssert.AreEqual(new[] { "MS2 acquired: C*, B", "No MS2: A, D" }, shown);
    }

    [TestMethod]
    public void WhatIsToldOffTheUiThreadIsAppliedOnItTheLatestWinning() {
        var dispatcher = Application.Current.Dispatcher;
        var choices = dispatcher.Invoke(() => Choices("A", "B", "C"));

        // As the aligned peaks of two spots in a row load on a worker thread.
        choices.Tell(new SpotMs2Acquisition(0, new[] { 0 }));
        choices.Tell(new SpotMs2Acquisition(2, new[] { 1, 2 }));
        TestApplication.WaitForBackgroundWork();
        var shown = dispatcher.Invoke(() => Describe(choices), DispatcherPriority.ContextIdle);

        CollectionAssert.AreEqual(new[] { "MS2 acquired: C*, B", "No MS2: A" }, shown);
    }

    [TestMethod]
    public void ASampleWithMs2CanBeMadeTheRepresentativeFromItsRightClickMenu() {
        var files = Files("A", "B", "C");
        var made = new List<AnalysisFileBeanModel>();
        var choices = dispatcherInvoke(() => {
            var c = new Ms2FileChoices(files, new ReactivePropertySlim<AnalysisFileBeanModel?>(files[0]), file => { made.Add(file); return Task.CompletedTask; });
            c.Apply(new SpotMs2Acquisition(0, new[] { 0, 1 }));
            return c;
        });

        Assert.IsTrue(choices.CanSetRepresentative);
        Assert.IsFalse(choices.Items[0].SetAsRepresentativeCommand.CanExecute(null), "A is the representative already");
        Assert.IsTrue(choices.Items[1].SetAsRepresentativeCommand.CanExecute(null));
        Assert.IsFalse(choices.Items[2].SetAsRepresentativeCommand.CanExecute(null), "C has no MS2 to stand for the spot");
        choices.Items[1].SetAsRepresentativeCommand.Execute(null);
        CollectionAssert.AreEqual(new[] { files[1] }, made);

        var notOffered = dispatcherInvoke(() => Choices("A", "B"));
        Assert.IsFalse(notOffered.CanSetRepresentative, "a method that does not offer it, such as GC-MS");
        Assert.IsFalse(notOffered.Items[1].SetAsRepresentativeCommand.CanExecute(null));

        static T dispatcherInvoke<T>(Func<T> func) => Application.Current.Dispatcher.Invoke(func);
    }

    [TestMethod]
    public void EverySampleIsOfferedWithoutASpotAndSetApartWhenNoSampleOfTheSpotHasMs2() {
        var shown = OnDispatcher(() => {
            var choices = Choices("A", "B", "C");
            choices.Apply(new SpotMs2Acquisition(0, new[] { 1 }));
            choices.Apply(null);
            return choices;
        }, Describe);
        CollectionAssert.AreEqual(new[] { "MS2 acquired: A, B, C" }, shown, "no spot is selected");

        shown = OnDispatcher(() => {
            var choices = Choices("A", "B", "C");
            choices.Apply(new SpotMs2Acquisition(1, Array.Empty<int>()));
            return choices;
        }, Describe);
        CollectionAssert.AreEqual(new[] { "No MS2: A, B, C" }, shown, "the representative B is not marked: it has no MS2 to stand for the spot");
    }

    [TestMethod]
    public void ARepresentativeWithoutMs2IsNotMarked() {
        var shown = OnDispatcher(() => {
            var choices = Choices("A", "B", "C");
            choices.Apply(new SpotMs2Acquisition(1, new[] { 0, 2 }));
            return choices;
        }, Describe);
        CollectionAssert.AreEqual(new[] { "MS2 acquired: A, C", "No MS2: B" }, shown);
    }

    [TestMethod]
    public void WhereSpectraAreNotMs2EverySampleIsOfferedUngroupedWithItsRepresentative() {
        // The EI spectra of GC-MS: no peak holds an MS2 scan.
        var shown = OnDispatcher(() => {
            var choices = new Ms2FileChoices(Files("A", "B", "C"), new ReactivePropertySlim<AnalysisFileBeanModel?>(), splitByMs2: false);
            choices.Apply(new SpotMs2Acquisition(1, Array.Empty<int>()));
            return choices;
        }, choices => (Grouped: choices.View.Groups is not null,
            Items: string.Join(", ", choices.View.Cast<Ms2FileChoice>().Select(item => item.File.AnalysisFileName + (item.IsRepresentative ? "*" : string.Empty) + (item.HasMs2 ? string.Empty : "(set apart)")))));
        Assert.AreEqual((false, "B*, A, C"), shown);
    }

    [TestMethod]
    public void TheChosenSampleStaysChosenAndDrawnWhenItMovesInTheList() {
        var dispatcher = Application.Current.Dispatcher;
        var (choices, comboBox, selectedFile, told) = dispatcher.Invoke(() => {
            var abc = Files("A", "B", "C");
            var selected = new ReactivePropertySlim<AnalysisFileBeanModel?>(abc[0]);
            var c = new Ms2FileChoices(abc, selected);
            var values = new List<AnalysisFileBeanModel?>();
            selected.Subscribe(values.Add);
            // As RepRefView binds it: the list's selection is the drawn sample, both ways.
            var box = new ComboBox { ItemsSource = c.View, IsSynchronizedWithCurrentItem = false, };
            box.GroupStyle.Add(new GroupStyle());
            box.SetBinding(Selector.SelectedItemProperty, new Binding(nameof(Ms2FileChoices.Selected)) { Source = c, Mode = BindingMode.TwoWay, });
            c.Apply(new SpotMs2Acquisition(0, new[] { 0, 1 }));
            return (c, box, selected, values);
        });
        TestApplication.WaitForBackgroundWork();
        var files = choices.Items.Select(item => item.File).ToArray();

        // Another spot: its representative B is drawn, and moves to the head of the list.
        dispatcher.Invoke(() => {
            selectedFile.Value = files[1];
            choices.Apply(new SpotMs2Acquisition(1, new[] { 1, 2 }));
        });
        TestApplication.WaitForBackgroundWork();
        Assert.AreSame(files[1], dispatcher.Invoke(() => (comboBox.SelectedItem as Ms2FileChoice)?.File), "the list shows the representative");

        // And another, where B has no MS2: it moves to the other group and stays drawn until another sample is chosen.
        dispatcher.Invoke(() => choices.Apply(new SpotMs2Acquisition(2, new[] { 0, 2 })));
        TestApplication.WaitForBackgroundWork();
        Assert.AreSame(files[1], dispatcher.Invoke(() => (comboBox.SelectedItem as Ms2FileChoice)?.File));

        dispatcher.Invoke(() => comboBox.SelectedItem = choices.Items[2]);
        Assert.AreSame(files[2], dispatcher.Invoke(() => selectedFile.Value), "choosing in the list draws the sample");
        CollectionAssert.DoesNotContain(dispatcher.Invoke(() => told.ToArray()), null, "the drawn sample is never dropped while the list regroups");
    }

    // Live grouping and sorting regroup the view in a dispatcher operation of their own, so the view is read after it ran.
    private static TResult OnDispatcher<TState, TResult>(Func<TState> arrange, Func<TState, TResult> read) {
        var dispatcher = Application.Current.Dispatcher;
        var state = dispatcher.Invoke(arrange);
        TestApplication.WaitForBackgroundWork();
        return dispatcher.Invoke(() => read(state), DispatcherPriority.ContextIdle);
    }

    private static string[] Describe(Ms2FileChoices choices) {
        return choices.View.Groups.Cast<CollectionViewGroup>()
            .Select(group => $"{group.Name}: " + string.Join(", ", group.Items.Cast<Ms2FileChoice>().Select(item => item.File.AnalysisFileName + (item.IsRepresentative ? "*" : string.Empty))))
            .ToArray();
    }

    private static Ms2FileChoices Choices(params string[] names) {
        return new Ms2FileChoices(Files(names), new ReactivePropertySlim<AnalysisFileBeanModel?>());
    }

    private static AnalysisFileBeanModel[] Files(params string[] names) {
        return names.Select((name, i) => new AnalysisFileBeanModel(new AnalysisFileBean { AnalysisFileId = i, AnalysisFileName = name })).ToArray();
    }

    private static AlignmentChromPeakFeatureModel Peak(int fileId, Dictionary<int, double>? ms2) {
        return new AlignmentChromPeakFeatureModel(new AlignmentChromPeakFeature { FileID = fileId, MS2RawSpectrumID2CE = ms2! });
    }
}
