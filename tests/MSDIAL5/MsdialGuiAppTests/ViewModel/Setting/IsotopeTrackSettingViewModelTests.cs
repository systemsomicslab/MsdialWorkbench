using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcMsApi.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;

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

    /// <summary>That switch is on the page before this one, so "Run" waits until one of the two is off.</summary>
    [TestMethod]
    public void AnAlignmentOfReferenceMatchedPeaksOnlyCannotTrackLabels() {
        var files = Files(3);
        var parameter = new MsdialLcmsParameter();
        parameter.ProjectParam.ProjectFolderPath = Path.GetTempPath();
        var model = new MethodSettingModel(ProcessOption.All,
            new AnalysisFileBeanModelCollection(files), new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), files),
            new MsdialLcmsDataStorage { AnalysisFiles = files, MsdialLcmsParameter = parameter, }, (_, _, _) => Task.CompletedTask,
            new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam), new MessageBroker());
        using var viewModel = new MethodSettingViewModel(model, Observable.Return(true));
        var alignment = viewModel.SettingViewModels.OfType<AlignmentParameterSettingViewModel>().Single();
        var tracking = viewModel.SettingViewModels.OfType<IsotopeTrackSettingViewModel>().Single();

        tracking.TrackingIsotopeLabels.Value = true;
        Assert.IsNull(tracking.Problem.Value);
        alignment.UseRefMatchedPeaksOnly.Value = true;
        StringAssert.Contains(tracking.Problem.Value, "Do alignment for ref.matched peaks only");
        Assert.IsTrue(tracking.ObserveHasErrors.Value);
        tracking.TrackingIsotopeLabels.Value = false;
        Assert.IsFalse(tracking.ObserveHasErrors.Value);
        tracking.TrackingIsotopeLabels.Value = true;
        alignment.UseRefMatchedPeaksOnly.Value = false;
        Assert.IsFalse(tracking.ObserveHasErrors.Value);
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
