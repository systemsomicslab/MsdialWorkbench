using CompMs.Common.Algorithm.IsotopeCalc;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.Function;
using CompMs.Common.FormulaGenerator.Parser;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.Common.Parser.Tests
{
    /// <summary>
    /// The MSP reader as it was at 3dd53d4c9 (MspFileReader, ReadMspField, SetMspField, ReadSpectrum), copied
    /// verbatim apart from the class name, so the tests can compare today's reader with it on any input,
    /// exceptions included.
    /// </summary>
    internal static class MspFileParserBaseline
    {
        static IupacDatabase IupacDatabase = IupacResourceParser.GetIUPACDatabase();

        private static bool TryParseNumber(string text, out float value) {
            return float.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value);
        }

        public static List<MoleculeMsReference> MspFileReader(string filepath, bool compactSpectra)
        {
            var mspFields = new List<MoleculeMsReference>();
            var counter = 0;
            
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
                        SetMspField(mspField, titleName, titleValue, sr);

                        while (sr.Peek() > -1) {
                            wkstr = sr.ReadLine();
                            if (wkstr.StartsWith("#")) continue;
                            if (wkstr == string.Empty) continue;
                            ReadMspField(wkstr, out string fieldName, out string fieldValue);
                            var isSpecRetrieved = SetMspField(mspField, fieldName, fieldValue, sr);
                            if (isSpecRetrieved) break;
                        }
                        if (compactSpectra) { mspField.TryCompactSpectrum(); }
                        mspFields.Add(mspField);
                        counter++;
                    }
                }
            }

            return mspFields;
        }

        public static void ReadMspField(string wkstr, out string fieldName, out string fieldValue) {
            fieldName = wkstr.Split(':')[0];
            fieldValue = wkstr.Substring(fieldName.Length + 1).Trim();
         }

        public static bool SetMspField(MoleculeMsReference mspObj, string fieldName, string fieldValue, StreamReader sr, bool isFiehnDB = false) {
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
                    mspObj.Formula = FormulaStringParcer.OrganicElementsReader(fieldValue); 
                    if (mspObj.Formula != null && mspObj.Formula.IsCorrectlyImported) {
                        mspObj.Formula.M1IsotopicAbundance = SevenGoldenRulesCheck.GetM1IsotopicAbundance(mspObj.Formula);
                        mspObj.Formula.M2IsotopicAbundance = SevenGoldenRulesCheck.GetM2IsotopicAbundance(mspObj.Formula);

                        var isotopeProp = IsotopeCalculator.GetAccurateIsotopeProperty(mspObj.Formula.FormulaString, 2, IupacDatabase);
                        mspObj.IsotopicPeaks = isotopeProp?.IsotopeProfile ?? new List<IsotopicPeak>(0);
                    }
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
                    mspObj.Spectrum = ReadSpectrum(sr, fieldValue);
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

        public static List<SpectrumPeak> ReadSpectrum(StreamReader sr, string numPeakField) {
            var mspPeaks = new List<SpectrumPeak>();

            if (int.TryParse(numPeakField.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int peaknum)) {
                if (peaknum == 0) { return mspPeaks; }

                var pairCount = 0;
                var mspPeak = new SpectrumPeak();

                while (pairCount < peaknum) {
                    var wkstr = sr.ReadLine();
                    if (wkstr == null) break;
                    if (wkstr == string.Empty) break;
                    var numChar = string.Empty;
                    var mzFill = false;

                    for (int i = 0; i < wkstr.Length; i++) {
                        if (char.IsNumber(wkstr[i]) || wkstr[i] == '.') {
                            numChar += wkstr[i];

                            if (i == wkstr.Length - 1 && wkstr[i] != '"') {
                                if (mzFill == false) {
                                    if (numChar != string.Empty) {
                                        mspPeak.Mass = float.Parse(numChar, CultureInfo.InvariantCulture);
                                        mzFill = true;
                                        numChar = string.Empty;
                                    }
                                }
                                else if (mzFill == true) {
                                    if (numChar != string.Empty) {
                                        mspPeak.Intensity = float.Parse(numChar, CultureInfo.InvariantCulture);
                                        mzFill = false;
                                        numChar = string.Empty;

                                        if (mspPeak.Comment == null) {

                                        }
                                        mspPeaks.Add(mspPeak);
                                        mspPeak = new SpectrumPeak();
                                        pairCount++;
                                    }
                                }
                            }
                        }
                        else if (wkstr[i] == '"') {
                            i++;
                            var letterChar = string.Empty;

                            while (wkstr[i] != '"') {
                                letterChar += wkstr[i];
                                i++;
                            }
                            if (!letterChar.Contains("_f_"))
                                mspPeaks[mspPeaks.Count - 1].Comment = letterChar;
                            else {
                                mspPeaks[mspPeaks.Count - 1].Comment = letterChar.Split(new string[] { "_f_" }, StringSplitOptions.None)[0];
                                //mspPeaks[mspPeaks.Count - 1].Frag = letterChar.Split(new string[] { "_f_" }, StringSplitOptions.None)[1];
                            }

                        }
                        else {
                            if (mzFill == false) {
                                if (numChar != string.Empty) {
                                    mspPeak.Mass = float.Parse(numChar, CultureInfo.InvariantCulture);
                                    mzFill = true;
                                    numChar = string.Empty;
                                }
                            }
                            else if (mzFill == true) {
                                if (numChar != string.Empty) {
                                    mspPeak.Intensity = float.Parse(numChar, CultureInfo.InvariantCulture);
                                    mzFill = false;
                                    numChar = string.Empty;

                                    if (mspPeak.Comment == null) {

                                    }

                                    mspPeaks.Add(mspPeak);
                                    mspPeak = new SpectrumPeak();
                                    pairCount++;
                                }
                            }
                        }
                    }
                }

                mspPeaks = mspPeaks.OrderBy(n => n.Mass).ToList();
            }

            return mspPeaks;
        }

    }
}
