using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using MessagePack;
using MessagePack.Resolvers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace CompMs.Common.Parser.Tests
{
    [TestClass()]
    public class MspFileParserTests
    {
        [TestMethod()]
        public void WriteAsMspTest() {
            var records = new List<MoleculeMsReference>{
                new MoleculeMsReference
                {
                    Name = "Metabolite1",
                    PrecursorMz = 1234.567,
                    AdductType = AdductIon.GetAdductIon("[M+H]+"),
                    ChromXs = new ChromXs(12.34, ChromXType.RT, ChromXUnit.Min),
                    Formula = new Formula { FormulaString = "formula" },
                    SMILES = "CCCCCCCCC",
                    InChIKey = "ABCD1234",
                    Ontology = "Ontology1",
                    CollisionEnergy = 15f,
                    IonMode = IonMode.Positive,
                    InstrumentType = "Instrument1",
                    Comment = "Awesome comment",
                    DatabaseUniqueIdentifier = "DB1",
                    Spectrum = new List<SpectrumPeak>
                    {
                        new SpectrumPeak(123.45678d, 456d),
                        new SpectrumPeak(234.56789d, 567d),
                    },
                },

                new MoleculeMsReference
                {
                    Name = "Metabolite2",
                    PrecursorMz = 2345.678,
                    AdductType = AdductIon.GetAdductIon("[M+HCOO]-"),
                    ChromXs = new ChromXs(23.45, ChromXType.RT, ChromXUnit.Min),
                    Formula = new Formula { FormulaString = "formula" },
                    SMILES = "CCCCCCCCC",
                    InChIKey = "ABCD1234",
                    Ontology = "Ontology2",
                    CollisionEnergy = 15f,
                    IonMode = IonMode.Negative,
                    InstrumentType = "Instrument2",
                    DatabaseUniqueIdentifier = "DB2",
                    Spectrum = new List<SpectrumPeak>
                    {
                        new SpectrumPeak(345.67890d, 678d, "spectrum1"),
                        new SpectrumPeak(456.78901d, 789d, "spectrum2; abcdefg"),
                    },
                },

                new MoleculeMsReference
                {
                    Name = "Metabolite3",
                    PrecursorMz = 3456.789,
                    ChromXs = new ChromXs(34.56, ChromXType.RT, ChromXUnit.Min),
                    Formula = new Formula { FormulaString = "formula" },
                    SMILES = "CCCCCCCCC",
                    InChIKey = "ABCD1234",
                    CollisionEnergy = 15f,
                    IonMode = IonMode.Negative,
                },
            };

            var expected = string.Join(Environment.NewLine,
                new List<string>
                {
                    "NAME: Metabolite1",
                    "PRECURSORMZ: 1234.567",
                    "PRECURSORTYPE: [M+H]+",
                    "RETENTIONTIME: 12.34",
                    "FORMULA: formula",
                    "ONTOLOGY: Ontology1",
                    "SMILES: CCCCCCCCC",
                    "INCHIKEY: ABCD1234",
                    "INSTRUMENTTYPE: Instrument1",
                    "COLLISIONENERGY: 15",
                    "IONMODE: Positive",
                    "DatabaseUniqueIdentifier: DB1",
                    "Comment: Awesome comment",
                    "Num Peaks: 2",
                    "123.45678\t456",
                    "234.56789\t567",
                    "",
                    "NAME: Metabolite2",
                    "PRECURSORMZ: 2345.678",
                    "PRECURSORTYPE: [M+HCOO]-",
                    "RETENTIONTIME: 23.45",
                    "FORMULA: formula",
                    "ONTOLOGY: Ontology2",
                    "SMILES: CCCCCCCCC",
                    "INCHIKEY: ABCD1234",
                    "INSTRUMENTTYPE: Instrument2",
                    "COLLISIONENERGY: 15",
                    "IONMODE: Negative",
                    "DatabaseUniqueIdentifier: DB2",
                    "Comment: ",
                    "Num Peaks: 2",
                    "345.6789\t678",
                    "456.78901\t789\t\"spectrum2\"",
                    "",
                    "NAME: Metabolite3",
                    "PRECURSORMZ: 3456.789",
                    "PRECURSORTYPE: [M-H]-",
                    "RETENTIONTIME: 34.56",
                    "FORMULA: formula",
                    "ONTOLOGY: ",
                    "SMILES: CCCCCCCCC",
                    "INCHIKEY: ABCD1234",
                    "INSTRUMENTTYPE: ",
                    "COLLISIONENERGY: 15",
                    "IONMODE: Negative",
                    "DatabaseUniqueIdentifier: ",
                    "Comment: ",
                    "Num Peaks: 0",
                    "",
                    "",
                });

            var memory = new MemoryStream();
            MspFileParser.WriteAsMsp(memory, records);

            Assert.AreEqual(expected, Encoding.ASCII.GetString(memory.ToArray()));
        }

        [TestMethod]
        [DeploymentItem(@"Resources\Parser\msp_test_data.msp", @"Resources\Parser\")]
        [DataRow(@"Resources\Parser\msp_test_data.msp", 2)]
        [DeploymentItem(@"Resources\Parser\msp_name_check.msp", @"Resources\Parser\")]
        [DataRow(@"Resources\Parser\msp_name_check.msp", 12)]
        [DeploymentItem(@"Resources\Parser\msp_same_name.msp", @"Resources\Parser\")]
        [DataRow(@"Resources\Parser\msp_same_name.msp", 2)]
        [DeploymentItem(@"Resources\Parser\msp_spectra_check.msp", @"Resources\Parser\")]
        [DataRow(@"Resources\Parser\msp_spectra_check.msp", 2)]
        public void ReadMspFileTest(string testFile, int size) {
            var datas = MspFileParser.MspFileReader(testFile);
            Assert.AreEqual(size, datas.Count);
        }

        [TestMethod]
        [DeploymentItem(@"Resources\Parser\msp_spectra_check.msp", @"Resources\Parser\")]
        [DataRow(@"Resources\Parser\msp_spectra_check.msp")]
        [DeploymentItem(@"Resources\Parser\msp_name_check.msp", @"Resources\Parser\")]
        [DataRow(@"Resources\Parser\msp_name_check.msp")]
        public void ReadMspFileWithCompactTimingReadsTheSameRecordsTest(string testFile) {
            var plain = MspFileParser.MspFileReader(testFile, compactSpectra: true);
            var calls = 0;
            var timed = MspFileParser.MspFileReader(testFile, compactSpectra: true, compactTicks: ticks => {
                Assert.IsTrue(ticks >= 0);
                calls++;
            });

            Assert.AreEqual(plain.Count, timed.Count);
            Assert.AreEqual(plain.Count, calls, "One timing per record compacted.");
            var plainText = new MemoryStream();
            MspFileParser.WriteAsMsp(plainText, plain);
            var timedText = new MemoryStream();
            MspFileParser.WriteAsMsp(timedText, timed);
            CollectionAssert.AreEqual(plainText.ToArray(), timedText.ToArray());
            for (var i = 0; i < plain.Count; i++) {
                Assert.AreEqual(plain[i].ScanID, timed[i].ScanID);
            }

            var notCompacted = 0;
            MspFileParser.MspFileReader(testFile, compactSpectra: false, compactTicks: _ => notCompacted++);
            Assert.AreEqual(0, notCompacted, "Nothing to time when nothing is compacted.");
        }

        [TestMethod]
        public void GetAdductsPerSolventType()
        {
            var queries = new List<string>
            {
                "PC_[M+HCO3]-",
                "LPC_[M+HCO3]-",
                "SM_[M+HCO3]-",
                "PE_[M-H]-",
                "PA_[M-H]-"
            };
            var record1 = new MoleculeMsReference
            {
                Name = "Metabolite1",
                PrecursorMz = 1234.567,
                AdductType = AdductIon.GetAdductIon("[M+HCO3]-"),
                ChromXs = new ChromXs(12.34, ChromXType.RT, ChromXUnit.Min),
                Formula = new Formula { FormulaString = "formula" },
                SMILES = "CCCCCCCCC",
                InChIKey = "ABCD1234",
                Ontology = "PC",
                CollisionEnergy = 15f,
                IonMode = IonMode.Negative,
                InstrumentType = "Instrument1",
                Comment = "Awesome comment",
                DatabaseUniqueIdentifier = "DB1",
                Spectrum = new List<SpectrumPeak> {
                    new SpectrumPeak(123.45678d, 456d),
                    new SpectrumPeak(234.56789d, 567d),
                },
                CompoundClass = "PC"
            };
            Assert.IsTrue(MspFileParser.queryCheck(record1, queries, IonMode.Negative, SolventType.NH4HCO3, CollisionType.CID));

            var record2 = new MoleculeMsReference
            {
                Name = "Metabolite1",
                PrecursorMz = 1234.567,
                AdductType = AdductIon.GetAdductIon("[M-H]-"),
                ChromXs = new ChromXs(12.34, ChromXType.RT, ChromXUnit.Min),
                Formula = new Formula { FormulaString = "formula" },
                SMILES = "CCCCCCCCC",
                InChIKey = "ABCD1234",
                Ontology = "PA",
                CollisionEnergy = 15f,
                IonMode = IonMode.Negative,
                InstrumentType = "Instrument1",
                Comment = "Awesome comment",
                DatabaseUniqueIdentifier = "DB1",
                Spectrum = new List<SpectrumPeak> {
                    new SpectrumPeak(123.45678d, 456d),
                    new SpectrumPeak(234.56789d, 567d),
                },
                CompoundClass = "PA"
            };
            Assert.IsTrue(MspFileParser.queryCheck(record2, queries, IonMode.Negative, SolventType.NH4HCO3, CollisionType.CID));

            var record3 = new MoleculeMsReference
            {
                Name = "Metabolite3",
                PrecursorMz = 1234.567,
                AdductType = AdductIon.GetAdductIon("[M+HCOO]-"),
                ChromXs = new ChromXs(12.34, ChromXType.RT, ChromXUnit.Min),
                Formula = new Formula { FormulaString = "formula" },
                SMILES = "CCCCCCCCC",
                InChIKey = "ABCD1234",
                Ontology = "PC",
                CollisionEnergy = 15f,
                IonMode = IonMode.Negative,
                InstrumentType = "Instrument1",
                Comment = "Awesome comment",
                DatabaseUniqueIdentifier = "DB1",
                Spectrum = new List<SpectrumPeak> {
                    new SpectrumPeak(123.45678d, 456d),
                    new SpectrumPeak(234.56789d, 567d),
                },
                CompoundClass = "PC"
            };
            Assert.IsFalse(MspFileParser.queryCheck(record3, queries, IonMode.Negative, SolventType.NH4HCO3, CollisionType.CID)); 

            var record4 = new MoleculeMsReference
            {
                Name = "Metabolite1",
                PrecursorMz = 1234.567,
                AdductType = AdductIon.GetAdductIon("[M+CH3COO]-"),
                ChromXs = new ChromXs(12.34, ChromXType.RT, ChromXUnit.Min),
                Formula = new Formula { FormulaString = "formula" },
                SMILES = "CCCCCCCCC",
                InChIKey = "ABCD1234",
                Ontology = "PC",
                CollisionEnergy = 15f,
                IonMode = IonMode.Negative,
                InstrumentType = "Instrument1",
                Comment = "Awesome comment",
                DatabaseUniqueIdentifier = "DB1",
                Spectrum = new List<SpectrumPeak> {
                    new SpectrumPeak(123.45678d, 456d),
                    new SpectrumPeak(234.56789d, 567d),
                },
                CompoundClass = "PC"
            };
            Assert.IsFalse(MspFileParser.queryCheck(record4, queries, IonMode.Negative, SolventType.NH4HCO3, CollisionType.CID));
        }
        // ---- Today's reader against the 3dd53d4c9 reader (MspFileParserBaseline), on the inputs whose handling
        // ---- the index-scan tokeniser must not change: same records, same exceptions, same lines consumed.

        private const string Bom = "\uFEFF";

        private static string Record(string name, string peakSection, string numPeaks = null) {
            var lines = new List<string> {
                "NAME: " + name,
                "PRECURSORMZ: 301.1",
                "PRECURSORTYPE: [M-H]-",
                "FORMULA: C10H20O5",
                "IONMODE: Negative",
            };
            if (numPeaks != null) { lines.Add("Num Peaks: " + numPeaks); }
            lines.Add(peakSection);
            return string.Join("\n", lines) + "\n";
        }

        private static (List<MoleculeMsReference> Records, Exception Error) Outcome(Func<List<MoleculeMsReference>> read) {
            try { return (read(), null); }
            catch (Exception ex) { return (null, ex); }
        }

        private static void AssertSameException(Exception expected, Exception actual, string label) {
            Assert.IsNotNull(actual, $"{label}: the baseline threw {expected.GetType().Name} ({expected.Message}), today's reader did not");
            Assert.AreEqual(expected.GetType(), actual.GetType(), $"{label}: exception type ({actual.Message})");
            Assert.AreEqual(expected.Message, actual.Message, $"{label}: exception message");
        }

        private static string CompactKind(MoleculeMsReference record) {
            var field = typeof(MoleculeMsReference).GetField("_compactSpectrum", BindingFlags.Instance | BindingFlags.NonPublic);
            return field.GetValue(record)?.GetType().Name ?? "none";
        }

        private static byte[] SerializeRecord(MoleculeMsReference record) {
            return MessagePackSerializer.Serialize(record.CreateSerializationCopy(), MessagePackSerializerOptions.Standard.WithResolver(StandardResolver.Instance));
        }

        private static void AssertSamePeaks(List<SpectrumPeak> expected, List<SpectrumPeak> actual, string label) {
            Assert.AreEqual(expected.Count, actual.Count, $"{label}: peak count");
            var properties = typeof(SpectrumPeak).GetProperties(BindingFlags.Instance | BindingFlags.Public);
            for (var i = 0; i < expected.Count; i++) {
                Assert.AreNotSame(expected[i], actual[i]);
                foreach (var property in properties) {
                    Assert.AreEqual(property.GetValue(expected[i]), property.GetValue(actual[i]), $"{label}: peak {i} {property.Name}");
                }
            }
        }

        private static void AssertSameRecords(List<MoleculeMsReference> expected, List<MoleculeMsReference> actual, string label) {
            Assert.AreEqual(expected.Count, actual.Count, $"{label}: record count");
            for (var i = 0; i < expected.Count; i++) {
                Assert.AreEqual(CompactKind(expected[i]), CompactKind(actual[i]), $"{label}: record {i} storage");
                if (!expected[i].IsSpectrumCompact) {
                    AssertSamePeaks(expected[i].Spectrum, actual[i].Spectrum, $"{label}: record {i}");
                }
                CollectionAssert.AreEqual(SerializeRecord(expected[i]), SerializeRecord(actual[i]), $"{label}: record {i} bytes");
                Assert.AreEqual(CompactKind(expected[i]), CompactKind(actual[i]), $"{label}: record {i} storage after serialising");
            }
        }

        private static void AssertReadsLikeBaseline(byte[] content, string label) {
            var path = Path.GetTempFileName();
            try {
                File.WriteAllBytes(path, content);
                foreach (var compact in new[] { false, true }) {
                    var expected = Outcome(() => MspFileParserBaseline.MspFileReader(path, compact));
                    var actual = Outcome(() => MspFileParser.MspFileReader(path, compact));
                    var name = $"{label} (compact {compact})";
                    if (expected.Error != null) {
                        AssertSameException(expected.Error, actual.Error, name);
                    }
                    else {
                        Assert.IsNull(actual.Error, $"{name}: today's reader threw {actual.Error?.GetType().Name} ({actual.Error?.Message}), the baseline did not");
                        AssertSameRecords(expected.Records, actual.Records, name);
                    }
                }
            }
            finally {
                File.Delete(path);
            }
        }

        private static void AssertReadsLikeBaseline(string text, string label) {
            AssertReadsLikeBaseline(Encoding.UTF8.GetBytes(text), label);
        }

        private sealed class CountingReader : StreamReader
        {
            public CountingReader(byte[] content) : base(new MemoryStream(content), Encoding.UTF8) { }
            public int ReadLineCalls { get; private set; }
            public override string ReadLine() {
                ReadLineCalls++;
                return base.ReadLine();
            }
        }

        // ReadSpectrum itself, on a reader that counts its lines: the same peaks or exception, after the same lines,
        // and the same text left for the next record.
        private static void AssertSpectrumLikeBaseline(string numPeaks, string peakText, string label) {
            var content = Encoding.UTF8.GetBytes(peakText);
            var expectedReader = new CountingReader(content);
            var actualReader = new CountingReader(content);
            List<SpectrumPeak> expected = null, actual = null;
            Exception expectedError = null, actualError = null;
            try { expected = MspFileParserBaseline.ReadSpectrum(expectedReader, numPeaks); } catch (Exception ex) { expectedError = ex; }
            try { actual = MspFileParser.ReadSpectrum(actualReader, numPeaks); } catch (Exception ex) { actualError = ex; }
            if (expectedError != null) {
                AssertSameException(expectedError, actualError, label);
            }
            else {
                Assert.IsNull(actualError, $"{label}: today's reader threw {actualError?.GetType().Name} ({actualError?.Message})");
                AssertSamePeaks(expected, actual, label);
            }
            Assert.AreEqual(expectedReader.ReadLineCalls, actualReader.ReadLineCalls, $"{label}: lines read");
            Assert.AreEqual(expectedReader.ReadToEnd(), actualReader.ReadToEnd(), $"{label}: text left");
        }

        [DataTestMethod]
        [DataRow("100\t\u0663\u0664", DisplayName = "non-ASCII digit token: FormatException")]
        [DataRow("\u0661\u0662 5", DisplayName = "non-ASCII digits first")]
        [DataRow("100 \u00BD", DisplayName = "vulgar fraction is a number character")]
        [DataRow("100 2\u00B2", DisplayName = "superscript digit inside a token")]
        [DataRow("-3 1e5\n7 8", DisplayName = "minus and e end tokens")]
        [DataRow("100,200;300\t400 500 600\n700 800", DisplayName = "several pairs per line, mixed separators")]
        [DataRow("50 60\n100 200 \"frag 12 34\"\n300 400", DisplayName = "quoted comment with digits and spaces")]
        [DataRow("50 60 \"a_f_b_f_c\"\n70 80 \"_f_x\"\n90 95 \"\"", DisplayName = "comment cut at _f_; empty comment")]
        [DataRow("50 60\n100 20\"x\"0\n", DisplayName = "comment inside a token joins its two halves")]
        [DataRow("50 60\n100 200\"x\"", DisplayName = "token pending at a line-ending comment is dropped")]
        [DataRow("50 60 \"one\" \"two\"\n70 80", DisplayName = "two comments: the last wins")]
        [DataRow("100 200 \"abc", DisplayName = "unterminated quote: IndexOutOfRangeException")]
        [DataRow("100 200 \"", DisplayName = "quote as the last character")]
        [DataRow("\"abc\" 100 200", DisplayName = "comment before any peak: ArgumentOutOfRangeException")]
        [DataRow("100 200", DisplayName = "token at the end of the line")]
        [DataRow("100 200.", DisplayName = "dot at the end of the line")]
        [DataRow("100 200\t\n300 400 ", DisplayName = "separator at the end of the line")]
        [DataRow("1.2.3 4", DisplayName = "two dots: FormatException")]
        [DataRow(". 4", DisplayName = "a lone dot: FormatException")]
        [DataRow("100\n200 300\n400", DisplayName = "a mass alone on a line is forgotten")]
        [DataRow("300 1\n100 2\n200 3\n100 4\n300 5", DisplayName = "unsorted with duplicate masses")]
        [DataRow("100 0\n0 5\n0.0 6\n65535 65535\n65536 1", DisplayName = "zero and 16-bit edge values")]
        [DataRow("123456789012345678901234567890123456789012345678901234567890 1", DisplayName = "huge token")]
        [DataRow("   \n100 200", DisplayName = "a whitespace line is read, not a stop")]
        public void ReadSpectrum_TokenisesAsTheBaseline(string peakText) {
            foreach (var numPeaks in new[] { "0", "1", "2", "3", "5", "50", "-1", "x", " 4 " }) {
                AssertSpectrumLikeBaseline(numPeaks, peakText + "\nNAME: next\nPRECURSORMZ: 1\n", $"Num Peaks {numPeaks}");
                AssertSpectrumLikeBaseline(numPeaks, peakText + "\n\nNAME: next\n", $"Num Peaks {numPeaks}, blank line");
                AssertSpectrumLikeBaseline(numPeaks, peakText, $"Num Peaks {numPeaks}, end of file");
                AssertReadsLikeBaseline(Bom + Record("a", peakText, numPeaks) + "\n" + Record("b", "10 20\n30 40", "2"), $"Num Peaks {numPeaks}");
            }
        }

        [TestMethod]
        public void MspFileReader_RecordQuirksAsTheBaseline() {
            // Num Peaks larger than the peaks listed, stopped by a blank line.
            AssertReadsLikeBaseline(Record("a", "10 20\n30 40\n", "5") + Record("b", "50 60", "1"), "short, blank line");
            // Num Peaks larger than the peaks listed and no blank line: the next NAME: line is read as peak text.
            AssertReadsLikeBaseline(Record("a", "10 20\n30 40", "5") + Record("b 123 456", "50 60", "1"), "short, no blank line");
            AssertReadsLikeBaseline(Record("a", "10 20", "4") + Record("b", "50 60", "1"), "short, no blank line, fields read as peaks");
            // No Num Peaks: the record runs on into the next one, whose NAME overwrites this one's.
            AssertReadsLikeBaseline(Record("a", "COMMENT: no peaks") + Record("b", "50 60", "1"), "no Num Peaks");
            // A field line without ':' throws in ReadMspField.
            AssertReadsLikeBaseline(Record("a", "10 20", "1") + "NAME: b\nTHIS LINE HAS NO COLON\nNum Peaks: 1\n1 2\n", "field without colon");
            // Comment lines, empty and whitespace lines between and inside records.
            AssertReadsLikeBaseline("# header\n\n" + Record("a", "10 20", "1") + "   \n#x\n" + Record("b", "50 60", "1"), "comment lines");
            // MS1 isotope block then MS2 (mstype), read through the public ReadSpectrum.
            AssertReadsLikeBaseline("NAME: m\nMSTYPE: MS1\nNum Peaks: 2\n100 50\n101 5\nMSTYPE: MS2\nNum Peaks: 2\n80 10\n60 20\n\n" + Record("b", "50 60", "1"), "mstype ms1 and ms2");
            AssertReadsLikeBaseline("NAME: m\nMSTYPE: MS2\nNum Peaks: 2\n80 10\n60 20\n", "mstype ms2");
            // Integer peaks (packed when compact), fractional peaks, and a mix.
            AssertReadsLikeBaseline(Record("int", "100 999\n50 1\n70 0", "3") + Record("frac", "100.5 999\n50 1.25", "2") + Record("mix", "100 999\n50.5 1", "2"), "packing");
            // Num Peaks 0 and unreadable.
            AssertReadsLikeBaseline(Record("zero", "", "0") + Record("bad", "10 20", "many") + Record("c", "1 2", "1"), "Num Peaks 0 and unreadable");
        }

        [DataTestMethod]
        [DataRow("\n", DisplayName = "LF")]
        [DataRow("\r\n", DisplayName = "CRLF")]
        public void MspFileReader_LineEndingsAndBom(string newline) {
            var text = Record("a", "10 20\n30 40", "2") + "\n" + Record("b", "50 60 \"c\"", "1");
            text = text.Replace("\n", newline);
            AssertReadsLikeBaseline(text, "no BOM");
            AssertReadsLikeBaseline(Bom + text, "BOM at offset 0");
            // A concatenated file: a BOM in front of a later NAME: and in front of a '#' line (culture-sensitive tests).
            AssertReadsLikeBaseline(Bom + text + newline + Bom + Record("c", "70 80", "1").Replace("\n", newline), "U+FEFF before NAME:");
            AssertReadsLikeBaseline(Bom + text + newline + Bom + "# comment" + newline + Record("d", "70 80", "1").Replace("\n", newline), "U+FEFF before #");
            AssertReadsLikeBaseline(Bom + Record("e", "10 20", "1").Replace("\n", newline).Replace("PRECURSORMZ", Bom + "PRECURSORMZ"), "U+FEFF before a field name");
            // Without a BOM the reader decodes ASCII: a non-ASCII byte becomes '?'.
            var latin = Encoding.UTF8.GetBytes(Record("f", "10 20 \"\u00E9\"\n30 \u0663", "2").Replace("\n", newline));
            AssertReadsLikeBaseline(latin, "non-ASCII bytes without a BOM");
        }

        [TestMethod]
        public void MspFileReader_LargeUnsortedSpectraAsTheBaseline() {
            var random = new Random(20261216);
            var records = new StringBuilder();
            for (var r = 0; r < 40; r++) {
                var count = random.Next(1, 400);
                var lines = new List<string>();
                for (var i = 0; i < count; i++) {
                    // Few distinct masses, so many ties; integers and fractions.
                    var mass = random.Next(3) == 0 ? random.Next(20).ToString() : (random.Next(2000) / 8.0).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    lines.Add(mass + (random.Next(2) == 0 ? "\t" : " ") + random.Next(1000));
                }
                records.Append(Record("r" + r, string.Join("\n", lines), count.ToString()));
                records.Append("\n");
            }
            AssertReadsLikeBaseline(records.ToString(), "large unsorted spectra");
        }

        private static string RandomPeakLine(Random random) {
            // Weighted toward digits and separators; includes every character class the tokeniser distinguishes.
            const string common = "0123456789012345678901234567890123456789....    \t\t,;";
            const string rare = "\"\"-eE+_fa\u0663\u00BD\u00B2\u2167\u00A0x";
            var length = random.Next(0, 24);
            var chars = new char[length];
            for (var i = 0; i < length; i++) {
                chars[i] = random.Next(10) == 0 ? rare[random.Next(rare.Length)] : common[random.Next(common.Length)];
            }
            return new string(chars);
        }

        [TestMethod]
        public void ReadSpectrum_RandomLinesAsTheBaseline() {
            var random = new Random(1216);
            var numPeaks = new[] { "0", "1", "2", "3", "4", "7", "-2", "z" };
            for (var c = 0; c < 4000; c++) {
                var lineCount = random.Next(0, 7);
                var lines = new List<string>();
                for (var i = 0; i < lineCount; i++) {
                    lines.Add(random.Next(12) == 0 ? string.Empty : RandomPeakLine(random));
                }
                var text = string.Join("\n", lines) + "\nNAME: next\n";
                AssertSpectrumLikeBaseline(numPeaks[random.Next(numPeaks.Length)], text, $"case {c}");
            }
        }

        [TestMethod]
        public void MspFileReader_RandomRecordsAsTheBaseline() {
            var random = new Random(16);
            for (var file = 0; file < 300; file++) {
                var text = new StringBuilder(Bom);
                var recordCount = random.Next(1, 6);
                for (var r = 0; r < recordCount; r++) {
                    var lines = new List<string>();
                    for (var i = random.Next(0, 6); i > 0; i--) {
                        lines.Add(random.Next(15) == 0 ? string.Empty : RandomPeakLine(random));
                    }
                    text.Append(Record("r" + r, string.Join("\n", lines), random.Next(8) == 0 ? null : random.Next(0, 6).ToString()));
                    if (random.Next(2) == 0) { text.Append("\n"); }
                }
                AssertReadsLikeBaseline(text.ToString(), $"file {file}");
            }
        }

        [TestMethod]
        public void MspFileReader_PublicTestFilesAsTheBaseline() {
            foreach (var file in Directory.GetFiles(Path.Combine("Resources", "Parser"), "*.msp")) {
                AssertReadsLikeBaseline(File.ReadAllBytes(file), Path.GetFileName(file));
            }
        }

    }
}