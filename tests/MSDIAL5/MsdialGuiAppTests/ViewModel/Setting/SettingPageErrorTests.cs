using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialGcMsApi.Parameter;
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
