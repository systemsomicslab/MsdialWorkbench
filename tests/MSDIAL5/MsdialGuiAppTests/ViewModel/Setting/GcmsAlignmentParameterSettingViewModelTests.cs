using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

[TestClass]
public class GcmsAlignmentParameterSettingViewModelTests
{
    /// <summary>The page keeps the last right number while a box holds a wrong one, so a run must wait until it is corrected.</summary>
    [TestMethod]
    [DataRow("150")]
    [DataRow("")]
    [DataRow("abc")]
    public void AWrongPercentageInADetectionFilterStopsTheRun(string wrong) {
        var files = Enumerable.Range(0, 2).Select(id => new AnalysisFileBean { AnalysisFileId = id, AnalysisFileName = $"file{id}", }).ToList();
        var alignments = new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), files);
        var model = new GcmsAlignmentParameterSettingModel(new MsdialGcmsParameter(), DateTime.Now, new AnalysisFileBeanModelCollection(files), alignments, ProcessOption.All, new MessageBroker());
        using var page = new GcmsAlignmentParameterSettingViewModel(model, Observable.Return(true));
        Assert.IsFalse(page.ObserveHasErrors.Value);

        foreach (var box in new[] { page.PeakCountFilter, page.NPercentDetectedInOneGroup, }) {
            var right = box.Value;
            box.Value = wrong;
            Assert.IsTrue(box.HasErrors);
            Assert.IsTrue(page.ObserveHasErrors.Value, box == page.PeakCountFilter ? "Peak count filter" : "N% detected in at least one group");
            box.Value = right;
            Assert.IsFalse(page.ObserveHasErrors.Value);
        }
    }
}
