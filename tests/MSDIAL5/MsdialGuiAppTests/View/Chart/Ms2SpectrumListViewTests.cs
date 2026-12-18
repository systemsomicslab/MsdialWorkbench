using CompMs.App.Msdial.Model.Chart;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Information;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Chart;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Chart.Tests;

/// <summary>The MS2 spectrum list's XAML on a WPF dispatcher, for what its bindings do that the view model alone cannot show.</summary>
[TestClass]
public class Ms2SpectrumListViewTests
{
    [TestInitialize]
    public void Setup() {
        TestApplication.Ensure();
    }

    [TestMethod]
    public void SelectingAnotherSpotKeepsItsAnnotatedReference() {
        Application.Current.Dispatcher.Invoke(() => {
            var spot = new ReactivePropertySlim<MsScanMatchResultContainerModel?>(Container("PC 34:1", "PE 36:2"));
            using var candidates = new MatchResultCandidatesModel(spot, new NoRefer());
            // The reference follows the chosen candidate, as the main window's reference does.
            var reference = candidates.SelectedCandidate.Select(c => c is null ? null : new MsSpectrum([new SpectrumPeak(100d, 1d)]));
            using var model = Ms2SpectrumListModel.Create("title", "samples", spot.Select(s => s is null ? null : "spot"), t => t,
                _ => Task.FromResult<IReadOnlyList<Ms2SpectrumListItem>>([new Ms2SpectrumListItem("Rep", "", true, [new SpectrumPeak(100d, 1d)])]),
                reference, null, candidates);
            using var vm = new Ms2SpectrumListViewModel(model);
            var view = new Ms2SpectrumListView { DataContext = vm, };
            var picker = (ComboBox)view.FindName("CandidatePicker");
            DoEvents();
            Assert.AreEqual("PC 34:1", ((ReferedReference)picker.SelectedItem).MatchResult.Name);

            // The candidates of the next spot replace the list while the picker still shows those of the last one.
            spot.Value = Container("LPC 18:1", "LPE 18:1");
            DoEvents();
            Assert.AreEqual("LPC 18:1", candidates.SelectedCandidate.Value?.MatchResult.Name, "The main window keeps the annotated reference of the spot.");
            Assert.IsTrue(model.HasReference.Value, "The list draws it too.");
            Assert.AreSame(candidates.SelectedCandidate.Value, picker.SelectedItem, "The picker shows it.");

            picker.SelectedItem = picker.Items.Cast<ReferedReference>().Single(c => c.MatchResult.Name == "LPE 18:1");
            DoEvents();
            Assert.AreEqual("LPE 18:1", candidates.SelectedCandidate.Value?.MatchResult.Name, "A candidate picked here is shown in the main window too.");

            spot.Value = null;
            DoEvents();
            Assert.IsNull(candidates.SelectedCandidate.Value);
            spot.Value = Container("PC 34:1", "PE 36:2");
            DoEvents();
            Assert.AreEqual("PC 34:1", candidates.SelectedCandidate.Value?.MatchResult.Name, "A spot selected after none gets its annotated reference.");
            Assert.AreSame(candidates.SelectedCandidate.Value, picker.SelectedItem);
        });
    }

    /// <summary>The match results of a spot, the first the representative.</summary>
    private static MsScanMatchResultContainerModel Container(params string[] names) {
        var container = new MsScanMatchResultContainer();
        container.AddResults(names.Select((name, i) => new MsScanMatchResult { Name = name, TotalScore = 1f - .1f * i, Source = SourceType.MspDB, }));
        return new MsScanMatchResultContainerModel(container);
    }

    private static void DoEvents() {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new DispatcherOperationCallback(f => {
            ((DispatcherFrame)f).Continue = false;
            return null;
        }), frame);
        Dispatcher.PushFrame(frame);
    }

    private sealed class NoRefer : IMatchResultRefer<MoleculeMsReference?, MsScanMatchResult?>
    {
        public string Key => string.Empty;
        public MoleculeMsReference? Refer(MsScanMatchResult? result) => null;
    }
}
