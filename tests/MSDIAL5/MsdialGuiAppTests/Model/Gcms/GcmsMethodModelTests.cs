using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.Common.Enum;
using CompMs.Graphics.UI.ProgressBar;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialGcMsApi.DataObj;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace CompMs.App.Msdial.Model.Gcms.Tests;

[TestClass]
public sealed class GcmsMethodModelTests
{
    [TestMethod]
    public async Task RunAsyncPropagatesCancellationToTheActiveFileProcess() {
        TestApplication.Ensure();
        using var cts = new CancellationTokenSource();
        var parameter = new MsdialGcmsParameter();
        parameter.ProjectParam.ProjectFolderPath = Path.Combine(Path.GetTempPath(), $"msdial-gcms-cancellation-{Guid.NewGuid():N}");
        var storage = new MsdialGcmsDataStorage
        {
            MsdialGcmsParameter = parameter,
            AnalysisFiles = [new AnalysisFileBean { AnalysisFileName = "sample" }],
            DataBases = DataBaseStorage.CreateEmpty(),
            DataBaseMapper = new DataBaseMapper(),
        };
        var broker = new MessageBroker();
        var completedFiles = -1;
        using var subscription = broker.Subscribe<ProgressBarMultiContainerRequest>(request => {
            using var viewModel = new ProgressBarMultiContainerVM(request);
            Task.Run(viewModel.RunAsync).GetAwaiter().GetResult();
            completedFiles = viewModel.CurrentValue;
            request.Result = true;
        });
        var method = Application.Current.Dispatcher.Invoke(() => new GcmsMethodModel(
            new AnalysisFileBeanModelCollection(), new AlignmentFileBeanModelCollection([], storage.AnalysisFiles),
            storage, new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam),
            broker, new CancelOnCreateProviderFactory(cts)));
        try {
            var cancelled = await Assert.ThrowsExceptionAsync<OperationCanceledException>(() =>
                method.RunAsync(ProcessOption.Identification, cts.Token));

            Assert.AreEqual(cts.Token, cancelled.CancellationToken);
            Assert.AreEqual(0, completedFiles);
        }
        finally {
            Application.Current.Dispatcher.Invoke(method.Dispose);
        }
    }

    private sealed class CancelOnCreateProviderFactory(CancellationTokenSource cts) : IDataProviderFactory<AnalysisFileBean>
    {
        public IDataProvider Create(AnalysisFileBean source) {
            cts.Cancel();
            return new StandardDataProvider([]);
        }
    }
}
