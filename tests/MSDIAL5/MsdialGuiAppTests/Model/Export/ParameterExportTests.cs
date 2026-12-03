using CompMs.App.Msdial.ViewModel.Dims;
using CompMs.App.Msdial.ViewModel.Gcms;
using CompMs.App.Msdial.ViewModel.Imms;
using CompMs.App.Msdial.ViewModel.Lcimms;
using CompMs.App.Msdial.ViewModel.Lcms;
using CompMs.App.Msdial.ViewModel.Service;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;

namespace CompMs.App.Msdial.Model.Export.Tests;

/// <summary>
/// The Export tab's "Parameter export (Tab-delimited text)" binds to ExportParameterCommand on the method's view model.
/// A view model without that command leaves the button greyed out, as the GC-MS one did.
/// </summary>
[TestClass]
public class ParameterExportTests
{
    [DataTestMethod]
    [DataRow(typeof(GcmsMethodViewModel))]
    [DataRow(typeof(LcmsMethodViewModel))]
    [DataRow(typeof(DimsMethodViewModel))]
    [DataRow(typeof(ImmsMethodViewModel))]
    [DataRow(typeof(LcimmsMethodViewModel))]
    public void EachMethodOffersTheCommandTheExportTabBindsTo(Type viewModel) {
        var property = viewModel.GetProperty("ExportParameterCommand");

        Assert.IsNotNull(property, $"{viewModel.Name} has no ExportParameterCommand");
        Assert.IsTrue(typeof(ICommand).IsAssignableFrom(property.PropertyType));
    }

    [TestMethod]
    public async Task AGcmsParameterExportWritesTheGcmsSettings() {
        var folder = Path.Combine(Path.GetTempPath(), "MsdialGuiAppTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            var path = Path.Combine(folder, "parameter.txt");
            var broker = new MessageBroker();
            using var subscription = broker.Subscribe<SaveFileNameRequest>(request => {
                request.Run(path);
                request.Result = true;
            });
            var parameter = new MsdialGcmsParameter();
            parameter.MspSearchParam.RiTolerance = 25f;
            var model = new ParameterExportModel(DataBaseStorage.CreateEmpty(), parameter, broker);

            await model.ExportAsync();

            var text = File.ReadAllText(path);
            StringAssert.Contains(text, "# GCMS specific parameters");
            StringAssert.Contains(text, "RI tolerance for MSP-based annotation: 25");
        }
        finally {
            Directory.Delete(folder, recursive: true);
        }
    }
}
