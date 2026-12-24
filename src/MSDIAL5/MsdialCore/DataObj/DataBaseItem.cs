using CompMs.Common.DataObj.Result;
using CompMs.Common.MessagePack;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialCore.Utility;
using MessagePack;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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
            Save(archive, entryPath, timingLabel: null);
        }

        /// <param name="timingLabel">
        /// The library's label in the stage timing rows (<see cref="StageTiming.LibraryLabel"/>), never its id, which
        /// can carry a library's file name; null writes no row.
        /// </param>
        /// <param name="writeDataBase">
        /// When given, writes the library's own entry in place of <see cref="IReferenceDataBase.Save"/> (the pipelined
        /// save); the entries and their order are the same.
        /// </param>
        /// <param name="pipelineTimes">For the stage timing: what the pipeline measured for this library, when it was timed.</param>
        internal void Save(ZipArchive archive, string entryPath, string? timingLabel, Action<Stream>? writeDataBase = null, LargeListSerializeTimes? pipelineTimes = null) {
            var entry = archive.CreateEntry(Path.Combine(entryPath, DataBaseID, DataBasePath));
            if (timingLabel is null || !StageTiming.IsEnabled) {
                using (var dbStream = entry.Open()) {
                    if (writeDataBase is null) {
                        DataBase.Save(dbStream);
                    }
                    else {
                        writeDataBase(dbStream);
                    }
                }
                SaveAnnotators(archive, entryPath);
                return;
            }
            if (writeDataBase is null) {
                SaveTimed(entry, timingLabel);
            }
            else {
                SaveTimedPipelined(entry, timingLabel, writeDataBase, pipelineTimes);
            }
            using (StageTiming.Measure(timingLabel, "dbs entry annotators")) {
                SaveAnnotators(archive, entryPath);
            }
        }

        private void SaveAnnotators(ZipArchive archive, string entryPath) {
            foreach (var container in Pairs) {
                container.Save(archive, Path.Combine(entryPath, DataBaseID, AnnotatorsPath, container.AnnotatorID));
            }
        }

        /// <summary>
        /// Writes the library's entry as <see cref="Save(ZipArchive, string)"/> does, with one row for the whole entry
        /// and, for a molecule library, one each for serializing, LZ4, and the zip entry's Deflate with its write.
        /// </summary>
        /// <remarks>
        /// The Deflate row is the time the entry stream took the LZ4 chunks plus the time its closing took, which
        /// flushes the last compressed block. The bytes are the same as without the timing: the same serializer is
        /// called with the same arguments, and only reads the clock besides.
        /// </remarks>
        private void SaveTimed(ZipArchiveEntry entry, string timingLabel) {
            var times = DataBase is MoleculeDataBase ? new LargeListSerializeTimes() : null;
            using var serialize = StageTiming.Accumulate(timingLabel, "dbs entry serialize");
            using var lz4 = StageTiming.Accumulate(timingLabel, "dbs entry lz4");
            using var deflate = StageTiming.Accumulate(timingLabel, "dbs entry deflate+write");
            using (StageTiming.Measure(timingLabel, "dbs entry")) {
                var dbStream = entry.Open();
                try {
                    if (times is not null) {
                        ((MoleculeDataBase)(object)DataBase).Save(dbStream, times);
                    }
                    else {
                        DataBase.Save(dbStream);
                    }
                }
                finally {
                    var closeStart = Stopwatch.GetTimestamp();
                    dbStream.Dispose();
                    deflate.Add(Stopwatch.GetTimestamp() - closeStart, count: 0);
                }
            }
            if (times is not null) {
                serialize.Add(times.SerializeTicks);
                lz4.Add(times.CompressTicks, times.Chunks);
                lz4.SetDetail(string.Format(CultureInfo.InvariantCulture, "bytes_in={0} bytes_out={1}", times.UncompressedBytes, times.CompressedBytes));
                deflate.Add(times.WriteTicks, times.Chunks);
            }
        }

        /// <summary>
        /// The stage timing rows of an entry written through the pipeline. "dbs entry" and "dbs entry deflate+write" are the saving thread's,
        /// as in <see cref="SaveTimed"/>; "dbs entry wait" is the saving thread waiting for chunks; "dbs entry serialize"
        /// and "dbs entry lz4" are the background thread's time on this library, which overlaps the saving thread's.
        /// </summary>
        private void SaveTimedPipelined(ZipArchiveEntry entry, string timingLabel, Action<Stream> writeDataBase, LargeListSerializeTimes? times) {
            using var serialize = StageTiming.Accumulate(timingLabel, "dbs entry serialize");
            using var lz4 = StageTiming.Accumulate(timingLabel, "dbs entry lz4");
            using var deflate = StageTiming.Accumulate(timingLabel, "dbs entry deflate+write");
            using var wait = StageTiming.Accumulate(timingLabel, "dbs entry wait");
            using (StageTiming.Measure(timingLabel, "dbs entry")) {
                var dbStream = entry.Open();
                try {
                    writeDataBase(dbStream);
                }
                finally {
                    var closeStart = Stopwatch.GetTimestamp();
                    dbStream.Dispose();
                    deflate.Add(Stopwatch.GetTimestamp() - closeStart, count: 0);
                }
            }
            if (times is not null) {
                serialize.Add(times.SerializeTicks);
                lz4.Add(times.CompressTicks, times.Chunks);
                lz4.SetDetail(string.Format(CultureInfo.InvariantCulture, "bytes_in={0} bytes_out={1}", times.UncompressedBytes, times.CompressedBytes));
                deflate.Add(times.WriteTicks, times.Chunks);
                wait.Add(times.WaitTicks, times.Chunks);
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
