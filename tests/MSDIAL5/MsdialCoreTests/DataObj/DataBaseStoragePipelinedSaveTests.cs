using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.Parser;
using CompMs.Common.Lipidomics;
using CompMs.Common.MessagePack;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;

namespace CompMs.MsdialCore.DataObj.Tests
{
    /// <summary>
    /// <see cref="DataBaseStorage.Save(Stream, DataBaseSaveOptions)"/> with the pipeline must write the zip the serial
    /// save writes: the same entries, in the same order, with the same compressed bytes and CRCs.
    /// </summary>
    [TestClass]
    [DoNotParallelize] // OffsetCutoff is a static the tests set
    public class DataBaseStoragePipelinedSaveTests
    {
        private int _cutoff;

        [TestInitialize]
        public void Initialize() {
            _cutoff = LargeListMessagePack.OffsetCutoff;
            // Small chunks, so that each large library is several chunks, as the production libraries are.
            LargeListMessagePack.OffsetCutoff = 4096;
        }

        [TestCleanup]
        public void Cleanup() {
            LargeListMessagePack.OffsetCutoff = _cutoff;
        }

        [DataTestMethod]
        [DataRow(1L)]
        [DataRow(10000L)]
        [DataRow(DataBaseSaveOptions.DefaultPipelineQueueBytes)]
        public void PipelinedSaveWritesTheSerialZip(long queueBytes) {
            var serial = Save(CreateStorage(), DataBaseSaveOptions.Serial);
            var pipelinedStorage = CreateStorage();
            var pipelined = Save(pipelinedStorage, DataBaseSaveOptions.Pipelined(queueBytes));

            CollectionAssert.AreEqual(MaskZipTimes(serial), MaskZipTimes(pipelined));

            // What was compared: every library and its annotator entries, the generated-lipid library and the storage.
            using (var archive = new ZipArchive(new MemoryStream(pipelined), ZipArchiveMode.Read)) {
                var names = archive.Entries.Select(entry => entry.FullName.Replace('\\', '/')).ToArray();
                CollectionAssert.AreEqual(new[] {
                    "MetabolomicsDB/Large/DataBase",
                    "MetabolomicsDB/Single/DataBase",
                    "MetabolomicsDB/Empty/DataBase",
                    "MetabolomicsDB/Unloaded/DataBase",
                    "MetabolomicsDB/Fractional/DataBase",
                    "EadLipidomicsDB/Generated/DataBase",
                    "Storage",
                }, names);
                Assert.IsTrue(archive.GetEntry(Path.Combine("MetabolomicsDB", "Large", "DataBase")).Length > 4 * 4096, "several chunks expected");
                Assert.AreEqual(0, archive.GetEntry(Path.Combine("MetabolomicsDB", "Empty", "DataBase")).Length);
                Assert.AreEqual(1, archive.GetEntry(Path.Combine("MetabolomicsDB", "Unloaded", "DataBase")).Length);
            }

            // The records stay compact: the save never expands a compact library record in place.
            foreach (var item in pipelinedStorage.MetabolomicsDataBases.Where(item => item.DataBase.Database != null)) {
                Assert.IsTrue(item.DataBase.Database.All(reference => reference.IsSpectrumCompact), item.DataBaseID);
            }
        }

        [TestMethod]
        public void TheOneArgumentSaveIsTheSerialSave() {
            var memory = new MemoryStream();
            CreateStorage().Save(memory);
            CollectionAssert.AreEqual(MaskZipTimes(Save(CreateStorage(), DataBaseSaveOptions.Serial)), MaskZipTimes(memory.ToArray()));
        }

        [TestMethod]
        public void APipelinedSaveLoadsAsTheSerialSaveDoes() {
            var parameter = new ParameterBase { TargetOmics = TargetOmics.Metabolomics, };
            var bytes = Save(CreateStorage(), DataBaseSaveOptions.Pipelined());
            var loaded = DataBaseStorage.Load(new MemoryStream(bytes), new StandardLoadAnnotatorVisitor(parameter), new StandardAnnotationQueryFactoryGenerationVisitor(parameter.PeakPickBaseParam, parameter.RefSpecMatchBaseParam), null);

            var expected = CreateStorage();
            Assert.AreEqual(expected.MetabolomicsDataBases.Count, loaded.MetabolomicsDataBases.Count);
            var large = loaded.MetabolomicsDataBases[0];
            Assert.AreEqual("Large", large.DataBaseID);
            Assert.AreEqual(expected.MetabolomicsDataBases[0].DataBase.Database.Count, large.DataBase.Database.Count);
            Assert.AreEqual(expected.MetabolomicsDataBases[0].Pairs.Count, large.Pairs.Count);
            Assert.AreEqual(expected.MetabolomicsDataBases[0].DataBase.ContentDigest, large.DataBase.ContentDigest);
            Assert.AreEqual(1, loaded.EadLipidomicsDatabases.Count);
        }

