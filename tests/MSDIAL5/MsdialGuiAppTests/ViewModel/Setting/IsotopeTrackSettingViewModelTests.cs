using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

[TestClass]
public class IsotopeTrackSettingViewModelTests
{
    [TestMethod]
    public void TheFullyLabeledReferenceMustBeAnotherFileThanTheUnlabeledOne() {
        var parameter = new MsdialLcmsParameter();
        var model = new IsotopeTrackSettingModel(parameter, Files(3), ProcessOption.All);
        using var viewModel = new IsotopeTrackSettingViewModel(model, Observable.Return(true));
        Assert.IsFalse(viewModel.ObserveHasErrors.Value);

        // Both references are the first file until the user selects them.
        viewModel.SetFullyLabeledReferenceFile.Value = true;
        Assert.IsFalse(viewModel.ObserveHasErrors.Value, "labels are not tracked");
        viewModel.TrackingIsotopeLabels.Value = true;
        Assert.IsTrue(viewModel.ObserveHasErrors.Value);
        StringAssert.Contains(viewModel.Problem.Value, "another file");
        viewModel.FullyLabeledReference.Value = null;
        Assert.IsTrue(viewModel.ObserveHasErrors.Value);
        viewModel.FullyLabeledReference.Value = viewModel.AnalysisFiles[2];
        Assert.IsFalse(viewModel.ObserveHasErrors.Value);
        Assert.IsNull(viewModel.Problem.Value);
        viewModel.NonLabeledReference.Value = viewModel.AnalysisFiles[2];
        Assert.IsTrue(viewModel.ObserveHasErrors.Value);
        viewModel.SetFullyLabeledReferenceFile.Value = false;
        Assert.IsFalse(viewModel.ObserveHasErrors.Value);
        viewModel.NonLabeledReference.Value = null;
        Assert.IsTrue(viewModel.ObserveHasErrors.Value);
    }

    [TestMethod]
    public void WhatThePageAcceptsIsWhatTheAlignmentCanUse() {
        var parameter = new MsdialLcmsParameter();
        var files = Files(3);
        var model = new IsotopeTrackSettingModel(parameter, files, ProcessOption.All)
        {
            TrackingIsotopeLabels = true,
            NonLabeledReference = files[1],
            SetFullyLabeledReferenceFile = true,
            FullyLabeledReference = files[2],
        };
        Assert.IsNull(model.Problem());

        model.Commit();

        var stored = parameter.IsotopeTrackingBaseParam;
        Assert.AreEqual((true, 1, true, 2), (stored.TrackingIsotopeLabels, stored.NonLabeledReferenceID, stored.SetFullyLabeledReferenceFile, stored.FullyLabeledReferenceID));
        Assert.IsNull(stored.Problem(files.Count));
    }

    /// <summary>A result is opened to be read. What an earlier version stored must not keep the user from closing the page.</summary>
    [TestMethod]
    public void AReadOnlyPageHasNoError() {
        var parameter = new MsdialLcmsParameter();
        parameter.IsotopeTrackingBaseParam.TrackingIsotopeLabels = true;
        parameter.IsotopeTrackingBaseParam.SetFullyLabeledReferenceFile = true;
        var model = new IsotopeTrackSettingModel(parameter, Files(3), ProcessOption.PeakSpotting);
        using var viewModel = new IsotopeTrackSettingViewModel(model, Observable.Return(true));

        Assert.IsTrue(viewModel.IsReadOnly);
        Assert.IsFalse(viewModel.ObserveHasErrors.Value);
    }

    private static List<AnalysisFileBean> Files(int count) =>
        Enumerable.Range(0, count).Select(id => new AnalysisFileBean { AnalysisFileId = id, AnalysisFileName = $"file{id}", }).ToList();
}
