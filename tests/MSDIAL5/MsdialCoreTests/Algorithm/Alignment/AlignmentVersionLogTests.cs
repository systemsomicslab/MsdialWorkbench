using CompMs.Common;
using CompMs.MsdialCore.DataObj;
using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.MsdialCore.Algorithm.Alignment.Tests
{
    /// <summary>
    /// An alignment records which MS-DIAL build made it, in the result, in the project's entry for it and in a log beside
    /// it, so that a paper can name that build after newer builds have saved the project.
    /// </summary>
    [TestClass()]
    public class AlignmentVersionLogTests
    {
        private string _folder = string.Empty;

        [TestInitialize()]
        public void Initialize() {
            _folder = Path.Combine(Path.GetTempPath(), $"msdial-alignment-log-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_folder);
        }

        [TestCleanup()]
        public void Cleanup() {
            if (Directory.Exists(_folder)) {
                Directory.Delete(_folder, recursive: true);
            }
        }

        [TestMethod()]
        public void StampMarksTheResultAndItsEntryWithThisBuild() {
            var container = new AlignmentResultContainer();
            var file = new AlignmentFileBean();
            var at = new DateTime(2026, 12, 26, 14, 3, 0);

            AlignmentVersionLog.Stamp(container, file, at);

            Assert.AreEqual(MsdialBuildIdentity.PaperIdentity, container.MsdialVersion);
            Assert.AreEqual(MsdialBuildIdentity.PaperIdentity, file.MsdialVersion);
            Assert.AreEqual(at, file.AlignedAt);
        }

        [TestMethod()]
        public void TheLogGetsAHeaderOnceAndALinePerAlignment() {
            var first = Result("AlignmentResult_2026_12_26_14_00_00");
            var second = Result("AlignmentResult_2026_12_26_15_00_00");

            var path = AlignmentVersionLog.Append(first, "LCMS", 24, new DateTime(2026, 12, 26, 14, 3, 0));
            AlignmentVersionLog.Append(second, "LCMS", 12, new DateTime(2026, 12, 26, 15, 4, 5));

            Assert.AreEqual(Path.Combine(_folder, AlignmentVersionLog.FileName), path);
            var lines = File.ReadAllLines(path!, Encoding.UTF8);
            Assert.AreEqual(3, lines.Length);
            Assert.AreEqual(string.Join("\t", AlignmentVersionLog.Header), lines[0]);
            CollectionAssert.AreEqual(
                new[] { "2026-12-26 14:03:00", "AlignmentResult_2026_12_26_14_00_00", MsdialBuildIdentity.PaperIdentity, MsdialBuildIdentity.FullCommitId, MsdialBuildIdentity.BuildDate, "LCMS", "24" },
                lines[1].Split('\t'));
            StringAssert.StartsWith(lines[2], "2026-12-26 15:04:05\tAlignmentResult_2026_12_26_15_00_00\t");

            // One byte order mark at the start, none where the second line was appended.
            var bytes = File.ReadAllBytes(path!);
            Assert.AreEqual(1, CountBom(bytes));
            CollectionAssert.AreEqual(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        }

        [TestMethod()]
        public void AResultWithoutAFolderWritesNoLog() {
            Assert.IsNull(AlignmentVersionLog.Append(new AlignmentFileBean(), "LCMS", 1, DateTime.Now));
            Assert.IsNull(AlignmentVersionLog.Append(null, "LCMS", 1, DateTime.Now));
        }

        [TestMethod()]
        public void AnUnwritableLogDoesNotFailTheAlignment() {
            var path = Path.Combine(_folder, AlignmentVersionLog.FileName);
            using (new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None)) {
                Assert.IsNull(AlignmentVersionLog.Append(Result("r"), "LCMS", 1, DateTime.Now));
            }
        }

        [TestMethod()]
        public void TabsAndLineBreaksInANameDoNotBreakTheColumns() {
            var file = new AlignmentFileBean { FileName = "a\tb\nc", FilePath = Path.Combine(_folder, "x.arf") };

            var line = AlignmentVersionLog.FormatLine(file, "LCMS", 1, DateTime.Now);

            Assert.AreEqual(AlignmentVersionLog.Header.Length, line.Split('\t').Length);
            Assert.IsFalse(line.Contains('\n'));
        }

        [TestMethod()]
        public void DescribeSaysWhenTheVersionWasNotRecorded() {
            Assert.AreEqual("Aligned with MS-DIAL ver. 5.5.261105 on 2026-12-26 14:03",
                AlignmentVersionLog.Describe("MS-DIAL ver. 5.5.261105", new DateTime(2026, 12, 26, 14, 3, 30)));
            Assert.AreEqual("Aligned with MS-DIAL (GitHub commit 04d5d529)",
                AlignmentVersionLog.Describe("MS-DIAL (GitHub commit 04d5d529)", default));
            StringAssert.Contains(AlignmentVersionLog.Describe(null, default), "not recorded");
            StringAssert.Contains(AlignmentVersionLog.Describe("", default), "not recorded");
        }

        [TestMethod()]
        public void TheStampSurvivesSavingAndLoadingTheProjectEntry() {
            var file = Result("r");
            AlignmentVersionLog.Stamp(new AlignmentResultContainer(), file, new DateTime(2026, 12, 26, 14, 3, 0));

            var read = MessagePackSerializer.Deserialize<AlignmentFileBean>(MessagePackSerializer.Serialize(file));

            Assert.AreEqual(file.MsdialVersion, read.MsdialVersion);
            Assert.AreEqual(file.AlignedAt, read.AlignedAt);
            Assert.AreEqual("r", read.FileName);
        }

        /// <summary>Aligning the same data twice with one build writes the same result file.</summary>
        [TestMethod()]
        public void TheResultIsStampedTheSameAtAnyTime() {
            var earlier = new AlignmentResultContainer { AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty>(), };
            var later = new AlignmentResultContainer { AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty>(), };

            AlignmentVersionLog.Stamp(earlier, Result("a"), new DateTime(2026, 12, 26, 14, 0, 0));
            AlignmentVersionLog.Stamp(later, Result("b"), new DateTime(2027, 1, 5, 9, 30, 0));

            CollectionAssert.AreEqual(MessagePackSerializer.Serialize(earlier), MessagePackSerializer.Serialize(later));
        }

        [TestMethod()]
        public void TheStampSurvivesSavingAndLoadingTheResult() {
            var container = new AlignmentResultContainer { AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty>(), TotalAlignmentSpotCount = 3, };
            AlignmentVersionLog.Stamp(container, null, new DateTime(2026, 12, 26, 14, 3, 0));

            var read = MessagePackSerializer.Deserialize<AlignmentResultContainer>(MessagePackSerializer.Serialize(container));

            Assert.AreEqual(container.MsdialVersion, read.MsdialVersion);
            Assert.AreEqual(3, read.TotalAlignmentSpotCount);
        }

        /// <summary>A project entry written before the version was recorded reads as not recorded.</summary>
        [TestMethod()]
        public void AnEntryWrittenBeforeTheVersionWasRecordedReadsAsNotRecorded() {
            var bytes = MessagePackSerializer.Serialize(new OldAlignmentFileBean { FileID = 2, FileName = "old", FilePath = "old.arf" });

            var read = MessagePackSerializer.Deserialize<AlignmentFileBean>(bytes);

            Assert.AreEqual("old", read.FileName);
            Assert.IsTrue(string.IsNullOrEmpty(read.MsdialVersion));
            Assert.AreEqual(default, read.AlignedAt);
        }

        /// <summary>An MS-DIAL that knows keys 0-5 still opens a project whose entries carry the version.</summary>
        [TestMethod()]
        public void AnOlderMsdialReadsAnEntryWithTheVersionRecorded() {
            var file = Result("new");
            AlignmentVersionLog.Stamp(new AlignmentResultContainer(), file, DateTime.Now);

            var read = MessagePackSerializer.Deserialize<OldAlignmentFileBean>(MessagePackSerializer.Serialize(file));

            Assert.AreEqual("new", read.FileName);
            Assert.AreEqual(file.FilePath, read.FilePath);
        }

        /// <summary>A time read back from a saved project is UTC; the tooltip shows it in local time, as the log does.</summary>
        [TestMethod()]
        public void DescribeShowsATimeReadBackFromAProjectInLocalTime() {
            var local = new DateTime(2026, 12, 26, 11, 40, 0, DateTimeKind.Local);
            var file = Result("r");
            AlignmentVersionLog.Stamp(new AlignmentResultContainer(), file, local);

            var read = MessagePackSerializer.Deserialize<AlignmentFileBean>(MessagePackSerializer.Serialize(file));

            StringAssert.EndsWith(AlignmentVersionLog.Describe("v", read.AlignedAt), " on 2026-12-26 11:40");
        }

        [TestMethod()]
        public void TheCitationTextNamesTheReleaseOrTheCommit() {
            Assert.AreEqual("MS-DIAL ver. 5.5.261105", AlignmentVersionLog.CitationText("MS-DIAL ver. 5.5.261105"));
            Assert.AreEqual("MS-DIAL (GitHub commit 04d5d529)", AlignmentVersionLog.CitationText("MS-DIAL (GitHub commit 04d5d529)"));
            // Recorded by the first builds of this feature: the number is a build date, not a release, so the commit names it.
            Assert.AreEqual("MS-DIAL (GitHub commit 04d5d529)", AlignmentVersionLog.CitationText("5.5.261226+04d5d529"));
            Assert.AreEqual("MS-DIAL (GitHub commit 04d5d529)", AlignmentVersionLog.CitationText("5.5.261226-dev+04d5d529"));
            Assert.IsNull(AlignmentVersionLog.CitationText(null));
            Assert.IsNull(AlignmentVersionLog.CitationText(" "));
        }

        [TestMethod()]
        public void TheShortDescriptionSaysWhenTheVersionWasNotRecorded() {
            Assert.AreEqual("MS-DIAL ver. 5.5.261105", AlignmentVersionLog.ShortDescription("MS-DIAL ver. 5.5.261105"));
            Assert.AreEqual("MS-DIAL version not recorded", AlignmentVersionLog.ShortDescription(null));
        }

        [TestMethod()]
        public void PathOfFindsTheLogOnlyOnceItIsWritten() {
            var file = Result("r");
            Assert.IsNull(AlignmentVersionLog.PathOf(file));
            Assert.IsNull(AlignmentVersionLog.PathOf(null));
            Assert.IsNull(AlignmentVersionLog.PathOf(new AlignmentFileBean()));

            AlignmentVersionLog.Append(file, "LCMS", 1, DateTime.Now);

            Assert.AreEqual(Path.Combine(_folder, AlignmentVersionLog.FileName), AlignmentVersionLog.PathOf(file));
        }

        private AlignmentFileBean Result(string name) {
            return new AlignmentFileBean { FileName = name, FilePath = Path.Combine(_folder, name + ".arf") };
        }

        private static int CountBom(byte[] bytes) {
            var count = 0;
            for (var i = 0; i + 2 < bytes.Length; i++) {
                if (bytes[i] == 0xEF && bytes[i + 1] == 0xBB && bytes[i + 2] == 0xBF) {
                    count++;
                }
            }
            return count;
        }

        /// <summary><see cref="AlignmentFileBean"/> as it was before keys 6 and 7.</summary>
        [MessagePackObject]
        public class OldAlignmentFileBean
        {
            [Key(0)] public int FileID { get; set; }
            [Key(1)] public string FilePath { get; set; } = string.Empty;
            [Key(2)] public string FileName { get; set; } = string.Empty;
            [Key(3)] public string SpectraFilePath { get; set; } = string.Empty;
            [Key(4)] public string EicFilePath { get; set; } = string.Empty;
            [Key(5)] public string ProteinAssembledResultFilePath { get; set; } = string.Empty;
        }
    }
}
