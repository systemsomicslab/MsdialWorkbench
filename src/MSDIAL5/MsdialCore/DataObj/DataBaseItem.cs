using CompMs.Common.DataObj.Result;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.Parser;
using MessagePack;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace CompMs.MsdialCore.DataObj
{
    [MessagePackObject]
    public sealed class DataBaseItem<TDataBase> where TDataBase: IReferenceDataBase
    {
        public DataBaseItem(
            TDataBase dataBase,
            List<IAnnotatorParameterPair<TDataBase>> pairs) {
            DataBase = dataBase;
            Pairs = pairs;
            PairsForSerialization = pairs;
        }

        [SerializationConstructor]
        public DataBaseItem(
            TDataBase dataBase,
            IReadOnlyList<IAnnotatorParameterPair> pairsForSerialization) {
            DataBase = dataBase;
            Pairs = pairsForSerialization.Cast<IAnnotatorParameterPair<TDataBase>>().ToList();
            PairsForSerialization = Pairs;
        }

        [IgnoreMember]
        public string DataBaseID => DataBase.Id;

        [Key("DataBase")]
        public TDataBase DataBase { get; }

        [IgnoreMember]
        public List<IAnnotatorParameterPair<TDataBase>> Pairs { get; }

        [Key("Pairs")]
        public IReadOnlyList<IAnnotatorParameterPair> PairsForSerialization { get; }

        private static readonly string DataBasePath = "DataBase";
        private static readonly string AnnotatorsPath = "Annotators";

        public void Save(ZipArchive archive, string entryPath) {
            Save(archive, entryPath, writeDataBase: null);
        }

        /// <summary>
        /// Writes the item's entries as <see cref="Save(ZipArchive, string)"/> does, in the same order, with
        /// <paramref name="writeDataBase"/>, when given, writing the library's own entry in place of
        /// <see cref="IReferenceDataBase.Save"/>.
        /// </summary>
        internal void Save(ZipArchive archive, string entryPath, Action<Stream>? writeDataBase) {
            var entry = archive.CreateEntry(Path.Combine(entryPath, DataBaseID, DataBasePath));
            using (var dbStream = entry.Open()) {
                if (writeDataBase is null) {
                    DataBase.Save(dbStream);
                }
                else {
                    writeDataBase(dbStream);
                }
            }
            foreach (var container in Pairs) {
                container.Save(archive, Path.Combine(entryPath, DataBaseID, AnnotatorsPath, container.AnnotatorID));
            }
        }

        public void Load(ZipArchive archive, string entryPath, ILoadAnnotatorVisitor visitor, IAnnotationQueryFactoryGenerationVisitor factoryGenerationVisitor, string projectFolderPath) {
            if (TryCurrentLoad(archive, entryPath, visitor, factoryGenerationVisitor, projectFolderPath)) {
                return;
            }
            if (TryOldLoad(archive, entryPath, visitor, factoryGenerationVisitor, projectFolderPath)) {
                return;
            }
        }

        private bool TryOldLoad(ZipArchive archive_, string entryPath, ILoadAnnotatorVisitor visitor, IAnnotationQueryFactoryGenerationVisitor factoryGenerationVisitor, string projectFolderPath) {
            string dataBaseItemPath = Path.Combine(entryPath, DataBaseID);
            var dataBaseItemEntry = GetEntry(archive_, dataBaseItemPath);
            if (dataBaseItemEntry is null) {
                return false;
            }
            using (var dataBaseItemStream = dataBaseItemEntry.Open())
            using (var archive = new ZipArchive(dataBaseItemStream, ZipArchiveMode.Read, leaveOpen: true))
            {
                ZipArchiveEntry dataBaseEntry = archive.GetEntry(DataBasePath);
                if (dataBaseEntry is null) {
                    return false;
                }
                using (var stream = dataBaseEntry.Open()) {
                    DataBase.Load(stream, projectFolderPath);
                }
                foreach (var container in Pairs) {
                    var annotatorEntryPath = Path.Combine(AnnotatorsPath, container.AnnotatorID);
                    container.Load(archive, annotatorEntryPath, visitor, factoryGenerationVisitor, DataBase);
                }
            }
            return true;
        }

        // 2023/01/04 added.
        private bool TryCurrentLoad(ZipArchive archive, string entryPath, ILoadAnnotatorVisitor visitor, IAnnotationQueryFactoryGenerationVisitor factoryGenerationVisitor, string projectFolderPath) {
            string itemPath = Path.Combine(entryPath, DataBaseID);
            string dataBaseEntryPath = Path.Combine(itemPath, DataBasePath);
            ZipArchiveEntry dataBaseEntry = GetEntry(archive, dataBaseEntryPath);
            if (dataBaseEntry is null) {
                return false;
            }
            using (var stream = dataBaseEntry.Open()) {
                DataBase.Load(stream, projectFolderPath);
            }
            string annotatorsEntryPath = Path.Combine(itemPath, AnnotatorsPath);
            foreach (var container in Pairs) {
                var annotatorEntryPath = Path.Combine(annotatorsEntryPath, container.AnnotatorID);
                container.Load(archive, annotatorEntryPath, visitor, factoryGenerationVisitor, DataBase);
            }
            return true;
        }

        // Entry names are built with Path.Combine, so they carry the separator of the platform that saved the project:
        // "MetabolomicsDB/MspDB/DataBase" from Linux, "MetabolomicsDB\MspDB\DataBase" from Windows.
        // ZipArchive.GetEntry matches names exactly, so the entry is also looked up under the other separator.
        private static ZipArchiveEntry? GetEntry(ZipArchive archive, string entryName) {
            return archive.GetEntry(entryName)
                ?? archive.GetEntry(entryName.Replace('\\', '/'))
                ?? archive.GetEntry(entryName.Replace('/', '\\'));
        }

        public List<IAnnotationQueryFactory<MsScanMatchResult>> CreateQueryFactories() {
            return Pairs.Select(pair => pair.AnnotationQueryFactory).ToList();
        }
    }
}
