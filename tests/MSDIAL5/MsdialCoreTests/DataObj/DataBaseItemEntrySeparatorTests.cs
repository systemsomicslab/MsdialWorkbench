using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace CompMs.MsdialCore.DataObj.Tests
{
    /// <summary>
    /// The library file of a dataset (_Loaded.msp2.dbs) names its entries with the separator of the platform that saved it:
    /// '/' when the Linux Console saved the project, '\' when Windows did. Either must load on either platform.
    /// </summary>
    [TestClass]
    public class DataBaseItemEntrySeparatorTests
    {
        [DataTestMethod]
        [DataRow('/')]
        [DataRow('\\')]
        public void LibrarySavedWithEitherSeparatorIsLoaded(char separator) {
            var parameter = new ParameterBase { TargetOmics = TargetOmics.Metabolomics, };
            var searchParameter = new MsRefSearchParameterBase { MassRangeBegin = 300, };
            var db = new MoleculeDataBase(new[] { new MoleculeMsReference { DatabaseID = 0, Name = "TestDBRef" } }, "MspDB", DataBaseSource.Msp, SourceType.MspDB, "TestDBPath");
            var annotator = new MassAnnotator(db, searchParameter, TargetOmics.Metabolomics, SourceType.MspDB, "MspDB_annotator", 1);
            var saved = DataBaseStorage.CreateEmpty();
            saved.AddMoleculeDataBase(
                db,
                new List<IAnnotatorParameterPair<MoleculeDataBase>> {
                    new MetabolomicsAnnotatorParameterPair(annotator.Save(), new AnnotationQueryFactory(annotator, parameter.PeakPickBaseParam, searchParameter, ignoreIsotopicPeak: true))
                });
            using var stream = new MemoryStream();
            saved.Save(stream);
            using var renamed = WithSeparator(stream, separator);
            using (var check = new ZipArchive(renamed, ZipArchiveMode.Read, leaveOpen: true)) {
                Assert.IsNotNull(check.GetEntry($"MetabolomicsDB{separator}MspDB{separator}DataBase"));
            }
            renamed.Position = 0;

            var actual = DataBaseStorage.Load(renamed, new StandardLoadAnnotatorVisitor(parameter), new StandardAnnotationQueryFactoryGenerationVisitor(parameter.PeakPickBaseParam, parameter.RefSpecMatchBaseParam), null);

            var item = actual.MetabolomicsDataBases[0];
            Assert.IsNotNull(item.DataBase.Database, "The library records were not read.");
            Assert.AreEqual("TestDBRef", item.DataBase.Database[0].Name);
            // A pair left unloaded has no factory, and opening the project then stops with a NullReferenceException.
            Assert.IsNotNull(item.Pairs[0].AnnotationQueryFactory, "The annotator was not restored.");
        }

        [DataTestMethod]
        [DataRow("root/mock-db")]
        [DataRow("root\\mock-db")]
        public void LegacyLayoutSavedWithEitherSeparatorIsLoaded(string itemEntryName) {
            var dataBase = new RecordingDataBase("mock-db");
            var item = new DataBaseItem<RecordingDataBase>(dataBase, new List<IAnnotatorParameterPair<RecordingDataBase>>());
            using var stream = new MemoryStream();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true)) {
                using var itemStream = archive.CreateEntry(itemEntryName).Open();
                using var nested = new ZipArchive(itemStream, ZipArchiveMode.Create, leaveOpen: true);
                using var dataBaseStream = nested.CreateEntry("DataBase").Open();
                dataBase.Save(dataBaseStream);
            }
            stream.Position = 0;
            using var readArchive = new ZipArchive(stream, ZipArchiveMode.Read);

            // Without annotator pairs, the visitors are not used.
            item.Load(readArchive, "root", null, null, "project");

            Assert.IsTrue(dataBase.IsLoaded);
        }

        private static MemoryStream WithSeparator(MemoryStream source, char separator) {
            source.Position = 0;
            var result = new MemoryStream();
            using (var input = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true))
            using (var output = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true)) {
                foreach (var entry in input.Entries) {
                    var name = entry.FullName.Replace('\\', separator).Replace('/', separator);
                    using var from = entry.Open();
                    using var to = output.CreateEntry(name).Open();
                    from.CopyTo(to);
                }
            }
            result.Position = 0;
            return result;
        }

        private sealed class RecordingDataBase : IReferenceDataBase
        {
            public RecordingDataBase(string id) {
                Id = id;
            }

            public string Id { get; }

            public bool IsLoaded { get; private set; }

            public void Save(Stream stream, bool forceSerialize = false) {
                using var writer = new StreamWriter(stream, System.Text.Encoding.UTF8, 1024, leaveOpen: true);
                writer.Write(Id);
            }

            public void Load(Stream stream, string folderpath) {
                using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, false, 1024, leaveOpen: true);
                Assert.AreEqual(Id, reader.ReadToEnd());
                IsLoaded = true;
            }
        }
    }
}
