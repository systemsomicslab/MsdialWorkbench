using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Information;
using CompMs.MsdialCore.Acquisition;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Reactive.Subjects;
using System.Security;
using System.Threading;

namespace CompMs.App.Msdial.ViewModel.Information.Tests;

[TestClass]
public class AcquisitionConditionsViewModelTests
{
    [TestMethod]
    public void ToTable_KeepsOnlyColumnsWithValues() {
        var view = AcquisitionConditionsViewModel.ToTable(new[] { new GradientStep(0, 0.3, 99.9, 0.1), new GradientStep(5.25, null, 60, 40) })!;

        CollectionAssert.AreEqual(new[] { "Time", "Flow", "A", "B" }, view.Table.Columns.Cast<System.Data.DataColumn>().Select(c => c.ColumnName).ToArray());
        Assert.AreEqual("5.25", view[1]["Time"]);
        Assert.AreEqual(string.Empty, view[1]["Flow"]);
        Assert.IsNull(AcquisitionConditionsViewModel.ToTable(Array.Empty<GradientStep>()));
    }

    [TestMethod]
    public void ToProfile_ScalesBToTheDrawingAreaFromTimeZero() {
        var points = AcquisitionConditionsViewModel.ToProfile(new[] { new GradientStep(1, percentB: 0), new GradientStep(10, percentB: 100) })!;

        Assert.AreEqual(3, points.Count);
        Assert.AreEqual(0d, points[0].X);
        Assert.AreEqual(AcquisitionConditionsViewModel.ProfileHeight, points[0].Y);
        Assert.AreEqual(AcquisitionConditionsViewModel.ProfileWidth, points[2].X, 1e-9);
        Assert.AreEqual(0d, points[2].Y, 1e-9);
    }

    [TestMethod]
    public void FollowsTheSelectedFile() {
        var folder = Path.Combine(Path.GetTempPath(), "AcquisitionConditionsViewModelTests_" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(folder, "Sample.d");
        Directory.CreateDirectory(Path.Combine(data, "AcqData"));
        try {
            var report = "<?xml version=\"1.0\" standalone=\"yes\"?><DSRdlReport><Section><ModuleDisplayName>Column Comp.</ModuleDisplayName><ParentSectionName>Left Temperature Control</ParentSectionName>" +
                "<SectionType>SectionParameter</SectionType><ParameterName>Temperature</ParameterName><ParameterUnit>°C</ParameterUnit><ParameterValue>45.0</ParameterValue></Section></DSRdlReport>";
            File.WriteAllText(Path.Combine(data, "AcqData", "AcqMethod.xml"),
                $"<DataFileMethodReport><MethodReport><MethodName>Lipid.m</MethodName><RCDevicesXml>{SecurityElement.Escape(report)}</RCDevicesXml></MethodReport></DataFileMethodReport>");
            var file = new AnalysisFileBeanModel(new AnalysisFileBean { AnalysisFilePath = data, AnalysisFileName = "Sample" });
            var selected = new BehaviorSubject<AnalysisFileBeanModel?>(file);

            var model = new AcquisitionConditionsModel(AcquisitionConditionsKind.Lc, selected, new AcquisitionConditionsReader());
            using var vm = new AcquisitionConditionsViewModel(model);
            WaitUntil(() => vm.Sections.Value.Count > 0, () => $"loading={vm.IsLoading.Value} source={vm.Source.Value} notes={string.Join("; ", vm.Notes.Value)} modelSections={model.Conditions?.Sections.Count} gradient={model.Conditions?.Gradient.Count}");

            Assert.AreEqual("LC conditions", vm.Heading);
            Assert.AreEqual("Sample", vm.FileName.Value);
            Assert.AreEqual("Lipid.m", vm.MethodName.Value);
            Assert.AreEqual("45.0 °C", vm.Sections.Value.Single().Items.Single().ValueWithUnit);
            StringAssert.Contains(vm.FormatAll(), "Temperature\t45.0 °C");

            selected.OnNext(null);
            WaitUntil(() => vm.Sections.Value.Count == 0, () => $"sections={vm.Sections.Value.Count}");
            StringAssert.Contains(vm.Notes.Value.Single(), "Select an analysis file");
        }
        finally {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void WaitUntil(Func<bool> condition, Func<string> describe) {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition()) {
            if (DateTime.UtcNow > deadline) {
                Assert.Fail("The condition was not met within 10 seconds: " + describe());
            }
            Thread.Sleep(20);
        }
    }
}
