using CompMs.Common.Algorithm.IsotopeCalc;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.MessagePack;
using CompMs.MsdialCore.Algorithm.Annotation;
using MessagePack;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.MsdialCore.DataObj
{
    [MessagePackObject]
    public class MoleculeDataBase : IReferenceDataBase, IMatchResultRefer<MoleculeMsReference, MsScanMatchResult>
    {
        private bool _needSerialize;

        public MoleculeDataBase(IEnumerable<MoleculeMsReference> source, string id, DataBaseSource dbsource, SourceType type, string dataBaseSourceFilePath) {
            Database = new MoleculeMsReferenceCollection(source.ToList());
            Id = id;
            SourceType = type;
            DataBaseSource = dbsource;
            DataBaseSourceFilePath = dataBaseSourceFilePath;
            _needSerialize = true;
        }

        public MoleculeDataBase(IList<MoleculeMsReference> list, string id, DataBaseSource dbsource, SourceType type, string dataBaseSourceFilePath) {
            Database = new MoleculeMsReferenceCollection(list);
            Id = id;
            SourceType = type;
            DataBaseSource = dbsource;
            DataBaseSourceFilePath = dataBaseSourceFilePath;
            _needSerialize = true;
        }

        [SerializationConstructor]
        public MoleculeDataBase(string id, SourceType type, DataBaseSource dbsource, string dataBaseSourceFilePath) {
            Id = id;
            SourceType = type;
            DataBaseSource = dbsource;
            DataBaseSourceFilePath = dataBaseSourceFilePath;
            _needSerialize = true;// false;
        }

        [IgnoreMember]
        public MoleculeMsReferenceCollection Database { get; private set; }

        [Key(0)]
        public string Id { get; }
        [Key(1)]
        public SourceType SourceType { get; }
        [Key(2)]
        public DataBaseSource DataBaseSource { get; }

        /// <summary>
        /// The original path of the database file is required for output purposes, such as mzTab-M.
        /// Once the file is loaded, it is saved again separately.
        /// </summary>
        /// <remarks>
        /// No additional information beyond the original file location is retained.
        /// </remarks>
        [Key(3)]
        public string DataBaseSourceFilePath { get; } = string.Empty;

        /// <summary>
        /// What this library can say about itself when no DOI names it: how many records, how many
        /// compounds, and a digest of the records the run actually searched.
        /// </summary>
        /// <remarks>
        /// Derived rather than stored. MoleculeDataBase has some 220 construction sites, so a stored
        /// field would be an argument any of them could forget or get wrong, and a value that could
        /// fall out of step with the records beside it. Computed from <see cref="Database"/>, it
        /// cannot.
        ///
        /// Cached because a large library is hundreds of thousands of records and an export asks
        /// more than once. Cleared by <see cref="Load"/>, which is the only thing that replaces the
        /// collection.
        ///
        /// See <see cref="LibraryFingerprint"/> for why this is computed from the stored records and
        /// not from the file at <see cref="DataBaseSourceFilePath"/>.
        /// </remarks>
        [IgnoreMember]
        public int RecordCount => LibraryFingerprint.RecordCount(Database);

        [IgnoreMember]
        public int CompoundCount => _compoundCount ?? (int)(_compoundCount = LibraryFingerprint.CompoundCount(Database));
        private int? _compoundCount;

        [IgnoreMember]
        public string ContentDigest => _contentDigest ?? (_contentDigest = LibraryFingerprint.Digest(Database));
        private string _contentDigest;

        string IMatchResultRefer<MoleculeMsReference, MsScanMatchResult>.Key => Id;

        public void Save(Stream stream, bool forceSerialize = false) {
            if (_needSerialize || forceSerialize) {
                LargeListMessagePack.Serialize(stream, Database, CompactLibraryResolver.Instance);
                //_needSerialize = false;
            }
        }

        /// <summary>
        /// What <see cref="Save(Stream, bool)"/> serializes: false when it writes nothing; otherwise the records
        /// (null for a library whose records were never set, written as nil), to be written with
        /// <see cref="RecordResolver"/>.
        /// </summary>
        internal bool TryGetRecordsToSave(bool forceSerialize, out IReadOnlyList<MoleculeMsReference>? records) {
            records = Database;
            return _needSerialize || forceSerialize;
        }

        /// <summary>The resolver <see cref="Save(Stream, bool)"/> writes the records with.</summary>
        internal static IFormatterResolver RecordResolver => CompactLibraryResolver.Instance;

        /// <summary>
        /// As <see cref="Save(Stream, bool)"/>, and adds to <paramref name="times"/> how long serializing, LZ4 and the
        /// stream took. For stage timing only: the bytes written are the same.
        /// </summary>
        internal void Save(Stream stream, LargeListSerializeTimes times) {
            if (_needSerialize) {
                LargeListMessagePack.Serialize(stream, Database, CompactLibraryResolver.Instance, times);
            }
        }

        public void Load(Stream stream, string folderpath) {
            Database?.Clear();
            var db = LargeListMessagePack.Deserialize<MoleculeMsReference>(stream, CompactLibraryResolver.Instance);
            LibraryIsotopicPeaks.CorrectStored(db);
            Database = new MoleculeMsReferenceCollection(db);
            _compoundCount = null;
            _contentDigest = null;
        }

        MoleculeMsReference IMatchResultRefer<MoleculeMsReference, MsScanMatchResult>.Refer(MsScanMatchResult result) {
            if (result.LibraryID >= Database.Count
                || Database[result.LibraryID].ScanID != result.LibraryID) {
                return Database.FirstOrDefault(reference => reference.ScanID == result.LibraryID);
            }
            return Database[result.LibraryID];
        }
    }
}
