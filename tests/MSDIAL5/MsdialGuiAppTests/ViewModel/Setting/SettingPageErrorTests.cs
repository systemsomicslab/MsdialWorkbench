using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

/// <summary>
/// "Next" waits while the page has an error. A box whose error the page does not count is run with the last number that
/// could be read, although the box shows something else.
/// </summary>
[TestClass]
public class SettingPageErrorTests
{
    [TestMethod]
    public void AnUnusableNumberOfIsotopesIsAnErrorOfTheDataCollectionPage() {
        var parameter = new MsdialLcmsParameter();
        var model = new DataCollectionSettingModel(parameter, new PeakPickBaseParameterModel(parameter.PeakPickBaseParam), new AnalysisFileBean[0], ProcessOption.All);
        using var viewModel = new DataCollectionSettingViewModel(model, Observable.Return(true));

        AssertCounted(viewModel.MaxIsotopesDetectedInMs1Spectrum, viewModel.ObserveHasErrors, "0", "ten", string.Empty);
    }

    [TestMethod]
    public void AnUnusableRangeIsAnErrorOfTheDataCollectionPageAndTheRangeTypedAfterItIsStored() {
        var parameter = new MsdialLcImMsParameter();
        var model = new DataCollectionSettingModel(parameter, new PeakPickBaseParameterModel(parameter.PeakPickBaseParam), new AnalysisFileBean[0], ProcessOption.All);
        using var viewModel = new DataCollectionSettingViewModel(model, Observable.Return(true));

        foreach (var range in viewModel.DataCollectionRangeSettings) {
            AssertCounted(range!.Begin, viewModel.ObserveHasErrors, "ten", "-3", string.Empty);
            AssertCounted(range.End, viewModel.ObserveHasErrors, "ten", "-3", string.Empty);
            range.Begin.Value = "2";
            range.End.Value = "30";
        }
        var retentionTime = viewModel.DataCollectionRangeSettings[0]!;
        AssertCounted(retentionTime.AccumulatedRange, viewModel.ObserveHasErrors, "ten", "0", string.Empty);
        retentionTime.AccumulatedRange.Value = "0.4";

        Assert.IsTrue(model.TryCommit());
        Assert.AreEqual((2f, 30f), (parameter.RetentionTimeBegin, parameter.RetentionTimeEnd));
        Assert.AreEqual((2f, 30f), (parameter.DriftTimeBegin, parameter.DriftTimeEnd));
        Assert.AreEqual((2f, 30f), (parameter.MassRangeBegin, parameter.MassRangeEnd));
        Assert.AreEqual((2f, 30f), (parameter.Ms2MassRangeBegin, parameter.Ms2MassRangeEnd));
        Assert.AreEqual(0.4f, parameter.AccumulatedRtRange);
    }

    /// <summary>The accumulated range is 0 where it is not used, which its box, not shown there, would refuse.</summary>
    [TestMethod]
    public void TheAccumulatedRangeIsNoErrorWhereItIsNotUsed() {
        var parameter = new MsdialLcmsParameter();
        var model = new DataCollectionSettingModel(parameter, new PeakPickBaseParameterModel(parameter.PeakPickBaseParam), new AnalysisFileBean[0], ProcessOption.All);
        using var viewModel = new DataCollectionSettingViewModel(model, Observable.Return(true));

        Assert.IsTrue(viewModel.DataCollectionRangeSettings[0]!.AccumulatedRange.HasErrors);
        Assert.IsFalse(viewModel.ObserveHasErrors.Value);
    }

    [TestMethod]
    public void AnUnusableShareOfOneGroupIsAnErrorOfTheGcmsAlignmentPage() {
        var files = new List<AnalysisFileBean>
        {
            new AnalysisFileBean { AnalysisFileId = 0, AnalysisFileName = "file0", },
            new AnalysisFileBean { AnalysisFileId = 1, AnalysisFileName = "file1", },
        };
        var model = new GcmsAlignmentParameterSettingModel(new MsdialGcmsParameter(), DateTime.Now, new AnalysisFileBeanModelCollection(files),
            new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), files), ProcessOption.All, new MessageBroker());
        using var viewModel = new GcmsAlignmentParameterSettingViewModel(model, Observable.Return(true));

        AssertCounted(viewModel.NPercentDetectedInOneGroup, viewModel.ObserveHasErrors, "101", "half", string.Empty);
    }

    private static void AssertCounted(ReactiveProperty<string> box, ReadOnlyReactivePropertySlim<bool> pageHasErrors, params string[] unusable) {
        var usable = box.Value;
        Assert.IsFalse(pageHasErrors.Value);
        foreach (var text in unusable) {
            box.Value = text;
            Assert.IsTrue(box.HasErrors, $"'{text}' is marked in its box");
            Assert.IsTrue(pageHasErrors.Value, $"'{text}' is an error of the page");
            box.Value = usable;
            Assert.IsFalse(pageHasErrors.Value);
        }
    }
}
