using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.MessagePack;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialCore.Utility;
using MessagePack;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace CompMs.MsdialCore.DataObj
{
    [MessagePackObject]
    public class DataBaseStorage
    {
        // MessagePack use this constructor
        [SerializationConstructor]
        public DataBaseStorage(
            List<DataBaseItem<MoleculeDataBase>> metabolomicsDataBases,
            List<DataBaseItem<ShotgunProteomicsDB>> proteomicsDataBases,
            List<DataBaseItem<EadLipidDatabase>> eadLipidomicsDataBases) {
            MetabolomicsDataBases = metabolomicsDataBases ?? new List<DataBaseItem<MoleculeDataBase>>();
            ProteomicsDataBases = proteomicsDataBases ?? new List<DataBaseItem<ShotgunProteomicsDB>>();
            EadLipidomicsDatabases = eadLipidomicsDataBases ?? new List<DataBaseItem<EadLipidDatabase>>();
        }

        [Key(nameof(MetabolomicsDataBases))]
        public List<DataBaseItem<MoleculeDataBase>> MetabolomicsDataBases { get; }

        [Key(nameof(ProteomicsDataBases))]
        public List<DataBaseItem<ShotgunProteomicsDB>> ProteomicsDataBases { get; }

        [Key(nameof(EadLipidomicsDatabases))]
        public List<DataBaseItem<EadLipidDatabase>> EadLipidomicsDatabases { get; }

        public void AddMoleculeDataBase(
            MoleculeDataBase db,
            List<IAnnotatorParameterPair<MoleculeDataBase>> annotators) {
            MetabolomicsDataBases.Add(new DataBaseItem<MoleculeDataBase>(db, annotators));
        }

        public void AddProteomicsDataBase(
            ShotgunProteomicsDB db,
            List<IAnnotatorParameterPair<ShotgunProteomicsDB>> annotators) {
            ProteomicsDataBases.Add(new DataBaseItem<ShotgunProteomicsDB>(db, annotators));
        }

        public void AddEadLipidomicsDataBase(
            EadLipidDatabase db,
            List<IAnnotatorParameterPair<EadLipidDatabase>> annotators) {
            EadLipidomicsDatabases.Add(new DataBaseItem<EadLipidDatabase>(db, annotators));
        }

        private static readonly string StoragePath = "Storage";
        private static readonly string MetabolomicsDataBasePath = "MetabolomicsDB";
        private static readonly string ProteomicsDataBasePath = "ProteomicsDB";
        private static readonly string EadLipidomicsDataBasePath = "EadLipidomicsDB";
        public void Save(Stream stream) {
            Save(stream, DataBaseSaveOptions.Serial);
        }

        /// <summary>
        /// Writes the storage as <see cref="Save(Stream)"/> does: the same entries, in the same order, with the same
        /// bytes. With <see cref="DataBaseSaveOptions.IsPipelined"/>, the molecule libraries' records are serialized
        /// and LZ4-compressed on a background thread ahead of this one (the next library's while this one's entry is
        /// still being written), and every entry is still created, written and deflated here, in order.
        /// </summary>
        public void Save(Stream stream, DataBaseSaveOptions options) {
            if (options is null) {
                throw new ArgumentNullException(nameof(options));
            }
            // With the stage timing on, each library's entry is a row labelled by its kind and ordinal, never by its
            // id, which the Console makes from the library's file name when it reads more than one.
            var labels = StageTiming.IsEnabled ? new LibraryLabels() : null;
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true)) {
                if (options.IsPipelined && MetabolomicsDataBases.Count > 0) {
                    SaveMetabolomicsDataBasesPipelined(archive, options.PipelineQueueBytes, labels);
                }
                else {
                    foreach (var item in MetabolomicsDataBases) {
                        item.Save(archive, MetabolomicsDataBasePath, labels?.Next(KindOf(item.DataBase.DataBaseSource)));
                    }
                }

                foreach (var item in ProteomicsDataBases) {
                    item.Save(archive, ProteomicsDataBasePath, labels?.Next("fasta"));
                }

                foreach (var item in EadLipidomicsDatabases) {
                    item.Save(archive, EadLipidomicsDataBasePath, labels?.Next("generated"));
                    item.DataBase.SwitchTo(LipidDatabaseFormat.Dictionary);
                }

                using (StageTiming.Measure(null, "dbs storage entry")) {
                    var storageEntry = archive.CreateEntry(StoragePath);
                    using (var storageStream = storageEntry.Open()) {
                        MessagePackDefaultHandler.SaveToStream(this, storageStream);
                    }
                }
            }
        }

        private void SaveMetabolomicsDataBasesPipelined(ZipArchive archive, long queueBytes, LibraryLabels? labels) {
            // The records each library's Save would serialize, in the order its entry comes; a library that writes
            // nothing has no list, and its entry is created empty as before.
            var lists = new List<IReadOnlyList<MoleculeMsReference>?>();
            // One timing record per list, filled by both threads, when the stage timing is on.
            var times = new List<LargeListSerializeTimes?>();
            foreach (var item in MetabolomicsDataBases) {
                if (item.DataBase is MoleculeDataBase db && db.TryGetRecordsToSave(forceSerialize: false, out var records)) {
                    lists.Add(records);
                    times.Add(labels is null ? null : new LargeListSerializeTimes());
                }
            }
            using (var pipeline = new LargeListWritePipeline<MoleculeMsReference>(lists, MoleculeDataBase.RecordResolver, queueBytes, times)) {
                var k = 0;
                foreach (var item in MetabolomicsDataBases) {
                    var label = labels?.Next(KindOf(item.DataBase.DataBaseSource));
                    if (item.DataBase.TryGetRecordsToSave(forceSerialize: false, out _)) {
                        var listTimes = times[k++];
                        item.Save(archive, MetabolomicsDataBasePath, label, dbStream => pipeline.WriteNext(dbStream), listTimes);
                    }
                    else {
                        item.Save(archive, MetabolomicsDataBasePath, label, dbStream => { }, null);
                    }
                }
            }
        }

        /// <summary>The kind of a molecule library in the stage timing labels.</summary>
        internal static string KindOf(DataBaseSource source) {
            switch (source) {
                case DataBaseSource.Msp:
                case DataBaseSource.PredictedMsp:
                    return "msp";
                case DataBaseSource.Lbm:
                    return "lbm";
                case DataBaseSource.Text:
                    return "text";
                default:
                    return "other";
            }
        }

        /// <summary>Hands out <see cref="StageTiming.LibraryLabel"/>s, numbering each kind from 1 in the order asked.</summary>
        private sealed class LibraryLabels
        {
            private readonly Dictionary<string, int> _counts = new Dictionary<string, int>();

            public string Next(string kind) {
                _counts.TryGetValue(kind, out var count);
                _counts[kind] = ++count;
                return StageTiming.LibraryLabel(kind, count);
            }
        }

        public static DataBaseStorage Load(Stream stream, ILoadAnnotatorVisitor visitor, IAnnotationQueryFactoryGenerationVisitor factoryGenerationVisitor, string projectFolderPath) {
            DataBaseStorage result;
            try {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true)) {
                    var storageEntry = archive.GetEntry(StoragePath);
                    using (var storageStream = storageEntry.Open()) {
                        result = MessagePackDefaultHandler.LoadFromStream<DataBaseStorage>(storageStream);
                    }

                    foreach (var item in result.MetabolomicsDataBases) {
                        item.Load(archive, MetabolomicsDataBasePath, visitor, factoryGenerationVisitor, projectFolderPath);
                    }

                    foreach (var item in result.ProteomicsDataBases) {
                        item.Load(archive, ProteomicsDataBasePath, visitor, factoryGenerationVisitor, projectFolderPath);
                    }

                    foreach (var item in result.EadLipidomicsDatabases) {
                        item.Load(archive, EadLipidomicsDataBasePath, visitor, factoryGenerationVisitor, projectFolderPath);
                    }
                }
            }
            catch (InvalidDataException) {
                result = new DataBaseStorage(
                    new List<DataBaseItem<MoleculeDataBase>>(),
                    new List<DataBaseItem<ShotgunProteomicsDB>>(),
                    new List<DataBaseItem<EadLipidDatabase>>());
            }
            return result;
        }

        public void SetDataBaseMapper(DataBaseMapper mapper) {
            foreach (var db in MetabolomicsDataBases) {
                foreach (var pair in db.Pairs) {
                    mapper.Add(pair.AnnotatorID, db.DataBase);
                }
            }
            foreach (var db in ProteomicsDataBases) {
                foreach (var pair in db.Pairs) {
                    mapper.Add(pair.AnnotatorID, db.DataBase);
                }
            }
            foreach (var db in EadLipidomicsDatabases) {
                foreach (var pair in db.Pairs) {
                    mapper.Add(pair.AnnotatorID, db.DataBase);
                }
            }
        }

        public AnnotationQueryFactoryStorage CreateQueryFactories() {
            return new AnnotationQueryFactoryStorage(
                MetabolomicsDataBases.SelectMany(db => db.CreateQueryFactories()),
                    ProteomicsDataBases.SelectMany(db => db.CreateQueryFactories()),
                    EadLipidomicsDatabases.SelectMany(db => db.CreateQueryFactories()));
        }

        public static DataBaseStorage CreateEmpty() {
            return new DataBaseStorage(
                new List<DataBaseItem<MoleculeDataBase>>(),
                new List<DataBaseItem<ShotgunProteomicsDB>>(),
                new List<DataBaseItem<EadLipidDatabase>>());
        }

        public string ParameterAsSimpleText() {
            var sb = new System.Text.StringBuilder();
            foreach (var dbPair in MetabolomicsDataBases) {
                SetDataBaseParameterAsSimpleText(sb, dbPair);
            }
            foreach (var dbPair in ProteomicsDataBases) {
                SetDataBaseParameterAsSimpleText(sb, dbPair);
            }  
            foreach (var dbPair in EadLipidomicsDatabases) {
                SetDataBaseParameterAsSimpleText(sb, dbPair);
            }  
            return sb.ToString();
        }

        private void SetDataBaseParameterAsSimpleText<T>(System.Text.StringBuilder sb, DataBaseItem<T> dbPair) where T: IReferenceDataBase {
            sb.AppendLine($"DataBaseID: {dbPair.DataBaseID}");
            foreach (var annotatorPair in dbPair.Pairs) {
                sb.AppendLine($"AnnotationMethod: {annotatorPair.AnnotatorID}");
                var factory = annotatorPair.AnnotationQueryFactory;
                var parameter = factory.PrepareParameter();
                sb.Append(parameter.ParameterAsString());
            }
            sb.AppendLine();
        }
    }
}
