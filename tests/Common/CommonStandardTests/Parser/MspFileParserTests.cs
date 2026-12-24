using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using MessagePack;
using MessagePack.Resolvers;
using CompMs.Common.Lipidomics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace CompMs.Common.Parser.Tests
{
    [TestClass()]
    public class MspFileParserTests
    {
        [DataTestMethod]
        [DataRow("COMPOUNDCLASS", "PC_d5", "PC[D5]")]
        [DataRow("COMPOUNDCLASS", "PC[D5]", "PC_d5")]
        [DataRow("ONTOLOGY", "PC[D5]", "PC[D5]")]
        public void LbmReaderMatchesBothClassNamesAndPreservesInput(string field, string id, string header)
        {
            var file = Path.GetTempFileName();
            try {
                var name = header + " 16:0/18:1";
                File.WriteAllText(file, $"NAME: {name}\n{field}: {id}\nPRECURSORTYPE: [M+H]+\nIONMODE: Positive\nNum Peaks: 1\n123.4 100\n\n");
                var query = new LbmQuery { LbmClass = LbmClass.PC_d5, AdductType = AdductIon.GetAdductIon("[M+H]+"), IsSelected = true };
                var queries = new List<LbmQuery> { query };
                var records = MspFileParser.LbmFileReader(file, queries, IonMode.Positive, SolventType.CH3COONH4, CollisionType.CID);
                Assert.AreEqual(1, records.Count);
                Assert.AreEqual(name, records[0].Name);
                Assert.AreEqual(id, records[0].OntologyOrCompoundClass);
                var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(records[0]);
                Assert.IsTrue(molecule.IsValidatedFormat);
                Assert.AreEqual(LbmClass.PC_d5, molecule.LipidClass);
                Assert.AreEqual(34, molecule.TotalCarbonCount);
                Assert.AreEqual(1, molecule.TotalDoubleBondCount);
                query.LbmClass = LbmClass.PC;
                Assert.AreEqual(0, MspFileParser.LbmFileReader(file, queries, IonMode.Positive, SolventType.CH3COONH4, CollisionType.CID).Count);
            }
            finally {
                File.Delete(file);
            }
        }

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

        // ---- The formula memo: a formula text read once per MspFileReader call, copied into later records.

        private static string FormulaRecord(string name, string formula) {
            return $"NAME: {name}\nPRECURSORMZ: 301.1\nFORMULA: {formula}\nNum Peaks: 2\n100 10\n200 20\n\n";
        }

        private static string[] Element2CountKeys(Formula formula) {
            return formula.Element2Count is null ? null : new List<string>(formula.Element2Count.Keys).ToArray();
        }

        private static byte[] SerializeFormula(Formula formula) {
            return MessagePackSerializer.Serialize(formula, MessagePackSerializerOptions.Standard.WithResolver(StandardResolver.Instance));
        }

        private static readonly string[] RepeatedFormulas = {
            "C6H12O6", "C10H20O5", "C6H12O6", "C42H82NO8P", "C10H20O5", "C6H12O6", "c6h12o6", "C6H12O6",
            "C3H7NO2S", "C6H12O6_2TMS", "C6H12O6_1MEOX_2TMS", "C6H12O6_2TMS", "[13C]6H12O6", "C5[2H]3H7O2", "[13C]6H12O6",
            "C12H8Cl2Br2F", "C12H8Cl2Br2F", "C5H10Se", "C5H10Se", "C2H6OSi", "CH5I", "CH5I",
            "Unknown", "null", "Unknown", "P", "P", "Si2", "Si2", "Xx", "Xx", "123", "123", "C", "C", "H2", "H2O", "H2O",
        };

        [TestMethod]
        public void MspFileReader_RepeatedFormulasAsTheBaseline() {
            var text = new StringBuilder();
            for (var i = 0; i < RepeatedFormulas.Length; i++) {
                text.Append(FormulaRecord("r" + i, RepeatedFormulas[i]));
            }
            // A record with two formula lines: the second, unreadable one, replaces the formula and keeps the profile.
            text.Append("NAME: twice\nFORMULA: C6H12O6\nFORMULA: Unknown\nNum Peaks: 1\n100 10\n\n");
            text.Append("NAME: twice again\nFORMULA: Unknown\nFORMULA: C6H12O6\nNum Peaks: 1\n100 10\n\n");
            text.Append(FormulaRecord("last", "C6H12O6"));

            var consoleOut = Console.Out;
            try {
                Console.SetOut(new StringWriter());
                AssertReadsLikeBaseline(text.ToString(), "repeated formulas");
            }
            finally {
                Console.SetOut(consoleOut);
            }

            var expectedConsole = new StringWriter();
            var actualConsole = new StringWriter();

            var path = Path.GetTempFileName();
            try {
                File.WriteAllText(path, text.ToString());
                List<MoleculeMsReference> expected;
                try {
                    Console.SetOut(expectedConsole);
                    expected = MspFileParserBaseline.MspFileReader(path, true);
                    Console.SetOut(actualConsole);
                    var actual = MspFileParser.MspFileReader(path, true);
                    Console.SetOut(consoleOut);
                    Assert.AreEqual(expectedConsole.ToString(), actualConsole.ToString(), "console output");
                    Assert.AreEqual(expected.Count, actual.Count);
                    for (var i = 0; i < expected.Count; i++) {
                        if (expected[i].Formula is null) {
                            Assert.IsNull(actual[i].Formula, $"record {i}");
                        }
                        else {
                            CollectionAssert.AreEqual(Element2CountKeys(expected[i].Formula), Element2CountKeys(actual[i].Formula), $"record {i} element order");
                            CollectionAssert.AreEqual(SerializeFormula(expected[i].Formula), SerializeFormula(actual[i].Formula), $"record {i} formula bytes");
                        }
                        Assert.AreEqual(expected[i].IsotopicPeaks.Count, actual[i].IsotopicPeaks.Count, $"record {i} isotopic peaks");
                        for (var j = 0; j < expected[i].IsotopicPeaks.Count; j++) {
                            foreach (var property in typeof(IsotopicPeak).GetProperties(BindingFlags.Instance | BindingFlags.Public)) {
                                Assert.AreEqual(property.GetValue(expected[i].IsotopicPeaks[j]), property.GetValue(actual[i].IsotopicPeaks[j]), $"record {i} isotope {j} {property.Name}");
                            }
                        }
                    }

                    // No record shares a Formula, an element dictionary, an isotope list or an isotopic peak.
                    var seen = new HashSet<object>(ReferenceComparer.Instance);
                    foreach (var record in actual) {
                        if (record.Formula != null) {
                            Assert.IsTrue(seen.Add(record.Formula), $"{record.Name}: Formula shared");
                            Assert.IsTrue(seen.Add(record.Formula.Element2Count), $"{record.Name}: Element2Count shared");
                        }
                        Assert.IsTrue(seen.Add(record.IsotopicPeaks), $"{record.Name}: IsotopicPeaks shared");
                        foreach (var peak in record.IsotopicPeaks) {
                            Assert.IsTrue(seen.Add(peak), $"{record.Name}: IsotopicPeak shared");
                        }
                    }
                }
                finally {
                    Console.SetOut(consoleOut);
                }
            }
            finally {
                File.Delete(path);
            }
        }

        [DataTestMethod]
        [DataRow("C6_99999999999TMS", DisplayName = "TMS count overflow: OverflowException")]
        [DataRow("C6H12O6_\u0661TMS", DisplayName = "non-ASCII TMS digit: FormatException")]
        public void MspFileReader_FormulaExceptionsAsTheBaseline(string formula) {
            AssertReadsLikeBaseline(FormulaRecord("ok", "C6H12O6") + FormulaRecord("bad", formula) + FormulaRecord("bad again", formula), formula);
        }

        [TestMethod]
        public void FormulaMemo_KeepsReadableFormulasOnlyAndHandsOutCopies() {
            var memo = new MspFormulaMemo();
            var first = new MoleculeMsReference();
            MspFileParser.SetFormula(first, "C6H12O6", memo);
            Assert.AreEqual(1, memo.Count);

            var second = new MoleculeMsReference();
            MspFileParser.SetFormula(second, "C6H12O6", memo);
            Assert.AreEqual(1, memo.Count);
            Assert.AreNotSame(first.Formula, second.Formula);
            Assert.AreNotSame(first.Formula.Element2Count, second.Formula.Element2Count);
            Assert.AreNotSame(first.IsotopicPeaks, second.IsotopicPeaks);
            Assert.IsTrue(first.IsotopicPeaks.Count > 0);
            for (var i = 0; i < first.IsotopicPeaks.Count; i++) {
                Assert.AreNotSame(first.IsotopicPeaks[i], second.IsotopicPeaks[i]);
            }
            CollectionAssert.AreEqual(Element2CountKeys(first.Formula), Element2CountKeys(second.Formula));
            CollectionAssert.AreEqual(SerializeFormula(first.Formula), SerializeFormula(second.Formula));

            // A change to one record reaches neither the memo nor the next record.
            first.Formula.Cnum = 99;
            first.Formula.M1IsotopicAbundance = -1;
            first.IsotopicPeaks[0].Mass = -1;
            first.IsotopicPeaks.Clear();
            second.Formula.Hnum = 77;
            second.IsotopicPeaks[0].RelativeAbundance = -1;
            second.IsotopicPeaks.Add(new IsotopicPeak());
            var third = new MoleculeMsReference();
            MspFileParser.SetFormula(third, "C6H12O6", memo);
            var fresh = new MoleculeMsReference();
            MspFileParser.SetFormula(fresh, "C6H12O6", null);
            CollectionAssert.AreEqual(SerializeFormula(fresh.Formula), SerializeFormula(third.Formula));
            CollectionAssert.AreEqual(MessagePackSerializer.Serialize(fresh.IsotopicPeaks), MessagePackSerializer.Serialize(third.IsotopicPeaks));

            // Texts that do not import, or that import without an isotope profile, are read again every time.
            foreach (var garbage in new[] { "Unknown", "null", "Xx", "123", "P", "Si2" }) {
                var a = new MoleculeMsReference();
                var b = new MoleculeMsReference();
                MspFileParser.SetFormula(a, garbage, memo);
                MspFileParser.SetFormula(b, garbage, memo);
                Assert.AreEqual(1, memo.Count, garbage);
                if (a.Formula != null) { Assert.AreNotSame(a.Formula, b.Formula, garbage); }
                Assert.AreNotSame(a.IsotopicPeaks, b.IsotopicPeaks, garbage);
            }

            // The key is the text, compared ordinally: the same formula written otherwise is read and kept again,
            // and lower case does not import (nothing kept).
            MspFileParser.SetFormula(new MoleculeMsReference(), "H12C6O6", memo);
            Assert.AreEqual(2, memo.Count);
            MspFileParser.SetFormula(new MoleculeMsReference(), "c6h12o6", memo);
            Assert.AreEqual(2, memo.Count);
        }

        [TestMethod]
        public void FormulaMemo_CopyKeepsElementOrderAndEveryMember() {
            // A removal leaves a free slot that the next element takes, so the enumeration order is not the
            // insertion order; the copy must enumerate (and serialize) in the source's order.
            var source = new Formula { FormulaString = "x", Mass = 1.5, M1IsotopicAbundance = 0.25, M2IsotopicAbundance = 0.125, TmsCount = 2, MeoxCount = 1, IsCorrectlyImported = true };
            source.Cnum = 1;
            source.Hnum = 2;
            source.Onum = 3;
            source.Hnum = 0;
            source.Nnum = 4;
            source.C13num = 5;
            CollectionAssert.AreEqual(new[] { "C", "N", "O", "[13C]" }, Element2CountKeys(source));

            var copy = MspFormulaMemo.Copy(source);
            Assert.AreNotSame(source, copy);
            Assert.AreNotSame(source.Element2Count, copy.Element2Count);
            CollectionAssert.AreEqual(Element2CountKeys(source), Element2CountKeys(copy));
            CollectionAssert.AreEqual(SerializeFormula(source), SerializeFormula(copy));
            foreach (var property in typeof(Formula).GetProperties(BindingFlags.Instance | BindingFlags.Public)) {
                if (property.Name == nameof(Formula.Element2Count)) { continue; }
                Assert.AreEqual(property.GetValue(source), property.GetValue(copy), property.Name);
            }

            // The members the copies write. A member added to Formula or IsotopicPeak fails here until the memo
            // copies it too.
            var formulaFields = typeof(Formula).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            CollectionAssert.AreEquivalent(
                new[] { "FormulaString", "Mass", "M1IsotopicAbundance", "M2IsotopicAbundance", "TmsCount", "MeoxCount", "IsCorrectlyImported", "Element2Count" },
                Array.ConvertAll(formulaFields, f => f.Name.Replace("<", "").Replace(">k__BackingField", "")));
            var peakFields = typeof(IsotopicPeak).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            CollectionAssert.AreEquivalent(
                new[] { "RelativeAbundance", "AbsoluteAbundance", "Mass", "MassDifferenceFromMonoisotopicIon", "Comment" },
                Array.ConvertAll(peakFields, f => f.Name.Replace("<", "").Replace(">k__BackingField", "")));
            Assert.AreEqual(typeof(IsotopicPeak), typeof(MoleculeMsReference).GetProperty(nameof(MoleculeMsReference.IsotopicPeaks)).PropertyType.GetGenericArguments()[0]);
            Type[] commonTypes;
            try { commonTypes = typeof(IsotopicPeak).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { commonTypes = ex.Types.Where(t => t != null).ToArray(); }
            Assert.IsFalse(commonTypes.Any(t => t.BaseType == typeof(IsotopicPeak)), "a subclass of IsotopicPeak would not survive the copy");

            var peak = new IsotopicPeak { RelativeAbundance = 1, AbsoluteAbundance = 2, Mass = 3, MassDifferenceFromMonoisotopicIon = 4, Comment = "c" };
            var peaks = MspFormulaMemo.Copy(new List<IsotopicPeak> { peak, null });
            Assert.AreNotSame(peak, peaks[0]);
            Assert.IsNull(peaks[1]);
            foreach (var property in typeof(IsotopicPeak).GetProperties(BindingFlags.Instance | BindingFlags.Public)) {
                Assert.AreEqual(property.GetValue(peak), property.GetValue(peaks[0]), property.Name);
            }
        }

        [TestMethod]
        public void FormulaMemo_IsMadePerReadNeverStatic() {
            foreach (var field in typeof(MspFileParser).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)) {
                Assert.AreNotEqual(typeof(MspFormulaMemo), field.FieldType, field.Name);
                Assert.IsFalse(field.FieldType.Name.Contains("MspReadContext"), field.Name);
            }
            foreach (var field in typeof(MspFormulaMemo).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)) {
                Assert.Fail($"MspFormulaMemo has a static field {field.Name}");
            }

            // Two reads of one file: no object of the first read is in the second.
            var path = Path.GetTempFileName();
            try {
                File.WriteAllText(path, FormulaRecord("a", "C6H12O6") + FormulaRecord("b", "C6H12O6"));
                var one = MspFileParser.MspFileReader(path, true);
                var two = MspFileParser.MspFileReader(path, true);
                Assert.AreNotSame(one[1].Formula, two[1].Formula);
                Assert.AreNotSame(one[1].IsotopicPeaks, two[1].IsotopicPeaks);
                CollectionAssert.AreEqual(SerializeRecord(one[1]), SerializeRecord(two[1]));
            }
            finally {
                File.Delete(path);
            }
        }

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            public new bool Equals(object x, object y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }

    }
}