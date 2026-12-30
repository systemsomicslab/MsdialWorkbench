using CompMs.Common.Algorithm.IsotopeCalc;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.Function;
using CompMs.Common.FormulaGenerator.Parser;
using CompMs.Common.MessagePack;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace CompMs.Common.Parser
{
    public static class MspFileParser {
        // MSP is text with a point as the decimal separator on every machine, so its numbers are read
        // with the invariant culture rather than the regional format of the PC, which may use a comma.
        private static bool TryParseNumber(string text, out float value) {
            return float.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// This is the MSP file parcer.
        /// Each MS/MS information will be stored in MspFormatCompoundInformationBean.cs.
        /// </summary>
        /// <param name="filepath"></param>
        /// <returns></returns>
        public static List<MoleculeMsReference> MspFileReader(string filepath)
            => MspFileReader(filepath, compactSpectra: false);

        public static List<MoleculeMsReference> MspFileReader(string filepath, bool compactSpectra)
            => MspFileReader(filepath, compactSpectra, compactTicks: null);

        /// <summary>
        /// As <see cref="MspFileReader(string, bool)"/>, and tells <paramref name="compactTicks"/>, when it is not
        /// null, how long the compaction at the end of each record took, in <see cref="System.Diagnostics.Stopwatch"/>
        /// ticks. A spectrum the parser stored compact while reading it is not compacted again, so its time is part of
        /// the parse. For speed measurements only: the records read are the same either way.
        /// </summary>
        public static List<MoleculeMsReference> MspFileReader(string filepath, bool compactSpectra, Action<long> compactTicks)
        {
            var mspFields = new List<MoleculeMsReference>();
            var counter = 0;
            var context = new MspReadContext(compactSpectra);

            using (StreamReader sr = new StreamReader(filepath, Encoding.ASCII))
            {
                while (sr.Peek() > -1)
                {
                    var wkstr = sr.ReadLine();
                    if (wkstr.StartsWith("#")) continue;
                    var isRecordStarted = wkstr.StartsWith("NAME:", StringComparison.InvariantCultureIgnoreCase);
                    if (isRecordStarted) {
                        
                        var mspField = new MoleculeMsReference() { ScanID = counter };

                        ReadMspField(wkstr, out string titleName, out string titleValue); // read Name field
                        SetMspField(mspField, titleName, titleValue, sr, false, context);

                        while (sr.Peek() > -1) {
                            wkstr = sr.ReadLine();
                            if (wkstr.StartsWith("#")) continue;
                            if (wkstr == string.Empty) continue;
                            ReadMspField(wkstr, out string fieldName, out string fieldValue);
                            var isSpecRetrieved = SetMspField(mspField, fieldName, fieldValue, sr, false, context);
                            if (isSpecRetrieved) break;
                        }
                        if (compactSpectra) {
                            if (compactTicks is null) {
                                mspField.TryCompactSpectrum();
                            }
                            else {
                                var compactStart = System.Diagnostics.Stopwatch.GetTimestamp();
                                mspField.TryCompactSpectrum();
                                compactTicks(System.Diagnostics.Stopwatch.GetTimestamp() - compactStart);
                            }
                        }
                        mspFields.Add(mspField);
                        counter++;
                    }
                }
            }

            return mspFields;
        }

        public static List<MoleculeMsReference> MonaMspReader(string filepath) {
            var mspFields = new List<MoleculeMsReference>();
            var counter = 0;
            using (StreamReader sr = new StreamReader(filepath, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    var wkstr = sr.ReadLine();
                    var isRecordStarted = wkstr.StartsWith("NAME:");
                    if (isRecordStarted) {

                        var mspField = new MoleculeMsReference() { ScanID = counter };

                        ReadMspField(wkstr, out string titleName, out string titleValue); // read Name field
                        SetMspField(mspField, titleName, titleValue, sr);

                        while (sr.Peek() > -1) {
                            wkstr = sr.ReadLine();
                            ReadMspField(wkstr, out string fieldName, out string fieldValue);
                            var isSpecRetrieved = SetMspField(mspField, fieldName, fieldValue, sr);

                            if (fieldName.ToLowerInvariant().StartsWith("comment")) {
                                for (int i = 0; i < mspField.Comment.Length; i++) {
                                    var charvalue = mspField.Comment[i];
                                    if (charvalue == 'S' && i + 7 <= mspField.Comment.Length - 1) {
                                        var integWord = charvalue.ToString() + mspField.Comment[i + 1].ToString() + mspField.Comment[i + 2].ToString()
                                            + mspField.Comment[i + 3].ToString() + mspField.Comment[i + 4].ToString()
                                            + mspField.Comment[i + 5].ToString() + mspField.Comment[i + 6].ToString();
                                        if (integWord == "SMILES=") {
                                            var smilesString = string.Empty;
                                            for (int j = i + 7; j < mspField.Comment.Length; j++) {
                                                if (mspField.Comment[j] == '"') break;
                                                smilesString += mspField.Comment[j];
                                            }
                                            mspField.SMILES = smilesString;
                                        }

                                    }
                                }
                            }

                            if (isSpecRetrieved) break;
                        }
                        mspFields.Add(mspField);
                        counter++;
                    }
                }
            }

            return mspFields;
        }

        /// <summary>
        /// This is the parcer of .LBM (Lipid Blast Msp) file including LipidBlast MS/MSs.
        /// Each MS/MS information of LBM file has some fields including 'IONMODE', 'SOLVENTTYPE (now HCOOH or CH3COOH)', 'COMPOUNDCLASS', and 'COLLISIONTYPE (now CID only. in future, I will add HCD tag.)', 
        /// to pick up what the user wants to identify.
        /// The LBM format is basically following the MSP format but the above fields should be required additionally.
        /// The LBM file should be included in the MS-DIAL folder and the list of LBM queries should be stored in LbmQuery.cs.
        /// 1. first the LbmQueryParcer.cs will pick up all queries of LipidBlast from the LbmQueries.txt of Resources floder of MS-DIAL assembry.
        /// 2. The users can select what the user wants to see in LbmDbSetWin.xaml and the isSelected property will be changed to True.
        /// 3. The LipidBlast MS/MS of the true queries will be picked up by LbmFileParcer.cs. 
        /// </summary>
        /// <param name="file"></param>
        /// <param name="queries"></param>
        /// <param name="ionMode"></param>
        /// <param name="solventType"></param>
        /// <param name="collisionType"></param>
        /// <returns></returns>
        public static List<MoleculeMsReference> LbmFileReader(string file, List<LbmQuery> queries,
            IonMode ionMode, SolventType solventType, CollisionType collisionType) {
            var tQueries = new HashSet<string>(getTrueQueryStrings(queries));
            if (tQueries.Count == 0) return null;

            var mspDB = new List<MoleculeMsReference>();
            var counter = 0;
            using (StreamReader sr = new StreamReader(file, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    var wkstr = sr.ReadLine();
                    if (wkstr.StartsWith("#")) continue;
                    var isRecordStarted = wkstr.StartsWith("NAME:");
                    if (isRecordStarted) {

                        var mspField = new MoleculeMsReference();

                        ReadMspField(wkstr, out string titleName, out string titleValue); // read Name field
                        SetMspField(mspField, titleName, titleValue, sr);

                        while (sr.Peek() > -1) {
                            wkstr = sr.ReadLine();
                            if (wkstr.StartsWith("#")) continue;
                            ReadMspField(wkstr, out string fieldName, out string fieldValue);
                            var isSpecRetrieved = SetMspField(mspField, fieldName, fieldValue, sr);
                            if (isSpecRetrieved) break;
                        }

                        if (queryCheck(mspField, tQueries, ionMode, solventType, collisionType)) {
                            mspField.ScanID = counter;
                            mspDB.Add(mspField);
                            counter++;
                        }
                    }
                }
            }

            return mspDB;
        }

        /// <param name="compactSpectra">
        /// Stores the spectrum of each record in the compact form (<see cref="MoleculeMsReference.IsSpectrumCompact"/>) when it can
        /// be. As it is done while the record is read, the peaks of all records are never in memory together.
        /// </param>
        /// <param name="numThreads">How many threads make the records. The records and their order do not depend on it.</param>
        public static List<MoleculeMsReference> ReadSerializedLbmLibrary(string file, List<LbmQuery> queries,
            IonMode ionMode, SolventType solventType, CollisionType collisionType, bool compactSpectra = false, int numThreads = 1) {
            var tQueries = new HashSet<string>(getTrueQueryStrings(queries));
            if (tQueries.Count == 0) return new List<MoleculeMsReference>();

            var usedMspDB = new List<MoleculeMsReference>();
            // The records are checked before they are made, because many of them are not used.
            var mspDB = MoleculeMsRefMethods.LoadMspFromFile(file,
                (recordIonMode, adduct, compoundClass) => queryCheck(recordIonMode, adduct, compoundClass, tQueries, ionMode, solventType),
                compactSpectra, numThreads);
            LibraryIsotopicPeaks.CorrectStored(mspDB);

            var counter = 0;
            foreach (var mspRecord in mspDB) {
                if (queryCheck(mspRecord, tQueries, ionMode, solventType, collisionType)) {
                    mspRecord.ScanID = counter;
                    usedMspDB.Add(mspRecord);
                    counter++;
                }
            }
            return usedMspDB;
        }

        public static void SeializedMspObjToAsciiMsp(string input, string output) {
            var mspDB = ReadSerializedMspObject(input);
            WriteAsMsp(output, mspDB);
        }

        public static void SeializedLbmObjToAsciiMspAsPublicUse(string input, string output) {
            var queries = LbmQueryParcer.GetLbmQueries(false);
            var mspDB = ReadSerializedMspObject(input);
            foreach (var query in queries) { query.IsSelected = true; }
            var tQueries = getTrueQueryStrings(queries);

            var usedMspDB = new List<MoleculeMsReference>();
            var counter = 0;
            foreach (var mspRecord in mspDB) {
                //if (!mspRecord.CompoundClass.Contains("FAHFA")) continue;
                if (tQueries.Contains(mspRecord.CompoundClass + "_" + mspRecord.AdductType.ToString())) {
                    mspRecord.ScanID = counter;
                    usedMspDB.Add(mspRecord);
                    counter++;
                }
            }
            WriteAsLbmMsp(output, usedMspDB);
        }

        public static void AsciiMspToSerializedMspObj(string input, string output) {
            var queries = MspFileReader(input);
            MoleculeMsRefMethods.SaveMspToFile(queries, output);
        }

        public static List<MoleculeMsReference> ReadSerializedMspObject(string input) {
            var queries = MoleculeMsRefMethods.LoadMspFromFile(input);
            LibraryIsotopicPeaks.CorrectStored(queries);
            return queries;
        }

        public static bool queryCheck(MoleculeMsReference mspRecord, IReadOnlyCollection<string> queries, IonMode ionMode, SolventType solventType, CollisionType collisionType) {
            return queryCheck(mspRecord.IonMode, mspRecord.AdductType, mspRecord.CompoundClass, queries, ionMode, solventType);
        }

        private static bool queryCheck(IonMode recordIonMode, AdductIon adduct, string compoundClass, IReadOnlyCollection<string> queries, IonMode ionMode, SolventType solventType) {
            //if (queries[0].IonMode != mspRecord.IonMode) return false;
            if (recordIonMode != ionMode) {
                return false;
            }

            if (ionMode == IonMode.Negative) {
                switch (solventType)
                {
                    case SolventType.CH3COONH4 when adduct.IsFA || adduct.IsHco3:
                    case SolventType.HCOONH4 when adduct.IsHac || adduct.IsHco3:
                    case SolventType.NH4HCO3 when adduct.IsFA || adduct.IsHac:
                        return false;
                }
            }
            return compoundClass == "Others"
                || compoundClass == "Unknown"
                || compoundClass == "SPLASH"
                || queries.Contains(compoundClass + "_" + adduct.ToString());
        }

        private static bool queryCheck(MoleculeMsReference mspRecord, List<string> queries) {
            if (queries.Contains(mspRecord.CompoundClass + "_" + mspRecord.AdductType.ToString())) return true;
            return false;
        }

        private static List<LbmQuery> getTrueQueries(List<LbmQuery> queries) {
            var tQueries = new List<LbmQuery>();

            foreach (var query in queries) {
                if (query.IsSelected == true) tQueries.Add(query);
            }

            return tQueries;
        }

        /// <summary>
        /// return lipidclass + "_" + adduct list
        /// </summary>
        /// <param name="queries"></param>
        /// <returns></returns>
        private static List<string> getTrueQueryStrings(List<LbmQuery> queries) {
            var tQueries = new List<string>();
            foreach (var query in queries) {
                if (query.IsSelected == true) tQueries.Add(query.LbmClass + "_" + query.AdductType.AdductIonName);
            }

            return tQueries;
        }


        public static void ReadMspField(string wkstr, out string fieldName, out string fieldValue) {
            // The text before the first ':' (all of it when there is none), as wkstr.Split(':')[0] gave, without
            // splitting the rest of the line. A line without ':' still throws ArgumentOutOfRangeException below.
            var colon = wkstr.IndexOf(':');
            fieldName = colon < 0 ? wkstr : wkstr.Substring(0, colon);
            fieldValue = wkstr.Substring(fieldName.Length + 1).Trim();
         }

        public static bool SetMspField(MoleculeMsReference mspObj, string fieldName, string fieldValue, StreamReader sr, bool isFiehnDB = false) {
            return SetMspField(mspObj, fieldName, fieldValue, sr, isFiehnDB, context: null);
        }

        private static bool SetMspField(MoleculeMsReference mspObj, string fieldName, string fieldValue, StreamReader sr, bool isFiehnDB, MspReadContext context) {
            // if (fieldValue.IsEmptyOrNull()) return false; // this code has some bug ?
            switch (fieldName.ToLowerInvariant()) {
                // string
                case "name": mspObj.Name = fieldValue;  return false;
                case "binid": mspObj.DatabaseID = int.TryParse(fieldValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int binid) ? binid : -1;  return false;

                case "comment": 
                case "comments": 
                    mspObj.Comment = fieldValue; 
                    return false;

                case "formula": 
                    SetFormula(mspObj, fieldValue, context?.Formulas);
                    return false;
                case "smiles": mspObj.SMILES = fieldValue;  return false;
                case "ontology": mspObj.Ontology = fieldValue; return false;
                case "superclass": mspObj.Ontology += "Superclass_" + fieldValue + ";"; return false;
                case "class": mspObj.Ontology += "Class_" + fieldValue + ";"; return false;
                case "subclass": mspObj.Ontology += "Subclass_" + fieldValue + ";"; return false;
                case "parentlevel1": mspObj.Ontology += "ParentLevel1_" + fieldValue + ";"; return false;
                case "compoundclass": mspObj.CompoundClass = fieldValue;  return false;
               
                case "inchi key":
                case "inchi_key":
                case "inchikey": mspObj.InChIKey = fieldValue;  return false;

                case "retentiontime": 
                case "retention_time": 
                case "rt": 
                    if (TryParseNumber(fieldValue, out float rt)) mspObj.ChromXs.RT = new RetentionTime(rt); 
                     return false;

                case "retentionindex":
                case "retention_index":
                case "ri":
                    if (TryParseNumber(fieldValue, out float ri)) {
                        mspObj.ChromXs.RI = new RetentionIndex(ri);
                        if (isFiehnDB) {
                            mspObj.ChromXs.RT = new RetentionTime((float)(ri * 0.001 / 60.0));
                        }
                    } else if (fieldValue.Contains("a=")) {
                        var newFieldValue = fieldValue.Replace("a=", "");
                        if (TryParseNumber(newFieldValue, out ri)) {
                            mspObj.ChromXs.RI = new RetentionIndex(ri);
                            if (isFiehnDB) {
                                mspObj.ChromXs.RT = new RetentionTime((float)(ri * 0.001 / 60.0));
                            }
                        }
                    }
                   
                     return false;

                case "ionmode": 
                case "ion_mode":
                //case "ionization":
                    mspObj.IonMode = fieldValue.ToLowerInvariant().Contains("n") ? IonMode.Negative : IonMode.Positive; 
                     return false;

                case "collision_energy":
                case "collisionenergy":
                    mspObj.CollisionEnergy = TryParseNumber(fieldValue, out float ce) ? ce : -1;
                    mspObj.FragmentationCondition = fieldValue;
                    return false;

                case "fragmentationcondition": mspObj.FragmentationCondition = fieldValue; return false;
                case "precursormz":
                case "precursor_mz":
                case "precursor_m/z":
                    mspObj.PrecursorMz = TryParseNumber(fieldValue, out float premz) ? premz : -1;  return false;
                case "quantmass": mspObj.QuantMass = TryParseNumber(fieldValue, out float quantmass) ? quantmass : -1;  return false;

                case "collisioncrosssection":
                case "ccs":
                    mspObj.CollisionCrossSection = TryParseNumber(fieldValue, out float ccs) ? ccs : -1;  return false;

                case "precursortype":
                case "precursor_type":
                    mspObj.AdductType = AdductIon.GetAdductIon(fieldValue);
                    mspObj.IonMode = mspObj.AdductType.IonMode;
                    LibraryIsotopicPeaks.Update(mspObj);
                     return false;

                case "DB#":
                case "links": mspObj.Links = fieldValue;  return false;
                case "instrument": mspObj.InstrumentModel = fieldValue;  return false;
                case "instrumenttype": mspObj.InstrumentType = fieldValue;  return false;
                case "intensity":
                    if (mspObj.Comment == string.Empty) mspObj.Comment = "intensity=" + fieldValue;
                    else mspObj.Comment += "; intensity=" + fieldValue;
                    return false;

                case "scannumber":
                    if (mspObj.Comment == string.Empty) mspObj.Comment = "scannumber=" + fieldValue;
                    else mspObj.Comment += "; scannumber=" + fieldValue;
                    return false;
                case "databaseuniqueidentifier":
                    mspObj.DatabaseUniqueIdentifier = fieldValue; return false;
                case "num peaks":
                case "numpeaks":
                case "num_peaks":
                    if (context is null) {
                        mspObj.Spectrum = ReadSpectrum(sr, fieldValue);
                    }
                    else {
                        ReadSpectrum(sr, fieldValue, context.Peaks);
                        context.Peaks.StoreIn(mspObj, context.CompactSpectra);
                    }
                    return true;
                case "carboncount":
                    if (mspObj.Comment == string.Empty) mspObj.Comment = "carboncount=" + fieldValue;
                    else mspObj.Comment += "; carboncount=" + fieldValue;
                    return false;
                case "mstype":
                    if (fieldValue.ToLowerInvariant() == "ms1") {
                        var wkstr = sr.ReadLine();
                        ReadMspField(wkstr, out string titleName, out string titleValue);
                        if (titleName.ToLowerInvariant() == "num peaks") {
                            var isotopeSpec = ReadSpectrum(sr, titleValue);
                            mspObj.IsotopicPeaks = new List<DataObj.Property.IsotopicPeak>();
                            foreach (var isotope in isotopeSpec) {
                                mspObj.IsotopicPeaks.Add(new DataObj.Property.IsotopicPeak() { Mass = isotope.Mass, AbsoluteAbundance = isotope.Intensity });
                            }
                        }
                        else {
                            return false;
                        }
                        
                        wkstr = sr.ReadLine();
                        ReadMspField(wkstr, out titleName, out titleValue);
                        if (titleName.ToLowerInvariant() == "mstype" && titleValue.ToLowerInvariant() == "ms2") {
                            wkstr = sr.ReadLine();
                            ReadMspField(wkstr, out titleName, out titleValue);
                            if (titleName.ToLowerInvariant() == "num peaks") {
                                mspObj.Spectrum = ReadSpectrum(sr, titleValue);
                                return true;
                            }
                            else {
                                return false;
                            }
                        }
                        return false;
                    }
                    else if (fieldValue.ToLowerInvariant() == "ms2") {
                        var wkstr = sr.ReadLine();
                        ReadMspField(wkstr, out string titleName, out string titleValue);
                        if (titleName.ToLowerInvariant() == "num peaks") {
                            mspObj.Spectrum = ReadSpectrum(sr, titleValue);
                            return true;
                        }
                        else {
                            return false;
                        }
                    }
                    return true;
            }
            return false;
        }

      
        // The formula field. Without a memo, or for a text the memo does not hold, this is the reading it has always
        // been; a text whose formula imported is then kept in the memo, and the next record with that text gets a copy
        // of the kept formula instead of parsing it again. The isotope list also depends on the adduct of the record,
        // so it is made for each record, and again when the precursor type is read after the formula.
        internal static void SetFormula(MoleculeMsReference mspObj, string fieldValue, MspFormulaMemo memo) {
            if (memo != null && memo.TryApply(mspObj, fieldValue)) {
                mspObj.IsotopicPeaks = LibraryIsotopicPeaks.Create(mspObj.Formula, mspObj.AdductType);
                return;
            }

            mspObj.Formula = FormulaStringParcer.OrganicElementsReader(fieldValue); 
            if (mspObj.Formula != null && mspObj.Formula.IsCorrectlyImported) {
                mspObj.Formula.M1IsotopicAbundance = SevenGoldenRulesCheck.GetM1IsotopicAbundance(mspObj.Formula);
                mspObj.Formula.M2IsotopicAbundance = SevenGoldenRulesCheck.GetM2IsotopicAbundance(mspObj.Formula);
                mspObj.IsotopicPeaks = LibraryIsotopicPeaks.Create(mspObj.Formula, mspObj.AdductType);
                memo?.Add(fieldValue, mspObj.Formula);
            }
        }

        public static List<SpectrumPeak> ReadSpectrum(StreamReader sr, string numPeakField) {
            var peaks = new PeakLineBuffer();
            ReadSpectrum(sr, numPeakField, peaks);
            return peaks.ToSortedList();
        }

        // Reads the peak lines of one spectrum into peaks, in file order. It reads the same lines as the original
        // per-character reader (the tests keep a copy of it, MspFileParserBaseline) and tokenises them the same way, without
        // building a string per character or an object per peak:
        // - a run of characters for which char.IsNumber is true, or '.', is a token, parsed by the same
        //   float.Parse(string, CultureInfo.InvariantCulture) call on the same string;
        // - '"' opens a comment that runs to the next '"' on the line and belongs to the last peak read; it does
        //   not end a pending token, whose characters on both sides of the comment form one token;
        // - any other character ends the pending token; the end of the line ends it only when the line's last
        //   character belongs to it, and the tokens of a line alternate m/z and intensity.
        private static void ReadSpectrum(StreamReader sr, string numPeakField, PeakLineBuffer peaks) {
            peaks.Clear();
            if (!int.TryParse(numPeakField.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int peaknum)) {
                return;
            }

            var pairCount = 0;
            while (pairCount < peaknum) {
                var wkstr = sr.ReadLine();
                if (wkstr == null) break;
                if (wkstr == string.Empty) break;
                pairCount += ReadPeakLine(wkstr, peaks);
            }
        }

        private static int ReadPeakLine(string line, PeakLineBuffer peaks) {
            var pairs = 0;
            var mzFill = false;
            var mass = 0f;
            var runStart = -1; // first character of the pending token's current run of number characters
            string carried = null; // the pending token's characters before a comment interrupted it

            for (var i = 0; i < line.Length; i++) {
                var c = line[i];
                if (char.IsNumber(c) || c == '.') {
                    if (runStart < 0) { runStart = i; }
                    if (i == line.Length - 1) { EndToken(i + 1); }
                }
                else if (c == '"') {
                    if (runStart >= 0) {
                        carried += line.Substring(runStart, i - runStart);
                        runStart = -1;
                    }
                    i++;
                    var start = i;
                    while (line[i] != '"') { i++; } // no closing quote: IndexOutOfRangeException, as before
                    peaks.SetLastComment(CommentOf(line.Substring(start, i - start)));
                }
                else {
                    EndToken(i);
                }
            }
            return pairs;

            void EndToken(int end) {
                string token;
                if (runStart >= 0) {
                    token = carried + line.Substring(runStart, end - runStart);
                }
                else if (carried != null) {
                    token = carried;
                }
                else {
                    return;
                }
                runStart = -1;
                carried = null;

                var value = float.Parse(token, CultureInfo.InvariantCulture);
                if (!mzFill) {
                    mass = value;
                    mzFill = true;
                }
                else {
                    mzFill = false;
                    peaks.Add(mass, value);
                    pairs++;
                }
            }
        }

        // The comment text up to its first "_f_", as letterChar.Split(new[] { "_f_" }, StringSplitOptions.None)[0] gave.
        private static string CommentOf(string quoted) {
            var fragment = quoted.IndexOf("_f_", StringComparison.Ordinal);
            return fragment < 0 ? quoted : quoted.Substring(0, fragment);
        }

        /// <summary>
        /// What the records of one <see cref="MspFileReader(string, bool)"/> call share: whether spectra are stored
        /// compact, the peak buffer reused from record to record, and the formula memo. Made per call, never shared
        /// between calls, so concurrent reads of different files share nothing and the GUI keeps nothing.
        /// </summary>
        private sealed class MspReadContext
        {
            public MspReadContext(bool compactSpectra) {
                CompactSpectra = compactSpectra;
            }

            public bool CompactSpectra { get; }

            public PeakLineBuffer Peaks { get; } = new PeakLineBuffer();

            public MspFormulaMemo Formulas { get; } = new MspFormulaMemo();
        }

        /// <summary>
        /// The peaks of one spectrum as they are read, in file order.
        /// </summary>
        private sealed class PeakLineBuffer : IComparer<int>
        {
            private float[] _masses = new float[64];
            private float[] _intensities = new float[64];
            private string[] _comments = new string[64];
            private int[] _order = new int[64];
            private int _count;
            private bool _hasComment;

            public void Clear() {
                if (_hasComment) {
                    Array.Clear(_comments, 0, _count);
                    _hasComment = false;
                }
                _count = 0;
            }

            public void Add(float mass, float intensity) {
                if (_count == _masses.Length) {
                    var size = _masses.Length * 2;
                    Array.Resize(ref _masses, size);
                    Array.Resize(ref _intensities, size);
                    Array.Resize(ref _comments, size);
                    _order = new int[size];
                }
                _masses[_count] = mass;
                _intensities[_count] = intensity;
                _count++;
            }

            public void SetLastComment(string comment) {
                if (_count == 0) {
                    // The original reader wrote mspPeaks[mspPeaks.Count - 1].Comment; index an empty list the same
                    // way so that the exception is the List indexer's own.
                    _ = new List<SpectrumPeak>(0)[_count - 1];
                }
                _comments[_count - 1] = comment;
                _hasComment = true;
            }

            /// <summary>
            /// Stores the peaks in the record, sorted as Enumerable.OrderBy(p =&gt; p.Mass) sorted them. With
            /// <paramref name="compact"/>, plain peaks (no comment) are stored in the compact form that
            /// <see cref="MoleculeMsReference.TryCompactSpectrum"/> would make of them, without making them first.
            /// </summary>
            public void StoreIn(MoleculeMsReference record, bool compact) {
                if (compact && _count > 0 && !_hasComment) {
                    var order = SortedOrder();
                    var values = new SpectrumPeakValue[_count];
                    for (var k = 0; k < values.Length; k++) {
                        var i = order[k];
                        values[k] = new SpectrumPeakValue(_masses[i], _intensities[i]);
                    }
                    record.SetCompactSpectrum(values);
                }
                else {
                    record.Spectrum = ToSortedList();
                }
            }

            public List<SpectrumPeak> ToSortedList() {
                var peaks = new List<SpectrumPeak>(_count);
                if (_count == 0) {
                    return peaks;
                }
                var order = SortedOrder();
                for (var k = 0; k < _count; k++) {
                    var i = order[k];
                    peaks.Add(new SpectrumPeak { Mass = _masses[i], Intensity = _intensities[i], Comment = _comments[i] });
                }
                return peaks;
            }

            // Peak indexes in the order of Enumerable.OrderBy(p => p.Mass): ascending by the double mass with the
            // default comparer, equal masses in file order (OrderBy is a stable sort).
            private int[] SortedOrder() {
                for (var i = 0; i < _count; i++) {
                    _order[i] = i;
                }
                for (var i = 1; i < _count; i++) {
                    if (((double)_masses[i - 1]).CompareTo((double)_masses[i]) > 0) {
                        Array.Sort(_order, 0, _count, this);
                        break;
                    }
                }
                return _order;
            }

            int IComparer<int>.Compare(int x, int y) {
                var byMass = ((double)_masses[x]).CompareTo((double)_masses[y]);
                return byMass != 0 ? byMass : x.CompareTo(y);
            }
        }

        public static void WriteAsMsp(string filePath, IEnumerable<MoleculeMsReference> mspRecords) {
            using (var stream = File.Open(filePath, FileMode.Create, FileAccess.Write)) {
                WriteAsMsp(stream, mspRecords);
            }
        }

        public static void WriteAsLbmMsp(string filePath, IEnumerable<MoleculeMsReference> mspRecords) {
            using (var stream = File.Open(filePath, FileMode.Create, FileAccess.Write)) {
                WriteAsLbmMsp(stream, mspRecords);
            }
        }

        public static void WriteAsMsp(Stream stream, IEnumerable<MoleculeMsReference> mspRecords) {
            using (var sw = new StreamWriter(stream, Encoding.ASCII, 512, leaveOpen: true)) {
                foreach (var record in mspRecords) {
                    WriteMspFields(record, sw);
                }
            }
        }

        public static void WriteAsLbmMsp(Stream stream, IEnumerable<MoleculeMsReference> mspRecords) {
            using (var sw = new StreamWriter(stream, Encoding.ASCII, 512, leaveOpen: true)) {
                foreach (var record in mspRecords) {
                    WriteLbmMspFields(record, sw);
                }
            }
        }

        public static void ConvertMspToSeparatedMSPs(string filepath, string folderpath) {
            var mspRecords = MspFileReader(filepath);
            WriteAsSeparatedMSPs(folderpath, mspRecords);
        }

        public static void WriteAsSeparatedMSPs(string folderpath, IEnumerable<MoleculeMsReference> mspRecords) {
            var invalidChars = Path.GetInvalidFileNameChars();
            var counter = 0;
            foreach (var record in mspRecords) {
                var filename = record.Name;
                if (filename == string.Empty)
                    filename = "Query_" + counter;
                var converted = string.Concat(
                  filename.Select(c => invalidChars.Contains(c) ? '_' : c));

                var filepath = Path.Combine(folderpath, counter.ToString("0000") + "_" + converted + ".msp");
                using (var sw = new StreamWriter(filepath, false, Encoding.ASCII)) {
                    WriteMspFields(record, sw);
                }
                counter++;
            }
        }

        public static void WriteSpectrumAsMsp(MoleculeMsReference record, StreamWriter sw) {

            sw.WriteLine("NAME: " + record.Name);
            sw.WriteLine("PRECURSORMZ: " + record.PrecursorMz);
            sw.WriteLine("PRECURSORTYPE: " + record.AdductType.AdductIonName);
            sw.WriteLine("IONMODE: " + record.AdductType.IonMode);
            if (record.ChromXs != null && record.ChromXs.RT.Value > 0)
                sw.WriteLine("RETENTIONTIME: " + record.ChromXs.RT.Value);
            if (record.CollisionCrossSection > 0)
                sw.WriteLine("CCS: " + record.CollisionCrossSection);
            sw.WriteLine("FORMULA: " + record.Formula);
            sw.WriteLine("ONTOLOGY: " + record.Ontology);
            sw.WriteLine("SMILES: " + record.SMILES);
            sw.WriteLine("INCHIKEY: " + record.InChIKey);
            if (record.InstrumentType != string.Empty)
                sw.WriteLine("INSTRUMENTTYPE: " + record.InstrumentType);
            if (record.FragmentationCondition != string.Empty)
                sw.WriteLine("COLLISIONENERGY: " + record.FragmentationCondition);
            sw.WriteLine("COMMENT: " + record.Comment);
            sw.WriteLine("Num Peaks: " + record.GetSpectrumPeakData().Count);
            foreach (var peak in ExportPeaks(record)) {
                sw.WriteLine(peak.Mass + "\t" + peak.Intensity);
            }
            sw.WriteLine();
        }

        public static void WriteLbmMspFields(MoleculeMsReference record, StreamWriter sw) {
            sw.WriteLine("NAME: " + record.Name);
            sw.WriteLine("PRECURSORMZ: " + record.PrecursorMz);
            sw.WriteLine("PRECURSORTYPE: " + record.AdductType.AdductIonName);
            sw.WriteLine("RETENTIONTIME: " + record.ChromXs.RT.Value);
            sw.WriteLine("CCS: " + record.CollisionCrossSection);
            sw.WriteLine("FORMULA: " + record.Formula);
            sw.WriteLine("ONTOLOGY: " + record.CompoundClass);
            sw.WriteLine("SMILES: " + record.SMILES);
            sw.WriteLine("INCHIKEY: " + record.InChIKey);
            sw.WriteLine("IONMODE: " + record.IonMode);
            sw.WriteLine("Comment: Computationally generated spectral record in MS-DIAL project");
            sw.WriteLine("Num Peaks: " + record.GetSpectrumPeakData().Count);

            foreach (var peak in ExportPeaks(record)) {
                if (string.IsNullOrEmpty(peak.Comment)) {
                    sw.WriteLine(peak.Mass + "\t" + peak.Intensity);
                }
                else {
                    // tantative version; if user want to split exported msp file by MS-FINDER
                    if (peak.Comment.Contains(";")) {
                        sw.WriteLine(peak.Mass + "\t" + peak.Intensity + "\t" + "\"" + peak.Comment.Split(';')[0] + "\"");
                    }
                    else {
                        sw.WriteLine(peak.Mass + "\t" + peak.Intensity);
                    }
                }
            }
            sw.WriteLine();
        }

        public static void WriteMspFields(MoleculeMsReference record, StreamWriter sw) {

            var adducttype = string.Empty;
            if (record.AdductType == null || !record.AdductType.HasAdduct) {
                if (record.IonMode == IonMode.Positive) {
                    adducttype = "[M+H]+";
                }
                else {
                    adducttype = "[M-H]-";
                }
            }
            else {
                adducttype = record.AdductType.AdductIonName;
            }


            sw.WriteLine("NAME: " + record.Name);
            sw.WriteLine("PRECURSORMZ: " + record.PrecursorMz);
            sw.WriteLine("PRECURSORTYPE: " + adducttype);
            sw.WriteLine("RETENTIONTIME: " + record.ChromXs.RT.Value);
            sw.WriteLine("FORMULA: " + record.Formula);
            sw.WriteLine("ONTOLOGY: " + record.Ontology);
            sw.WriteLine("SMILES: " + record.SMILES);
            sw.WriteLine("INCHIKEY: " + record.InChIKey);
            sw.WriteLine("INSTRUMENTTYPE: " + record.InstrumentType);
            sw.WriteLine("COLLISIONENERGY: " + record.CollisionEnergy);
            sw.WriteLine("IONMODE: " + record.IonMode);
            sw.WriteLine("DatabaseUniqueIdentifier: " + record.DatabaseUniqueIdentifier);
            sw.WriteLine("Comment: " + record.Comment);
            sw.WriteLine("Num Peaks: " + record.GetSpectrumPeakData().Count);

            foreach (var peak in ExportPeaks(record)) {
                if (string.IsNullOrEmpty(peak.Comment)) {
                    sw.WriteLine(peak.Mass + "\t" + peak.Intensity);
                }
                else {
                    // tantative version; if user want to split exported msp file by MS-FINDER
                    if (peak.Comment.Contains(";")) {
                        sw.WriteLine(peak.Mass + "\t" + peak.Intensity + "\t" + "\"" + peak.Comment.Split(';')[0] + "\"");
                    }
                    else {
                        sw.WriteLine(peak.Mass + "\t" + peak.Intensity);
                    }
                }
            }
            sw.WriteLine();
        }

        private static IEnumerable<(double Mass, double Intensity, string Comment)> ExportPeaks(MoleculeMsReference record) {
            if (record.IsSpectrumCompact) {
                var data = record.GetSpectrumPeakData();
                for (var i = 0; i < data.Count; i++) { yield return (data[i].Mass, data[i].Intensity, null); }
            }
            else {
                foreach (var peak in record.Spectrum) { yield return (peak.Mass, peak.Intensity, peak.Comment); }
            }
        }
    }
}