        [TestMethod]
        public void ASerializationErrorLeavesThePipelinedZipAsTheSerialSaveLeavesIt() {
            // A record that cannot be written (its compact spectrum is of no known layout, so expanding the
            // serialization copy throws) in a later chunk of the third library: the serial save throws there, after
            // the entries before it.
            byte[] SaveFailing(DataBaseSaveOptions options, out Exception error) {
                var storage = CreateStorage();
                var failing = new MoleculeDataBase(Records(60, seed: 9, compact: true).ToList(), "Failing", DataBaseSource.Msp, SourceType.MspDB, "failing.msp");
                typeof(MoleculeMsReference).GetField("_compactSpectrum", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(failing.Database[45], new object[1]);
                storage.MetabolomicsDataBases.Insert(2, new DataBaseItem<MoleculeDataBase>(failing, new List<IAnnotatorParameterPair<MoleculeDataBase>>()));
                var memory = new MemoryStream();
                error = null;
                try {
                    storage.Save(memory, options);
                }
                catch (Exception ex) {
                    error = ex;
                }
                return memory.ToArray();
            }

            var serial = SaveFailing(DataBaseSaveOptions.Serial, out var serialError);
            var pipelined = SaveFailing(DataBaseSaveOptions.Pipelined(1), out var pipelinedError);

            Assert.IsNotNull(serialError);
            Assert.IsNotNull(pipelinedError);
            Assert.AreEqual(serialError.GetType(), pipelinedError.GetType());
            Assert.AreEqual(serialError.Message, pipelinedError.Message);
            CollectionAssert.AreEqual(MaskZipTimes(serial), MaskZipTimes(pipelined));
        }

        private static byte[] Save(DataBaseStorage storage, DataBaseSaveOptions options) {
            var memory = new MemoryStream();
            storage.Save(memory, options);
            return memory.ToArray();
        }

        private static DataBaseStorage CreateStorage() {
            var storage = DataBaseStorage.CreateEmpty();
            var parameter = new ParameterBase { TargetOmics = TargetOmics.Metabolomics, };
            var searchParameter = new MsRefSearchParameterBase { MassRangeBegin = 50, };

            void Add(MoleculeDataBase db, int annotators) {
                var pairs = new List<IAnnotatorParameterPair<MoleculeDataBase>>();
                for (var i = 0; i < annotators; i++) {
                    var annotator = new MassAnnotator(db, searchParameter, TargetOmics.Metabolomics, SourceType.MspDB, $"{db.Id}_annotator_{i}", i + 1);
                    pairs.Add(new MetabolomicsAnnotatorParameterPair(annotator.Save(), new AnnotationQueryFactory(annotator, parameter.PeakPickBaseParam, searchParameter, ignoreIsotopicPeak: true)));
                }
                storage.AddMoleculeDataBase(db, pairs);
            }

            Add(new MoleculeDataBase(Records(400, seed: 1, compact: true).ToList(), "Large", DataBaseSource.Msp, SourceType.MspDB, "large.msp"), annotators: 2);
            Add(new MoleculeDataBase(Records(1, seed: 2, compact: true).ToList(), "Single", DataBaseSource.Msp, SourceType.MspDB, "single.msp"), annotators: 1);
            Add(new MoleculeDataBase(new List<MoleculeMsReference>(), "Empty", DataBaseSource.Msp, SourceType.MspDB, "empty.msp"), annotators: 0);
            // A library whose records were never set (as one made by the serialization constructor): written as nil.
            storage.AddMoleculeDataBase(new MoleculeDataBase("Unloaded", SourceType.MspDB, DataBaseSource.Msp, "unloaded.msp"), new List<IAnnotatorParameterPair<MoleculeDataBase>>());
            Add(new MoleculeDataBase(Records(150, seed: 3, compact: true, fractional: true).ToList(), "Fractional", DataBaseSource.Lbm, SourceType.MspDB, "fractional.lbm2"), annotators: 1);

            var ead = new EadLipidDatabase(":memory:", "Generated", LipidDatabaseFormat.Dictionary, DataBaseSource.EieioLipid);
            var acyl1 = new AcylChain(18, DoubleBond.CreateFromPosition(), new Oxidized(0));
            var acyl2 = new AcylChain(18, DoubleBond.CreateFromPosition(9, 12), new Oxidized(0));
            var lipid = new Lipid(LbmClass.PC, 785.5935, new PositionLevelChains(acyl1, acyl2));
            var adduct = AdductIon.GetAdductIon("[M+H]+");
            ead.Generates(new[] { lipid }, lipid, adduct, new MoleculeMsReference {
                Name = "seed",
                AdductType = adduct,
                PrecursorMz = adduct.ConvertToMz(lipid.Mass),
                ChromXs = new ChromXs { RT = new RetentionTime(100), RI = new RetentionIndex(30), Drift = new DriftTime(40), Mz = new MzValue(10), },
                IonMode = IonMode.Positive,
                Formula = FormulaStringParcer.Convert2FormulaObjV2("C44H84NO8P"),
            });
            storage.AddEadLipidomicsDataBase(ead, new List<IAnnotatorParameterPair<EadLipidDatabase>>());
            return storage;
        }

        private static IEnumerable<MoleculeMsReference> Records(int count, int seed, bool compact, bool fractional = false) {
            var random = new Random(seed);
            for (var i = 0; i < count; i++) {
                var peaks = Enumerable.Range(0, 3 + random.Next(12))
                    .Select(k => fractional
                        ? new SpectrumPeak(50 + k * 13.0071 + random.NextDouble(), random.NextDouble() * 1000)
                        : new SpectrumPeak(50 + k * 13, random.Next(1, 1000)))
                    .ToList();
                var reference = new MoleculeMsReference {
                    ScanID = i,
                    PrecursorMz = 100 + i * 0.731,
                    ChromXs = new ChromXs(1 + i * 0.01, ChromXType.RT, ChromXUnit.Min),
                    IonMode = IonMode.Positive,
                    Name = $"record {seed}-{i}",
                    Formula = FormulaStringParcer.Convert2FormulaObjV2("C6H12O6"),
                    Ontology = "ontology",
                    InChIKey = "WQZGKKKJIJFFOK-GASJEMHNSA-N",
                    AdductType = AdductIon.GetAdductIon("[M+H]+"),
                    Comment = i % 3 == 0 ? null : "comment",
                    Spectrum = peaks,
                };
                if (compact) {
                    Assert.IsTrue(reference.TryCompactSpectrum());
                }
                yield return reference;
            }
        }

        /// <summary>
        /// The zip with the modification times of its local and central headers zeroed: the only bytes two saves of
        /// the same storage at different times may differ in.
        /// </summary>
        private static byte[] MaskZipTimes(byte[] zip) {
            var bytes = (byte[])zip.Clone();
            var eocd = -1;
            for (var i = bytes.Length - 22; i >= 0; i--) {
                if (BitConverter.ToUInt32(bytes, i) == 0x06054b50) {
                    eocd = i;
                    break;
                }
            }
            Assert.IsTrue(eocd >= 0, "no end of central directory");
            int entries = BitConverter.ToUInt16(bytes, eocd + 10);
            var position = (int)BitConverter.ToUInt32(bytes, eocd + 16);
            for (var n = 0; n < entries; n++) {
                Assert.AreEqual(0x02014b50u, BitConverter.ToUInt32(bytes, position));
                Array.Clear(bytes, position + 12, 4);
                var local = (int)BitConverter.ToUInt32(bytes, position + 42);
                Assert.AreEqual(0x04034b50u, BitConverter.ToUInt32(bytes, local));
                Array.Clear(bytes, local + 10, 4);
                position += 46 + BitConverter.ToUInt16(bytes, position + 28) + BitConverter.ToUInt16(bytes, position + 30) + BitConverter.ToUInt16(bytes, position + 32);
            }
            return bytes;
        }
    }
}
