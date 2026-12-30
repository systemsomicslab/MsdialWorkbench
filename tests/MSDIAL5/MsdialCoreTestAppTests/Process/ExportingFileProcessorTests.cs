using CompMs.App.MsdialConsole.Process;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.MsdialConsole.Process.Tests;

[TestClass]
public class ExportingFileProcessorTests
{
    [DataTestMethod]
    [DataRow(1, 1)] [DataRow(1, 4)] [DataRow(3, 2)]
    public async Task EachFileIsExportedOnceWithTheSpectraItWasProcessedWith(int fileWorkers, int numExports) {
        var files = Files(12);
        var raw = new CountingFactory();
        var providers = new LastProviderFactory(raw);
        var used = new ConcurrentDictionary<AnalysisFileBean, IDataProvider>();
        var exported = new ConcurrentQueue<AnalysisFileBean>();
        int running = 0, most = 0;
        var processor = new ExportingFileProcessor(
            new Processor(file => used[file] = providers.Create(file)),
            providers,
            numExports,
            async (file, spectra) => {
                var now = Interlocked.Increment(ref running);
                lock (raw) { most = Math.Max(most, now); }
                Assert.IsTrue(used.ContainsKey(file), "The file is exported after it was processed.");
                Assert.AreSame(used[file], spectra.Create(file));
                await Task.Delay(5);
                exported.Enqueue(file);
                Interlocked.Decrement(ref running);
            });

        await new ProcessRunner(processor, fileWorkers).RunAllAsync(files, ProcessOption.All, files.Select(_ => default(IProgress<int>)), null, default);
        await processor.WaitForExportsAsync();

        CollectionAssert.AreEquivalent(files, exported.ToArray());
        Assert.AreEqual(files.Length, raw.Created, "No file is read again.");
        Assert.IsTrue(most <= numExports);
    }

    [TestMethod]
    public async Task TheLastSpectraAreUsedWhenAFileIsReadAgain() {
        var file = Files(1)[0];
        var providers = new LastProviderFactory(new CountingFactory());
        IDataProvider last = null, exported = null;
        var processor = new ExportingFileProcessor(
            new Processor(f => { providers.Create(f); last = providers.Create(f); }), providers, 1,
            (f, spectra) => { exported = spectra.Create(f); return Task.CompletedTask; });
        await processor.RunAsync(file, ProcessOption.All, null, default);
        await processor.WaitForExportsAsync();
        Assert.IsNotNull(exported);
        Assert.AreSame(last, exported);
    }

    [TestMethod]
    public void SpectraAreGivenOnceAndOnlyForTheirFile() {
        var files = Files(2);
        var raw = new CountingFactory();
        var providers = new LastProviderFactory(raw);
        var provider = providers.Create(files[0]);
        var taken = providers.Take(files[0]);
        Assert.AreSame(provider, taken.Create(files[0]));
        Assert.AreNotSame(provider, taken.Create(files[1]));
        Assert.AreNotSame(provider, providers.Take(files[0]).Create(files[0]), "They are no longer kept.");
        Assert.AreEqual(3, raw.Created);
    }

    [TestMethod]
    public async Task AFailedExportFailsTheRunAndDoesNotStopTheOthers() {
        var files = Files(5);
        var exported = 0;
        var providers = new LastProviderFactory(new CountingFactory());
        var processor = new ExportingFileProcessor(new Processor(f => providers.Create(f)), providers, 1, (file, _) => {
            if (ReferenceEquals(file, files[1])) {
                throw new IOException("The disk is full.");
            }
            Interlocked.Increment(ref exported);
            return Task.CompletedTask;
        });
        foreach (var file in files) {
            await processor.RunAsync(file, ProcessOption.All, null, default);
        }
        await Assert.ThrowsExceptionAsync<IOException>(processor.WaitForExportsAsync);
        Assert.AreEqual(4, exported);
    }

    [TestMethod]
    public async Task AFileThatFailedIsNotExported() {
        var providers = new LastProviderFactory(new CountingFactory());
        var processor = new ExportingFileProcessor(new Processor(_ => throw new InvalidOperationException()), providers, 1, (_, __) => {
            Assert.Fail("There is nothing to export.");
            return Task.CompletedTask;
        });
        await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => processor.RunAsync(Files(1)[0], ProcessOption.All, null, default));
        await processor.WaitForExportsAsync();
    }

    private static AnalysisFileBean[] Files(int n) => Enumerable.Range(0, n).Select(i => new AnalysisFileBean { AnalysisFileId = i, AnalysisFileName = "file", }).ToArray();

    private sealed class Processor(Action<AnalysisFileBean> process) : IFileProcessor
    {
        public Task RunAsync(AnalysisFileBean file, ProcessOption option, IProgress<int> reportAction, CancellationToken token) {
            process(file);
            return Task.CompletedTask;
        }
    }

    private sealed class CountingFactory : IDataProviderFactory<AnalysisFileBean>
    {
        private int _created;
        public int Created => _created;

        public IDataProvider Create(AnalysisFileBean source) {
            Interlocked.Increment(ref _created);
            return new StandardDataProvider(new List<RawSpectrum>());
        }
    }
}
