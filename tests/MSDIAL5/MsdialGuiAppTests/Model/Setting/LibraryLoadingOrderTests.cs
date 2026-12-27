using CompMs.App.Msdial.Model.Lcms;
using CompMs.App.Msdial.Model.Service;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.IO;
using System.Linq;

namespace CompMs.App.Msdial.Model.Setting.Tests;

/// <summary>Several libraries are read at the same time, and a small one is ready before a large one.</summary>
[TestClass]
public class LibraryLoadingOrderTests
{
    [TestMethod]
    public void EveryLibraryReachesTheRunInTheOrderOfThePage() {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())).FullName;
        try {
            var broker = new MessageBroker();
            using var _ = broker.Subscribe<ProcessMessageRequest>(request => request.AsyncAction().Wait());
            var parameter = new MsdialLcmsParameter();
            var page = new IdentifySettingModel(parameter, new LcmsAnnotatorSettingFactory(parameter), ProcessOption.All, broker);
            foreach (var (name, records) in new[] { ("large", 3000), ("small", 3), ("another", 3) }) {
                var path = Path.Combine(folder, $"{name}.msp");
                File.WriteAllText(path, string.Concat(Enumerable.Range(0, records).Select(i =>
                    $"NAME: Invented {i}\r\nPRECURSORMZ: {100 + i * .1:F5}\r\nPRECURSORTYPE: [M+H]+\r\nIONMODE: Positive\r\nNum Peaks: 1\r\n51.0\t100\r\n\r\n")));
                var library = page.AddDataBase();
                library.DataBasePath = path;
                library.DataBaseID = name;
                library.DBSource = DataBaseSource.Msp;
                page.AddAnnotator(library);
            }

            for (var i = 0; i < 10; i++) {
                var libraries = page.Create(new DataBaseMapper()).MetabolomicsDataBases;
                CollectionAssert.AreEqual(new[] { ("large", 3000, 1), ("small", 3, 1), ("another", 3, 1) },
                    libraries.Select(library => (library.DataBaseID, library.DataBase.Database.Count, library.Pairs.Count)).ToArray());
            }
        }
        finally {
            Directory.Delete(folder, recursive: true);
        }
    }
}
