using CompMs.Common.Algorithm.Function;
using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.Common.Interfaces;
using CompMs.Common.Parameter;
using CompMs.Common.Parser;
using CompMs.Common.Proteomics.DataObj;
using CompMs.Common.Utility;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Enum;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parameter;
using CompMs.RawDataHandler.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace CompMs.MsdialCore.Utility {
    public sealed class DataAccess {
        private DataAccess() { }

        // raw data support
        public static bool IsDataFormatSupported(string filepath) {
            if (System.IO.File.Exists(filepath)) {
                var extension = System.IO.Path.GetExtension(filepath).ToLower();
                if (extension.Length <= 1) return false;
                extension = extension.Substring(1); // .abf -> abf
                foreach (var item in System.Enum.GetNames(typeof(SupportMsRawDataExtension))) {
                    if (item == extension) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Whether the raw data of a sample are present: a file, or a vendor folder (Agilent or Bruker .d, Waters .raw).
        /// An imzML file also needs its .ibd beside it. Present does not mean readable.
        /// </summary>
        public static bool RawDataExists(string filepath) {
            if (string.IsNullOrEmpty(filepath)) {
                return false;
            }
            if (System.IO.Directory.Exists(filepath)) {
                return true;
            }
            if (!System.IO.File.Exists(filepath)) {
                return false;
            }
            try {
                return !string.Equals(System.IO.Path.GetExtension(filepath), ".imzML", StringComparison.OrdinalIgnoreCase)
                    || System.IO.File.Exists(System.IO.Path.ChangeExtension(filepath, ".ibd"));
            }
            catch (ArgumentException) {
                return false;
            }
        }

        // raw data access
        public static List<RawSpectrum> GetAllSpectra(string filepath) {
            List<RawSpectrum> rawSpectra = null;
            using (var rawDataAccess = new RawDataAccess(filepath, 0, false, false, false)) {
                var measurment = rawDataAccess.GetMeasurement();
                rawSpectra = measurment.SpectrumList;
            }
            return rawSpectra;
        }

        public static void GetAllSpectraWithAccumulatedMS1(string filepath, out List<RawSpectrum> allSpectrumList, out List<RawSpectrum> accumulatedSpectrumList) {
            allSpectrumList = new List<RawSpectrum>();
            accumulatedSpectrumList = new List<RawSpectrum>();
            using (var rawDataAccess = new RawDataAccess(filepath, 0, false, false, false)) {
                var measurment = rawDataAccess.GetMeasurement();
                allSpectrumList = measurment.SpectrumList;
                accumulatedSpectrumList = measurment.AccumulatedSpectrumList;
            }
        }

        public static RawMeasurement LoadMeasurement(AnalysisFileBean file, bool isImagingMsData, bool isGuiProcess, int retry, int sleepMilliSeconds) {
            using (var access = new RawDataAccess(file.AnalysisFilePath, 0, false, isImagingMsData, isGuiProcess, file.RetentionTimeCorrectionBean.PredictedRt)) {
                for (var i = 0; i < retry; i++) {
                    var rawObj = access.GetMeasurement();
                    if (rawObj != null) {
                        file.MassRecalibration?.ApplyTo(rawObj.SpectrumList);
                        return rawObj;
                    }
                    Thread.Sleep(sleepMilliSeconds);
                }
                throw new FileLoadException($"Loading {file.AnalysisFilePath} failed.");
            }
        }

        public static RawCalibrationInfo ReadIonMobilityCalibrationInfo(string filepath) {
            using (var rawDataAccess = new RawDataAccess(filepath, 0, false, false, false)) {
                return rawDataAccess.ReadIonmobilityCalibrationInfo();
            }
        }

        public static bool IsSWATH(IReadOnlyList<RawSpectrum> spectra) {
            var precursorRanges = spectra.Where(n => n.MsLevel == 2).
                Select(n => n.Precursor.IsolationWindowUpperOffset - n.Precursor.IsolationWindowLowerOffset).
                ToList();
            if (precursorRanges.Average() > 5) return true;

            var distinctPrecursors = spectra.Where(n => n.MsLevel == 2).
                Select(n => n.Precursor.IsolationTargetMz).Distinct().ToList();
            if (distinctPrecursors.Count() < 100) return true;

            var precursorMin = distinctPrecursors.Min();
            var ms2pointnumber_havingsamemz = spectra.Where(n => n.MsLevel == 2).Count(n => Math.Abs(n.Precursor.IsolationTargetMz - precursorMin) < 0.1);
            var ms1pointnumber = spectra.Count(n => n.MsLevel == 1);

            if (Math.Abs(ms1pointnumber - ms2pointnumber_havingsamemz) < 10) return true;

            return false;
        }

        // converter
        public static ChromatogramPeakFeature GetChromatogramPeakFeature(PeakDetectionResult result, ChromXType type, ChromXUnit unit, double mass, IonMode ionMode) {
            if (result == null) return null;

            var basePeak = new BaseChromatogramPeakFeature
            {
                ChromScanIdLeft = result.ScanNumAtLeftPeakEdge,
                ChromScanIdTop = result.ScanNumAtPeakTop,
                ChromScanIdRight = result.ScanNumAtRightPeakEdge,
                ChromXsLeft = new ChromXs(result.ChromXAxisAtLeftPeakEdge, type, unit),
                ChromXsTop = new ChromXs(result.ChromXAxisAtPeakTop, type, unit),
                ChromXsRight = new ChromXs(result.ChromXAxisAtRightPeakEdge, type, unit),
                PeakHeightLeft = result.IntensityAtLeftPeakEdge,
                PeakHeightTop = result.IntensityAtPeakTop,
                PeakHeightRight = result.IntensityAtRightPeakEdge,
                PeakAreaAboveZero = result.AreaAboveZero,
                PeakAreaAboveBaseline = result.AreaAboveBaseline,
                Mass = mass,
            };
            if (type != ChromXType.Mz) {
                basePeak.ChromXsLeft.Mz = new MzValue(mass);
                basePeak.ChromXsTop.Mz = new MzValue(mass);
                basePeak.ChromXsRight.Mz = new MzValue(mass);
            }

            return new ChromatogramPeakFeature(basePeak)
            {
                MasterPeakID = result.PeakID,
                PeakID = result.PeakID,
                IonMode = ionMode,

                PeakShape = new ChromatogramPeakShape()
                {
                    SignalToNoise = result.SignalToNoise,
                    EstimatedNoise = result.EstimatedNoise,
                    BasePeakValue = result.BasePeakValue,
                    GaussianSimilarityValue = result.GaussianSimilarityValue,
                    IdealSlopeValue = result.IdealSlopeValue,
                    PeakPureValue = result.PeakPureValue,
                    ShapenessValue = result.ShapnessValue,
                    SymmetryValue = result.SymmetryValue,
                    AmplitudeOrderValue = result.AmplitudeOrderValue,
                    AmplitudeScoreValue = result.AmplitudeScoreValue
                }
            };
        }

        public static List<IsotopicPeak> GetIsotopicPeaks(IReadOnlyList<RawSpectrum> rawSpectrumList, int scanID, float targetedMz, float massTolerance, int maxIsotopes = 2) {
            if (scanID < 0 || rawSpectrumList == null || scanID > rawSpectrumList.Count - 1) return null;
            var spectrum = rawSpectrumList[scanID].Spectrum;
            return GetIsotopicPeaks(spectrum, targetedMz, massTolerance, maxIsotopes);
        }


        /// <summary>
        /// Reads the intensities of the M+0 to M+<paramref name="maxIsotopes"/> ions of a singly charged ion from an MS1 spectrum.
        /// The M+2 ions of S, Cl and Br are 11 to 14 mDa lighter than those of C, H, N and O, so both places are read, and the
        /// same holds for every heavier ion that holds a 34S, 37Cl or 81Br. A peak is counted once per isotope.
        /// </summary>
        public static List<IsotopicPeak> GetIsotopicPeaks(IReadOnlyList<RawPeakElement> spectrum, float targetedMz, float massTolerance, int maxIsotopes = 2) {
            return GetIsotopicPeaksCore(spectrum, targetedMz, massTolerance, maxIsotopes, readsHeavyElements: true);
        }

        /// <summary>
        /// Reads the isotopic peaks that are compared with the isotope list of a library compound: the M+n ions at the CHNO steps
        /// only, without the M+2 ions of S, Cl and Br that <see cref="GetIsotopicPeaks(IReadOnlyList{RawPeakElement}, float, float, int)"/> reads.
        /// </summary>
        /// <remarks>
        /// The comparison is by position, and the lists of the MSP, LBM and text libraries are not M+0, M+1, M+2: they hold no 13C,
        /// 18O, 37Cl and 81Br, and the third entry of a compound with N and S is 33S (0.8 %), not 34S. Against such a list the measured
        /// M+2 of a compound with S lowers its own similarity, and another formula of the same mass is put before it. When the lists
        /// are corrected, <see cref="GetIsotopicPeaks(IReadOnlyList{RawPeakElement}, float, float, int)"/> is the right reading here too.
        /// </remarks>
        public static List<IsotopicPeak> GetIsotopicPeaksForLibraryComparison(IReadOnlyList<RawPeakElement> spectrum, float targetedMz, float massTolerance, int maxIsotopes = 2) {
            return GetIsotopicPeaksCore(spectrum, targetedMz, massTolerance, maxIsotopes, readsHeavyElements: false);
        }

        private static List<IsotopicPeak> GetIsotopicPeaksCore(IReadOnlyList<RawPeakElement> spectrum, float targetedMz, float massTolerance, int maxIsotopes, bool readsHeavyElements) {
            var startID = SearchCollection.LowerBound(spectrum, new RawPeakElement() { Mz = targetedMz - massTolerance }, (a, b) => a.Mz.CompareTo(b.Mz));
            //var startID = GetMs1StartIndex(targetedMz, massTolerance, spectrum);
            var massDiffBase = MassDiffDictionary.CHNO_AverageStepSize;
            var maxIsotopeRange = (double)maxIsotopes;
            var isotopes = new List<IsotopicPeak>();
            for (int i = 0; i <= maxIsotopes; i++) {
                isotopes.Add(new IsotopicPeak() {
                    Mass = targetedMz + (double)i * massDiffBase,
                    MassDifferenceFromMonoisotopicIon = (double)i * massDiffBase
                });
            }

            for (int i = startID; i < spectrum.Count; i++) {
                var peak = spectrum[i];
                if (peak.Mz < targetedMz - massTolerance) continue;
                if (peak.Mz > targetedMz + massDiffBase * maxIsotopeRange + massTolerance) break;

                for (int j = 0; j < isotopes.Count; j++) {
                    if (IsIsotopicPeak(peak.Mz - targetedMz, j, massTolerance, readsHeavyElements)) {
                        isotopes[j].AbsoluteAbundance += peak.Intensity;
                    }
                }
            }

            if (isotopes[0].AbsoluteAbundance <= 0) return null;
            var baseIntensity = isotopes[0].AbsoluteAbundance;

            foreach (var isotope in isotopes)
                isotope.RelativeAbundance = isotope.AbsoluteAbundance / baseIntensity * 100;

            return isotopes;
        }

        /// <summary>
        /// Whether a mass difference from the monoisotopic ion fits the M+<paramref name="isotope"/> ion with 0, 1, 2, ... atoms of
        /// 34S, 37Cl or 81Br (from 34S, the smallest step, to 81Br, the largest) and C, H, N and O isotopes for the rest. Without
        /// <paramref name="readsHeavyElements"/> only the ion with none of these atoms fits.
        /// </summary>
        private static bool IsIsotopicPeak(double massDifference, int isotope, double massTolerance, bool readsHeavyElements) {
            var maxHeavy = readsHeavyElements ? isotope / 2 : 0;
            for (int heavy = 0; heavy <= maxHeavy; heavy++) {
                var rest = (isotope - heavy * 2) * MassDiffDictionary.CHNO_AverageStepSize;
                if (massDifference > rest + heavy * MassDiffDictionary.S34_S32 - massTolerance
                    && massDifference < rest + heavy * MassDiffDictionary.Br81_Br79 + massTolerance) {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Retrieves the fine isotopic peaks from a raw spectrum based on specified ion characteristics and mass tolerance. 
        /// This method aims to identify and isolate isotopic peaks corresponding to a specific ion feature within a raw mass spectrum.
        /// </summary>
        /// <param name="spectrum">The raw spectrum containing a sequence of m/z and intensity pairs. 
        /// It represents the entire scan data from which specific isotopic peaks are to be extracted.</param>
        /// <param name="ionFeature">The monoisotopic ion feature character, providing details such as charge state that are crucial for calculating isotopic peak positions.</param>
        /// <param name="mz">The theoretical m/z value of the monoisotopic ion. This value serves as the reference point for identifying isotopic peaks.</param>
        /// <param name="mzTolerance">The mass tolerance allowed when matching observed peaks to theoretical isotopic peak positions. 
        /// This value is used in a ± manner, effectively doubling the search width around the theoretical m/z value. For example, a massTolerance of 0.1 would search in a range of ±0.1 around the specified m/z, resulting in a total search width of 0.2.</param>
        /// <param name="maxIsotopes">The maximum number of isotopes to retrieve starting from the monoisotopic peak. This limit helps to narrow down the search to the most relevant isotopic peaks. Default is 2.</param>
        /// <returns>A list of fine isotopic peaks that have been identified within the specified mass tolerance and criteria. Each isotopic peak includes information such as the mass (m/z) and the absolute abundance (intensity).</returns>
        /// <remarks>
        /// This method is particularly useful for high-resolution mass spectrometry data analysis where precise isotopic peak identification is necessary for compound characterization and quantification.
        /// The method iterates through the raw spectrum, applying the mass tolerance and charge state information to accurately locate isotopic peaks relative to the specified monoisotopic peak.
        /// </remarks>
        public static List<IsotopicPeak> GetFineIsotopicPeaks(RawSpectrum spectrum, IonFeatureCharacter ionFeature, double mz, float mzTolerance, int maxIsotopes = 2) {
            var peaks = spectrum.Spectrum;
            var startID = peaks.LowerBound(mz - mzTolerance, (a, b) => a.Mz.CompareTo(b));
            var maxIsotopeRange = (maxIsotopes + .1d) / ionFeature.Charge;
            var diff = 1d / ionFeature.Charge;
            var isotopes = new List<IsotopicPeak>();
            for (int i = startID; i < peaks.Length; i++) {
                var peak = peaks[i];
                if (peak.Mz - mz > maxIsotopeRange + mzTolerance) break;
                if ((peak.Mz - mz + mzTolerance) % diff - mzTolerance * 2 < 1e-9) {
                    isotopes.Add(new IsotopicPeak { Mass = peak.Mz, AbsoluteAbundance = peak.Intensity, });
                }
            }
            return isotopes;
        }

        public static List<IsotopicPeak> GetIsotopicFinePeaks(IReadOnlyList<RawPeakElement> spectrum, float targetedMz, float massTolerance, int chargeNum, int maxIsotopes = 2) {
            var startID = SearchCollection.LowerBound(spectrum, new RawPeakElement() { Mz = targetedMz - massTolerance }, (a, b) => a.Mz.CompareTo(b.Mz));
            //var startID = GetMs1StartIndex(targetedMz, massTolerance, spectrum);
            var isotopes = new List<IsotopicPeak>();
            for (int i = startID; i < spectrum.Count; i++) {
                var peak = spectrum[i];
                if (peak.Mz < targetedMz - massTolerance) continue;
                if (peak.Mz > targetedMz + (double)maxIsotopes / chargeNum + 0.1 / chargeNum + massTolerance) break;
                isotopes.Add(new IsotopicPeak() { Mass = peak.Mz, AbsoluteAbundance = peak.Intensity });
            }
            return isotopes;
        }


        // index access
        public static int GetScanStartIndexByRt(float focusedRt, float rtTol, IReadOnlyList<RawSpectrum> spectrumList) {
            var targetRt = focusedRt - rtTol;
            return SearchCollection.LowerBound(
                spectrumList,
                targetRt,
                (spectrum, rt) => spectrum.ScanStartTime.CompareTo(rt));
        }

        public static int GetTargetCEIndexForMS2RawSpectrum(ChromatogramPeakFeature chromPeakFeature, double targetCE) {
            var targetSpecID = chromPeakFeature.MS2RawSpectrumID;
            if (targetCE >= 0) {
                var targetCEs = chromPeakFeature.MS2RawSpectrumID2CE;
                var isTargetCEFound = false;
                foreach (var pair in targetCEs) {
                    if (Math.Abs(pair.Value - targetCE) < 0.01) {
                        targetSpecID = pair.Key;
                        isTargetCEFound = true;
                    }
                }
                if (!isTargetCEFound) Console.WriteLine("Target CE cannot be found.");
            }
            return targetSpecID;
        }

        /// <summary>
        /// The product-ion scan at the target collision energy that is nearest the MS1 peak top.
        /// </summary>
        /// <remarks>
        /// <see cref="ChromatogramPeakFeature.MS2RawSpectrumID2CE"/> of an AIF feature holds every scan that was,
        /// while it was being filled, the closest so far at its energy, and it can be filled more than once over
        /// different scan ranges. <see cref="GetTargetCEIndexForMS2RawSpectrum"/> takes the last matching entry
        /// in enumeration order, which is then not always the nearest one: on a single-energy Thermo AIF file
        /// (ST004304 QC-D2-B) it chose a scan farther from the apex than the nearest one for 841 of 2,346 peaks.
        /// Returns <see cref="ChromatogramPeakFeature.MS2RawSpectrumID"/>, the product-ion scan of any energy nearest
        /// the peak top, when no scan has the target energy, as <see cref="GetTargetCEIndexForMS2RawSpectrum"/> does.
        /// Unlike it, this writes nothing to the console: the caller counts such features through the overload with
        /// <c>isTargetCEMissing</c> and reports one summary per file and energy.
        /// </remarks>
        public static int GetTargetCEIndexNearestPeakTop(ChromatogramPeakFeature chromPeakFeature, double targetCE) {
            return GetTargetCEIndexNearestPeakTop(chromPeakFeature, targetCE, out _);
        }

        /// <param name="isTargetCEMissing">
        /// True when a target energy is set (<paramref name="targetCE"/> &gt;= 0) and no product-ion scan of the feature has it,
        /// so that the returned scan, if any, is of another energy.
        /// </param>
        public static int GetTargetCEIndexNearestPeakTop(ChromatogramPeakFeature chromPeakFeature, double targetCE, out bool isTargetCEMissing) {
            var targetSpecID = chromPeakFeature.MS2RawSpectrumID;
            isTargetCEMissing = false;
            if (targetCE >= 0) {
                var top = chromPeakFeature.MS1RawSpectrumIdTop;
                var nearest = chromPeakFeature.MS2RawSpectrumID2CE
                    .Where(pair => Math.Abs(pair.Value - targetCE) < 0.01)
                    .OrderBy(pair => Math.Abs(pair.Key - top))
                    .ThenBy(pair => pair.Key)
                    .Select(pair => (int?)pair.Key)
                    .FirstOrDefault();
                if (nearest is int id) {
                    targetSpecID = id;
                }
                else {
                    isTargetCEMissing = true;
                }
            }
            return targetSpecID;
        }

        // get chromatograms
        public static Dictionary<int, ChromXs> GetID2ChromXs(IReadOnlyList<RawSpectrum> spectrumList, IonMode ionmode,
            ChromXType type = ChromXType.RT, ChromXUnit unit = ChromXUnit.Min) {
            var dict = new Dictionary<int, ChromXs>();
            if (spectrumList == null || spectrumList.Count == 0) return null;
            var scanPolarity = ionmode == IonMode.Positive ? ScanPolarity.Positive : ScanPolarity.Negative;
            foreach (var (spectrum, index) in spectrumList.WithIndex().Where(n => n.Item1.ScanPolarity == scanPolarity && n.Item1.MsLevel <= 1)) {
                var chromX = type == ChromXType.Drift ? spectrum.DriftTime : spectrum.ScanStartTime;
                dict[index] = new ChromXs(chromX, type, unit);
            }
            return dict;
        }

        /// <summary>
        /// from the list of m/z and intensity
        /// the list of scan (auto), times (by m/z), m/z, and intensity is created
        /// </summary>
        /// <param name="spectrum"></param>
        /// <returns></returns>
        public static List<ChromatogramPeak> ConvertRawPeakElementToChromatogramPeakList(RawPeakElement[] spectrum) {
            return ConvertRawPeakElementToChromatogramPeakList(spectrum, double.MinValue, double.MaxValue);
        }

        public static List<ChromatogramPeak> ConvertRawPeakElementToChromatogramPeakList(RawPeakElement[] spectrum, double minMz, double maxMz) {
            var chromPeaks = new List<ChromatogramPeak>();
            for (int i = 0; i < spectrum.Length; i++) {
                var mz = spectrum[i].Mz;
                var intensity = spectrum[i].Intensity;
                if (mz < minMz || mz > maxMz) continue;
                chromPeaks.Add(ChromatogramPeak.Create(i, mz, intensity, new MzValue(mz)));
            }
            return chromPeaks;
        }


        public static List<List<ChromatogramPeak>> GetMs2Peaklistlist(IDataProvider provider, double precursorMz,
            int startScanID, int endScanID, List<double> productMzList, ParameterBase param, AcquisitionType acquisitionType,
            double targetCE = -1, ChromXType type = ChromXType.RT, ChromXUnit unit = ChromXUnit.Min) {
            var chromPeakslist = new List<List<ChromatogramPeak>>();

            foreach (var productMz in productMzList) {
                var chromPeaks = GetMs2Peaklist(provider, precursorMz, productMz, startScanID, endScanID, param, targetCE, acquisitionType, type, unit);
                chromPeakslist.Add(chromPeaks);
            }
            return chromPeakslist;
        }

        public static List<ChromatogramPeak> GetMs2Peaklist(IDataProvider provider,
            double precursorMz, double productMz, int startID, int endID, ParameterBase param,
            double targetCE, AcquisitionType acquisitionType, ChromXType type, ChromXUnit unit) {
            var chromPeaks = new List<ChromatogramPeak>();
            for (int i = startID; i <= endID; i++) {
                var spec = provider.LoadMsSpectrumFromIndex(i);
                if (spec.MsLevel == 2 && spec.Precursor != null) {
                    if (targetCE >= 0 && spec.CollisionEnergy >= 0 && Math.Abs(targetCE - spec.CollisionEnergy) > 1) continue; // for AIF mode

                    if (IsInMassWindow(precursorMz, spec, param.CentroidMs1Tolerance, acquisitionType)) {
                        (double basepeakMz, _, double summedIntensity) = new Spectrum(spec.Spectrum).RetrieveBin(productMz, param.CentroidMs2Tolerance);
                        var chromX = type == ChromXType.Drift ? new ChromXs(spec.DriftTime, type, unit) : new ChromXs(spec.ScanStartTime, type, unit);
                        var id = type == ChromXType.Drift ? spec.OriginalIndex : spec.Index;
                        chromPeaks.Add(new ChromatogramPeak(id, basepeakMz, summedIntensity, chromX));
                    }
                }
            }
            return chromPeaks;
        }

        /// <summary>
        /// The MS/MS traces of <paramref name="pMzValues"/>: one array per product m/z, in the order given, holding one
        /// peak per product-ion scan in [<paramref name="startScanID"/>, <paramref name="endScanID"/>] whose isolation
        /// window holds <paramref name="precursorMz"/> (and, when <paramref name="targetCE"/> is 0 or more, whose collision
        /// energy is within 1 of it), in scan order, with the intensity <see cref="RetrieveIntensitiesFromMzValues(IReadOnlyList{double}, IReadOnlyList{RawPeakElement}, double)"/>
        /// sums for that m/z in that scan.
        /// </summary>
        /// <remarks>
        /// The scans are walked once first, to know which contribute, so every array is made at its final length and one
        /// intensity buffer serves every scan; the spectrum collection is taken from the provider once, at the first scan,
        /// instead of once per scan. The scans, peaks and sums, and their order, are those of the former version, which
        /// grew one list per product m/z and allocated an intensity array per scan.
        /// </remarks>
        public static List<ValuePeak[]> GetMs2ValuePeaks(IDataProvider provider, double precursorMz,
            int startScanID, int endScanID, IReadOnlyList<double> pMzValues, ParameterBase param, AcquisitionType acquisitionType,
            double targetCE = -1, ChromXType type = ChromXType.RT, ChromXUnit unit = ChromXUnit.Min) {
            return GetMs2ValuePeaks(provider, precursorMz, startScanID, endScanID, pMzValues, param, acquisitionType, targetCE, type, unit, StageAccumulator.Off);
        }

        /// <summary>
        /// As the overload without <paramref name="retrieveTiming"/>, and adds to it, for the stage timing, the time of
        /// each <see cref="RetrieveIntensitiesFromMzValues(double[], RawPeakElement[], double, double[])"/> call. The peaks are the same.
        /// </summary>
        public static List<ValuePeak[]> GetMs2ValuePeaks(IDataProvider provider, double precursorMz,
            int startScanID, int endScanID, IReadOnlyList<double> pMzValues, ParameterBase param, AcquisitionType acquisitionType,
            double targetCE, ChromXType type, ChromXUnit unit, StageAccumulator retrieveTiming) {
            var mzValues = new double[pMzValues.Count];
            for (int j = 0; j < mzValues.Length; j++) {
                mzValues[j] = pMzValues[j];
            }

            // provider.LoadMsSpectrumFromIndex(i) is provider.LoadMsSpectrums()[i], or null when i < 0.
            IReadOnlyList<RawSpectrum>? spectra = null;
            var scans = new List<RawSpectrum>();
            for (int i = startScanID; i <= endScanID; i++) {
                var spec = i < 0 ? null : (spectra ??= provider.LoadMsSpectrums())[i];
                if (spec.MsLevel == 2 && spec.Precursor != null) {
                    if (targetCE >= 0 && spec.CollisionEnergy >= 0 && Math.Abs(targetCE - spec.CollisionEnergy) > 1) continue; // for AIF mode

                    if (IsInMassWindow(precursorMz, spec, param.CentroidMs1Tolerance, acquisitionType)) {
                        scans.Add(spec);
                    }
                }
            }

            var traces = new ValuePeak[mzValues.Length][];
            for (int j = 0; j < traces.Length; j++) {
                traces[j] = new ValuePeak[scans.Count];
            }
            var intensities = new double[mzValues.Length];
            double bin = param.CentroidMs2Tolerance;
            for (int t = 0; t < scans.Count; t++) {
                var spec = scans[t];
                var chromX = type == ChromXType.Drift ? spec.DriftTime : spec.ScanStartTime;
                var id = type == ChromXType.Drift ? spec.OriginalIndex : spec.Index;
                using (retrieveTiming.Measure()) {
                    RetrieveIntensitiesFromMzValues(mzValues, spec.Spectrum, bin, intensities);
                }
                for (int j = 0; j < mzValues.Length; j++) {
                    traces[j][t] = new ValuePeak(id, chromX, mzValues[j], intensities[j]);
                }
            }
            return new List<ValuePeak[]>(traces);
        }

        /// <summary>
        /// For each m/z of <paramref name="mzValues"/>, in the order given, the sum of the intensities of the peaks within
        /// <paramref name="bin"/> of it, added in peak order.
        /// </summary>
        /// <remarks>
        /// One forward walk over <paramref name="peaks"/>, whose ways are kept as they always were:
        /// <list type="bullet">
        /// <item>each m/z starts at the peak that ended the previous m/z's walk (its first peak neither below nor inside
        /// the window), or where the previous walk started when no peak ended it, so a peak behind that point is not read
        /// again, whatever the order of the m/z values or of the peaks;</item>
        /// <item>a peak below the window is passed over and the walk goes on;</item>
        /// <item>when the peak that ended a walk is the last peak, every later m/z gets 0.</item>
        /// </list>
        /// </remarks>
        public static double[] RetrieveIntensitiesFromMzValues(
            IReadOnlyList<double> mzValues,
            IReadOnlyList<RawPeakElement> peaks, double bin) {
            double[] searchedPeaks = new double[mzValues.Count];
            if (searchedPeaks.Length == 0) {
                return searchedPeaks;
            }
            if (mzValues is not double[] mzArray) {
                mzArray = new double[searchedPeaks.Length];
                for (int i = 0; i < mzArray.Length; i++) {
                    mzArray[i] = mzValues[i];
                }
            }
            if (peaks is not RawPeakElement[] peakArray) {
                peakArray = new RawPeakElement[peaks.Count];
                for (int j = 0; j < peakArray.Length; j++) {
                    peakArray[j] = peaks[j];
                }
            }
            RetrieveIntensitiesFromMzValues(mzArray, peakArray, bin, searchedPeaks);
            return searchedPeaks;
        }

        /// <summary>
        /// <see cref="RetrieveIntensitiesFromMzValues(IReadOnlyList{double}, IReadOnlyList{RawPeakElement}, double)"/> into
        /// <paramref name="destination"/>, whose first <c>mzValues.Length</c> entries are all written, on arrays (the list
        /// interfaces cost a call for every read of a peak, and the walk reads tens of thousands of peaks per scan).
        /// </summary>
        internal static void RetrieveIntensitiesFromMzValues(double[] mzValues, RawPeakElement[] peaks, double bin, double[] destination) {
            int remaindIndexM = 0;
            int i = 0;
            for (; i < mzValues.Length; i++) {
                var mz = mzValues[i];
                var lower = mz - bin;
                var sumintensity = 0.0;
                var j = remaindIndexM;
                // The leading peaks below the window, which the loop below would pass over one at a time.
                while (j < peaks.Length && peaks[j].Mz < lower) {
                    j++;
                }
                for (; j < peaks.Length; j++) {
                    if (peaks[j].Mz < lower) continue;
                    else if (Math.Abs(mz - peaks[j].Mz) < bin) {
                        sumintensity += peaks[j].Intensity;
                    }
                    else { remaindIndexM = j; break; }
                }
                destination[i] = sumintensity;
                if (remaindIndexM == peaks.Length - 1) {
                    i++;
                    break;
                }
            }
            for (; i < mzValues.Length; i++) {
                destination[i] = 0d;
            }
        }

        private static bool IsInMassWindow(double mass, RawSpectrum spec, double msTol, AcquisitionType type) {
            var specPreMz = spec.Precursor.IsolationTargetMz;
            switch (type) {
                case AcquisitionType.AIF:
                case AcquisitionType.SWATH:
                    var upperOffset = spec.Precursor.IsolationWindowUpperOffset;
                    var lowerOffset = spec.Precursor.IsolationWindowLowerOffset;
                    return specPreMz - lowerOffset <= mass && mass < specPreMz + upperOffset;
                case AcquisitionType.DDA:
                    return Math.Abs(specPreMz - mass) <= msTol;
                default:
                    throw new NotSupportedException(nameof(type));
            }
        }

        public static Chromatogram GetBaselineCorrectedPeaklistByMassAccuracy(IReadOnlyList<RawSpectrum> spectrumList, double centralRt, double rtBegin, double rtEnd,
            double quantMass, ParameterBase param) {
            var peaklist = new List<ChromatogramPeak>();
            var scanPolarity = param.IonMode == IonMode.Positive ? ScanPolarity.Positive : ScanPolarity.Negative;
            var sliceWidth = param.CentroidMs1Tolerance;

            for (int i = 0; i < spectrumList.Count; i++) {
                var spectrum = spectrumList[i];

                if (spectrum.MsLevel > 1) continue;
                if (spectrum.ScanPolarity != scanPolarity) continue;
                if (spectrum.ScanStartTime < rtBegin) continue;
                if (spectrum.ScanStartTime > rtEnd) break;

                var massSpectra = spectrum.Spectrum;

                var sum = 0.0;
                var maxIntensityMz = double.MinValue;
                var maxMass = quantMass;
                //var startIndex = GetMs1StartIndex(quantMass, sliceWidth, massSpectra);
                var startIndex = SearchCollection.LowerBound(massSpectra, new RawPeakElement() { Mz = quantMass - sliceWidth }, (a, b) => a.Mz.CompareTo(b.Mz));

                for (int j = startIndex; j < massSpectra.Length; j++) {
                    if (massSpectra[j].Mz < quantMass - sliceWidth) continue;
                    else if (quantMass - sliceWidth <= massSpectra[j].Mz && massSpectra[j].Mz < quantMass + sliceWidth) {
                        sum += massSpectra[j].Intensity;
                        if (maxIntensityMz < massSpectra[j].Intensity) {
                            maxIntensityMz = massSpectra[j].Intensity; maxMass = (float)massSpectra[j].Mz;
                        }
                    }
                    else if (massSpectra[j].Mz >= quantMass + sliceWidth) break;
                }
                peaklist.Add(new ChromatogramPeak(spectrum.Index, maxMass, sum, new RetentionTime(spectrum.ScanStartTime)));
            }

            var minLeftIntensity = double.MaxValue;
            var minRightIntensity = double.MaxValue;
            var minLeftID = 0;
            var minRightID = peaklist.Count - 1;

            //searching local left minimum
            for (int i = 0; i < peaklist.Count - 1; i++) {
                var peak = peaklist[i];
                if (peak.ChromXs.Value >= centralRt) break;
                if (peak.Intensity < minLeftIntensity) {
                    minLeftIntensity = peak.Intensity;
                    minLeftID = i;
                }
            }

            //searching local right minimum
            for (int i = peaklist.Count - 1; i >= 0; i--) {
                var peak = peaklist[i];
                if (peak.ChromXs.Value <= centralRt) break;
                if (peak.Intensity < minRightIntensity) {
                    minRightIntensity = peak.Intensity;
                    minRightID = i;
                }
            }

            var baselineCorrectedPeaklist = GetBaselineCorrectedPeaklist(peaklist, minLeftID, minRightID);

            return new Chromatogram(baselineCorrectedPeaklist, ChromXType.RT, ChromXUnit.Min);
        }

        public static List<ChromatogramPeak> GetBaselineCorrectedPeaklist(List<ChromatogramPeak> peaklist, int minLeftID, int minRightID) {
            var baselineCorrectedPeaklist = new List<ChromatogramPeak>();
            if (peaklist == null || peaklist.Count == 0) return baselineCorrectedPeaklist;

            double coeff = (peaklist[minRightID].Intensity - peaklist[minLeftID].Intensity) /
                (peaklist[minRightID].ChromXs.Value - peaklist[minLeftID].ChromXs.Value);
            double intercept = (peaklist[minRightID].ChromXs.Value * peaklist[minLeftID].Intensity -
                peaklist[minLeftID].ChromXs.Value * peaklist[minRightID].Intensity) /
                (peaklist[minRightID].ChromXs.Value - peaklist[minLeftID].ChromXs.Value);
            double correctedIntensity = 0;
            for (int i = 0; i < peaklist.Count; i++) {
                correctedIntensity = peaklist[i].Intensity - (int)(coeff * peaklist[i].ChromXs.Value + intercept);
                if (correctedIntensity >= 0)
                    baselineCorrectedPeaklist.Add(new ChromatogramPeak(peaklist[i].ID, peaklist[i].Mass, correctedIntensity, peaklist[i].ChromXs));
                else
                    baselineCorrectedPeaklist.Add(new ChromatogramPeak(peaklist[i].ID, peaklist[i].Mass, 0, peaklist[i].ChromXs));
            }

            return baselineCorrectedPeaklist;
        }

        // get chromatogram (ion mobility data)
        public static Chromatogram GetDriftChromatogramByScanRtMz(IReadOnlyList<RawSpectrum> spectrumList, int scanID, float rt, float rtWidth, float mz, float mztol) {
            var driftBinToChromPeak = new Dictionary<int, ChromatogramPeak>();
            var driftBinToBasePeakIntensity = new Dictionary<int, double>();

            void SetChromatogramPeak(RawSpectrum spectrum) {
                var driftTime = spectrum.DriftTime;
                var driftBin = (int)(driftTime * 1000);

                var intensity = GetIonAbundanceOfMzInSpectrum(spectrum.Spectrum, mz, mztol, out double basepeakMz, out double basepeakIntensity);
                if (driftBinToChromPeak.TryGetValue(driftBin, out var chromPeak)) {
                    chromPeak.Intensity += intensity;
                    if (driftBinToBasePeakIntensity[driftBin] < basepeakIntensity) {
                        driftBinToBasePeakIntensity[driftBin] = basepeakIntensity;
                        chromPeak.Mass = basepeakMz;
                    }
                }
                else {
                    driftBinToChromPeak[driftBin] = new ChromatogramPeak(spectrum.Index, basepeakMz, intensity, new ChromXs(driftTime, ChromXType.Drift, ChromXUnit.Msec));
                    driftBinToBasePeakIntensity[driftBin] = basepeakIntensity;
                }
            }

            //accumulating peaks from peak top to peak left
            for (int i = scanID + 1; i >= 0; i--) {
                var spectrum = spectrumList[i];
                if (spectrum.MsLevel != 1) continue;
                if (spectrum.ScanStartTime < rt - rtWidth * 0.5) break;
                SetChromatogramPeak(spectrum);
            }

            //accumulating peaks from peak top to peak right
            for (int i = scanID + 2; i < spectrumList.Count; i++) {
                var spectrum = spectrumList[i];
                if (spectrum.MsLevel != 1) continue;
                if (spectrum.ScanStartTime > rt + rtWidth * 0.5) break;
                SetChromatogramPeak(spectrum);
            }

            return new Chromatogram(driftBinToChromPeak.Values.OrderBy(n => n.ChromXs.Value).ToList(), ChromXType.Drift, ChromXUnit.Msec);
        }

        public static List<ChromatogramPeak> GetDriftChromatogramByRtRange(IReadOnlyList<RawSpectrum> spectrumList,
           float rtBegin, float rtEnd, float mz, float mztol, float minDt, float maxDt) {
            var minRt = Math.Min(rtBegin, rtEnd);
            var maxRt = Math.Max(rtBegin, rtEnd);
            var centerRt = (maxRt + minRt) * 0.5F;
            var rtWidth = maxRt - minRt;

            return GetDriftChromatogramByRtMz(spectrumList, centerRt, rtWidth, mz, mztol, minDt, maxDt);
        }

        public static List<ChromatogramPeak> GetDriftChromatogramByRtMz(IReadOnlyList<RawSpectrum> spectrumList,
           float rt, float rtWidth, float mz, float mztol, float minDt, float maxDt) {

            var startID = GetScanStartIndexByRt(rt, rtWidth * 0.5F, spectrumList);
            var driftBinToPeak = new Dictionary<int, ChromatogramPeak>();
            var driftBinToBasePeak = new Dictionary<int, SpectrumPeak>();

            for (int i = startID; i < spectrumList.Count; i++) {

                var spectrum = spectrumList[i];
                var massSpectra = spectrum.Spectrum;
                var retention = spectrum.ScanStartTime;
                var driftTime = spectrum.DriftTime;
                var driftScan = spectrum.DriftScanNumber;
                var driftBin = (int)(driftTime * 1000);

                if (retention < rt - rtWidth * 0.5) continue;
                if (driftTime < minDt || driftTime > maxDt) continue;
                if (retention > rt + rtWidth * 0.5) break;

                var basepeakMz = 0.0;
                var basepeakIntensity = 0.0;
                var intensity = GetIonAbundanceOfMzInSpectrum(massSpectra, mz, mztol,
                    out basepeakMz, out basepeakIntensity);
                if (!driftBinToPeak.ContainsKey(driftBin)) {
                    driftBinToPeak[driftBin] = new ChromatogramPeak(spectrum.Index, basepeakMz, intensity, new ChromXs(driftTime, ChromXType.Drift, ChromXUnit.Msec));
                    driftBinToBasePeak[driftBin] = new SpectrumPeak() { Mass = basepeakMz, Intensity = basepeakIntensity };
                }
                else {
                    driftBinToPeak[driftBin].Intensity += intensity;
                    if (driftBinToBasePeak[driftBin].Intensity < basepeakIntensity) {
                        driftBinToBasePeak[driftBin].Mass = basepeakMz;
                        driftBinToBasePeak[driftBin].Intensity = basepeakIntensity;
                        driftBinToPeak[driftBin].Mass = basepeakMz;
                    }
                }
            }
            var peaklist = new List<ChromatogramPeak>();
            foreach (var value in driftBinToPeak.Values) {
                peaklist.Add(value);
            }

            peaklist = peaklist.OrderBy(n => n.ChromXs.Value).ToList();
            return peaklist;
        }

        public static double GetIonAbundanceOfMzInSpectrum(RawPeakElement[] massSpectra,
            float mz, float mztol, out double basepeakMz, out double basepeakIntensity) {
            var startIndex = SearchCollection.LowerBound(massSpectra, mz - mztol, (a, b) => a.Mz.CompareTo(b));
            // var startIndex = GetMs1StartIndex(mz, mztol, massSpectra);
            double sum = 0, maxIntensityMz = 0.0, maxMass = mz;

            //bin intensities for focused MZ +- ms1Tolerance
            for (int j = startIndex; j < massSpectra.Length; j++) {
                if (massSpectra[j].Mz < mz - mztol) continue;
                else if (mz - mztol <= massSpectra[j].Mz &&
                    massSpectra[j].Mz <= mz + mztol) {
                    sum += massSpectra[j].Intensity;
                    if (maxIntensityMz < massSpectra[j].Intensity) {
                        maxIntensityMz = massSpectra[j].Intensity;
                        maxMass = massSpectra[j].Mz;
                    }
                }
                else if (massSpectra[j].Mz > mz + mztol) break;
            }
            basepeakMz = maxMass;
            basepeakIntensity = maxIntensityMz;
            return sum;
        }

        public static List<SpectrumPeak> GetAverageSpectrum(IReadOnlyList<RawSpectrum> spectrumList, double start, double end, double bin, int targetExperimentID = -1) {
            var min = Math.Min(start, end);
            var max = Math.Max(start, end);
            var lo = SearchCollection.LowerBound(spectrumList, new RawSpectrum() { ScanStartTime = min }, (a, b) => a.ScanStartTime.CompareTo(b.ScanStartTime));
            var hi = SearchCollection.UpperBound(spectrumList, new RawSpectrum() { ScanStartTime = max }, (a, b) => a.ScanStartTime.CompareTo(b.ScanStartTime));
            var points = new List<int>();
            for (int i = lo; i < hi; i++) {
                var spec = spectrumList[i];
                if (targetExperimentID == -1) {
                    points.Add(i);
                }
                else if (targetExperimentID == spec.ExperimentID) {
                    points.Add(i);
                }
            }
            return GetAverageSpectrum(spectrumList, points, bin);
        }


        public static List<SpectrumPeak> GetAverageSpectrum(IReadOnlyList<RawSpectrum> spectrumList, List<int> points, double bin) {
            var targets = new List<RawSpectrum>(points.Count);
            foreach (var point in points) {
                if (point < 0 || point > spectrumList.Count - 1) continue;
                targets.Add(spectrumList[point]);
            }
            return GetAverageSpectrum(targets, bin);
        }

        public static List<SpectrumPeak> GetAverageSpectrum(IReadOnlyCollection<RawSpectrum> spectrumList, double bin) {
            var peaks = new List<SpectrumPeak>();
            var mass2peaks = new Dictionary<int, List<SpectrumPeak>>();
            var factor = 1.0 / bin;

            foreach (var spec in spectrumList) {
                foreach (var peak in spec.Spectrum) {
                    var mass = (int)(peak.Mz * factor);
                    var intensity = peak.Intensity;
                    var spectrumPeak = new SpectrumPeak() { Mass = peak.Mz, Intensity = intensity };
                    if (mass2peaks.ContainsKey(mass)) {
                        mass2peaks[mass].Add(spectrumPeak);
                    }
                    else {
                        mass2peaks[mass] = new List<SpectrumPeak>() { spectrumPeak };
                    }
                }
            }

            foreach (var item in mass2peaks) {
                var repMass = item.Value.Argmax(n => n.Intensity).Mass;
                var aveIntensity = item.Value.Sum(n => n.Intensity) / spectrumList.Count;
                var peak = new SpectrumPeak() { Mass = repMass, Intensity = aveIntensity };
                peaks.Add(peak);
            }
            return peaks;
        }

        public static List<SpectrumPeak> GetSubtractSpectrum(IReadOnlyList<RawSpectrum> spectrumList, 
            double mainStart, double mainEnd, 
            double subtractStart, double subtractEnd,
            double bin, int targetExperimentID = -1) {
            var mainAveSpec = GetAverageSpectrum(spectrumList, mainStart, mainEnd, bin, targetExperimentID);
            var subtractAveSpec = GetAverageSpectrum(spectrumList, subtractStart, subtractEnd, bin, targetExperimentID);

            return GetSubtractSpectrum(mainAveSpec, subtractAveSpec, bin);
        }

        public static List<SpectrumPeak> GetSubtractSpectrum(IReadOnlyList<SpectrumPeak> mainPeaks, IReadOnlyList<SpectrumPeak> subtractPeaks, double bin) {
            var peaks = new List<SpectrumPeak>();
            var mass2peaks = new Dictionary<int, List<SpectrumPeak>>();
            var factor = 1.0 / bin;

            foreach (var peak in mainPeaks) {
                var mass = (int)(peak.Mass * factor);
                var intensity = peak.Intensity;
                var spectrumPeak = new SpectrumPeak() { Mass = peak.Mass, Intensity = intensity };
                if (mass2peaks.ContainsKey(mass)) {
                    mass2peaks[mass].Add(spectrumPeak);
                }
                else {
                    mass2peaks[mass] = new List<SpectrumPeak>() { spectrumPeak };
                }
            }

            var mass2peak = new Dictionary<int, SpectrumPeak>();
            foreach (var item in mass2peaks) {
                var repMass = item.Value.Argmax(n => n.Intensity).Mass;
                var intensity = item.Value.Sum(n => n.Intensity);
                var peak = new SpectrumPeak() { Mass = repMass, Intensity = intensity };

                var binnedMass = (int)(repMass * factor);
                if (mass2peak.ContainsKey(binnedMass)) {
                    mass2peak[binnedMass].Intensity += intensity;
                }
                else {
                    mass2peak[binnedMass] = peak;
                }
            }

            foreach (var peak in subtractPeaks) {
                var mass = (int)(peak.Mass * factor);
                var intensity = peak.Intensity;

                if (!mass2peak.ContainsKey(mass)) continue;
                else {
                    mass2peak[mass].Intensity -= intensity;
                }
            }

            foreach (var item in mass2peak) {
                var peak = item.Value;
                if (peak.Intensity > 0) {
                    peaks.Add(peak);
                }
            }
            return peaks;
        }

        public static List<(ValuePeak[], double)> GetAccumulatedMs2PeakListList(IDataProvider provider,
             ChromatogramPeakFeature rtChromPeakFeature, List<SpectrumPeak> curatedSpectrum, double minDriftTime, double maxDriftTime, IonMode ionMode) {
            // var ms2peaklistlist = new List<List<ChromatogramPeak>>();
            var ms2peaklistlist = new List<(ValuePeak[], double)>();
            var scanPolarity = ionMode == IonMode.Positive ? ScanPolarity.Positive : ScanPolarity.Negative;

            var rt = rtChromPeakFeature.PeakFeature.ChromXsTop.Value;
            var rtLeft = rtChromPeakFeature.PeakFeature.ChromXsLeft.Value;
            var rtRight = rtChromPeakFeature.PeakFeature.ChromXsRight.Value;

            var binMultiplyFactor = 1000;
            var accumulatedRtRange = 1f;
            if (rtRight - rt > accumulatedRtRange) {
                //Console.WriteLine("Peak: " + pSpot.PeakID + " has large peak width (left: " + rtLeft + ", top: " + rt + ", right: " + rtRight + ").");
                rtRight = rt + accumulatedRtRange;
            }
            if (rt - rtLeft > accumulatedRtRange) {
                //Console.WriteLine("Peak: " + pSpot.PeakID + " has large peak width (left: " + rtLeft + ", top: " + rt + ", right: " + rtRight + ").");
                rtLeft = rt - accumulatedRtRange;
            }

            var mz = rtChromPeakFeature.PeakFeature.Mass;
            var scanID = rtChromPeakFeature.MS1RawSpectrumIdTop;

            // <mzBin, <driftTimeIndex, [driftTimeBin, accumulatedIntensity]>>
            var chromatogramBin = new Dictionary<int, Dictionary<int, double[]>>();

            // <mzBin, <driftTimeBin, driftTimeIndex>>
            var driftTimeIndexDic = new Dictionary<int, Dictionary<int, int>>();

            // <mz, driftTimeIndex>
            var driftTimeCounter = new Dictionary<int, int>();

            var driftTimeBinSet = new HashSet<int>();
            //set initial mz
            foreach (var peak in curatedSpectrum) {
                var massBin = (int)(peak.Mass * binMultiplyFactor + 0.5);
                if (!driftTimeCounter.ContainsKey(massBin))
                {
                    var index = 0;
                    driftTimeCounter.Add(massBin, index + 1);
                }
            }

            //accumulating peaks from peak top to peak left
            for (int i = scanID; i >= 0; i--) {
                var spectrum = provider.LoadMsSpectrumFromIndex(i);
                if (spectrum.ScanPolarity != scanPolarity) continue;
                if (spectrum.MsLevel <= 1) continue;
                if (spectrum.ScanStartTime < rtLeft) break;
                if (spectrum.DriftTime < minDriftTime || spectrum.DriftTime > maxDriftTime) continue;
                var massSpectra = spectrum.Spectrum;
                foreach (var s in massSpectra) {
                    var massBin = (int)(s.Mz * binMultiplyFactor + 0.5);
                    var driftBin = (int)(spectrum.DriftTime * binMultiplyFactor + 0.5);

                    driftTimeBinSet.Add(driftBin);
                    if (!driftTimeCounter.ContainsKey(massBin)) continue;
                    if (driftTimeIndexDic.ContainsKey(massBin)) {
                        if (driftTimeIndexDic[massBin].ContainsKey(driftBin)) {
                            chromatogramBin[massBin][driftTimeIndexDic[massBin][driftBin]][1] += s.Intensity;
                        }
                        else {
                            driftTimeIndexDic[massBin].Add(driftBin, driftTimeCounter[massBin]);
                            chromatogramBin[massBin][driftTimeIndexDic[massBin][driftBin]] = new double[] { driftBin, s.Intensity };
                            driftTimeCounter[massBin] += 1;
                        }
                    }
                    else {
                        // <driftBint, driftTimeIndex>
                        var tmp1 = new Dictionary<int, int>();
                        tmp1.Add(driftBin, 0);
                        driftTimeIndexDic.Add(massBin, tmp1);

                        // <driftTimeIndex, [driftBin, intensity]>
                        var tmp2 = new Dictionary<int, double[]>();
                        tmp2.Add(0, new double[] { driftBin, s.Intensity });
                        chromatogramBin.Add(massBin, tmp2);
                    }
                }
            }

            var count = provider.Count();
            for (int i = scanID + 1; i < count; i++) {
                var spectrum = provider.LoadMsSpectrumFromIndex(i);
                if (spectrum.ScanPolarity != scanPolarity) continue;
                if (spectrum.MsLevel == 1) continue;
                if (spectrum.DriftTime < minDriftTime || spectrum.DriftTime > maxDriftTime) continue;
                if (spectrum.ScanStartTime > rtRight) break;

                var massSpectra = spectrum.Spectrum;

                foreach (var s in massSpectra) {
                    var massBin = (int)(s.Mz * binMultiplyFactor + 0.5);
                    var driftBin = (int)(spectrum.DriftTime * binMultiplyFactor + 0.5);
                    driftTimeBinSet.Add(driftBin);
                    if (!driftTimeCounter.ContainsKey(massBin)) continue;

                    if (driftTimeIndexDic.ContainsKey(massBin)) {
                        if (driftTimeIndexDic[massBin].ContainsKey(driftBin)) {
                            chromatogramBin[massBin][driftTimeIndexDic[massBin][driftBin]][1] += s.Intensity;
                        }
                        else {
                            driftTimeIndexDic[massBin].Add(driftBin, driftTimeCounter[massBin]);
                            chromatogramBin[massBin][driftTimeIndexDic[massBin][driftBin]] = new double[] { driftBin, s.Intensity };
                            driftTimeCounter[massBin] += 1;
                        }
                    }
                    else {
                        // <driftBint, driftTimeIndex>
                        var tmp1 = new Dictionary<int, int>();
                        tmp1.Add(driftBin, 0);
                        driftTimeIndexDic.Add(massBin, tmp1);

                        // <driftTimeIndex, [driftBin, intensity]>
                        var tmp2 = new Dictionary<int, double[]>();
                        tmp2.Add(0, new double[] { driftBin, s.Intensity });
                        chromatogramBin.Add(massBin, tmp2);
                    }
                }
            }

            foreach (var mzBin in chromatogramBin.Keys) {
                var peaklist = new List<double[]>();
                var targetMz = Math.Round((double)mzBin / binMultiplyFactor, 3);
                // <driftTimeIndex, [driftBin, accumulatedIntensity]>
                var targetChromato = chromatogramBin[mzBin];
                var tmpDriftTimeBinSet = new HashSet<int>();
                foreach (var values in targetChromato.Values) {
                    tmpDriftTimeBinSet.Add((int)(values[0] + 0.5));
                    var driftTime = Math.Round(values[0] / binMultiplyFactor, 3);
                    peaklist.Add(new double[] { 0, driftTime, targetMz, values[1] });
                }
                foreach (var df in driftTimeBinSet.Except(tmpDriftTimeBinSet)) {
                    // add not detected driftTime
                    var driftTime = Math.Round((double)df / binMultiplyFactor, 3);
                    peaklist.Add(new double[] { 0, driftTime, targetMz, 0 });
                }
                var sortedPeaklist = peaklist.OrderBy(n => n[1]).ToList();
                var ms2peaklist = new ValuePeak[sortedPeaklist.Count];
                for (int i = 0; i < sortedPeaklist.Count; i++) {
                    ms2peaklist[i] = new ValuePeak(i, sortedPeaklist[i][1], sortedPeaklist[i][2], sortedPeaklist[i][3]);
                }
                ms2peaklistlist.Add((ms2peaklist, targetMz));

                //foreach (var peaks in sortedPeaklist) {
                //    ms2peaklist.Add(new ChromatogramPeak(counter, peaks[2], peaks[3], new ChromXs(peaks[1], ChromXType.Drift, ChromXUnit.Msec)));
                //    counter++;
                //}
            }
            return ms2peaklistlist;
        }


        // get spectrum
        public static List<SpectrumPeak> GetMassSpectrum(IReadOnlyList<RawSpectrum> spectrumList, MSDecResult msdecResult, ExportspectraType type, int msScanPoint, ParameterBase param, AcquisitionType acquisitionType) {
            if (msScanPoint < 0) return new List<SpectrumPeak>();
            if (type == ExportspectraType.deconvoluted) return msdecResult.Spectrum;
            if (type == ExportspectraType.centroid && acquisitionType == AcquisitionType.DDA) return msdecResult.Spectrum;

            var spectra = new List<SpectrumPeak>();
            var spectrum = spectrumList[msScanPoint];
            var massSpectra = spectrum.Spectrum;

            var mzBegin = param.MachineCategory == MachineCategory.GCMS ? param.MassRangeBegin : param.Ms2MassRangeBegin;
            var mzEnd = param.MachineCategory == MachineCategory.GCMS ? param.MassRangeEnd : param.Ms2MassRangeEnd;

            for (int i = 0; i < massSpectra.Length; i++) {
                if (massSpectra[i].Mz < mzBegin) continue;
                if (massSpectra[i].Mz > mzEnd) continue;
                spectra.Add(new SpectrumPeak() { Mass = massSpectra[i].Mz, Intensity = massSpectra[i].Intensity });
            }

            var amplitudeTop = spectra.DefaultIfEmpty().Max(p => p?.Intensity ?? 0d);
            var cutoff = Math.Max(amplitudeTop * param.ChromDecBaseParam.RelativeAmplitudeCutoff, param.ChromDecBaseParam.AmplitudeCutoff);
            if (param.MS2DataType == MSDataType.Centroid) return spectra.Where(n => n.Intensity > cutoff).ToList();
            if (spectra.Count == 0) return new List<SpectrumPeak>();
            if (type == ExportspectraType.profile) return spectra;

           // var centroidedSpectra = SpectralCentroiding.Centroid(spectra, 0.0);
            var centroidedSpectra = SpectralCentroiding.CentroidByLocalMaximumMethod(spectra);
            if (centroidedSpectra != null && centroidedSpectra.Count != 0)
                return centroidedSpectra;
            else
                return spectra;
        }

        public static List<SpectrumPeak> GetCentroidMassSpectra(IReadOnlyList<RawSpectrum> spectrumList, MSDataType dataType,
            int msScanPoint, float amplitudeThresh, float mzBegin, float mzEnd) {
            if (msScanPoint < 0) return new List<SpectrumPeak>();

            return GetCentroidMassSpectra(spectrumList[msScanPoint], dataType, amplitudeThresh, mzBegin, mzEnd);
        }

        public static List<SpectrumPeak> GetCentroidMassSpectra(RawSpectrum spectrum, MSDataType dataType,
            float amplitudeThresh, float mzBegin, float mzEnd) {
            if (spectrum == null) return new List<SpectrumPeak>();

            var spectra = new List<SpectrumPeak>();
            var massSpectra = spectrum.Spectrum;

            for (int i = 0; i < massSpectra.Length; i++) {
                if (massSpectra[i].Mz < mzBegin) continue;
                if (massSpectra[i].Mz > mzEnd) continue;
                spectra.Add(new SpectrumPeak() { Mass = massSpectra[i].Mz, Intensity = massSpectra[i].Intensity });
            }

            if (dataType == MSDataType.Centroid) return spectra.Where(n => n.Intensity > amplitudeThresh).ToList();

            if (spectra.Count == 0) return new List<SpectrumPeak>();

            //var centroidedSpectra = SpectralCentroiding.Centroid(spectra, amplitudeThresh);
            var centroidedSpectra = SpectralCentroiding.CentroidByLocalMaximumMethod(spectra, absThreshold: amplitudeThresh);

            if (centroidedSpectra != null && centroidedSpectra.Count != 0)
                return centroidedSpectra;
            else
                return spectra;
        }

        public static List<SpectrumPeak> ConvertToSpectrumPeaks(RawPeakElement[] peakElements) {
            var peaks = new List<SpectrumPeak>();
            foreach (var peak in peakElements) {
                peaks.Add(new SpectrumPeak(peak.Mz, peak.Intensity));
            }
            return peaks;
        }

        public static RawPeakElement[] AccumulateMS1Spectrum(IReadOnlyList<RawSpectrum> spectra, double rtBegin, double rtEnd, int bin = 5) {
            var factor = Math.Pow(10, 5);
            var dict = new Dictionary<long, double>();
            var counter = 0;
            foreach (var spec in spectra.Where(n => n.MsLevel == 1)) {
                if (spec.ScanStartTime < rtBegin) continue;
                if (spec.ScanStartTime > rtEnd) break;
                counter++;
                foreach (var peak in spec.Spectrum) {
                    var mz = peak.Mz;
                    var intensity = peak.Intensity;
                    var mzlong = (long)(mz * factor);

                    if (dict.ContainsKey(mzlong)) {
                        dict[mzlong] += intensity;
                    }
                    else {
                        dict[mzlong] = intensity;
                    }
                }
            }
            var revFact = Math.Pow(0.1, 5);
            var elements = new List<RawPeakElement>();
            foreach (var pair in dict) {
                var mz = (double)pair.Key * revFact;
                var intensity = Math.Round(pair.Value / (double)counter, 0);
                elements.Add(new RawPeakElement() { Mz = mz, Intensity = intensity });
            }
            return elements.OrderBy(n => n.Mz).ToArray();
        }

        public static RawPeakElement[] AccumulateMS1Spectrum(IReadOnlyList<RawSpectrum> spectra, int bin = 5) {
            return AccumulateMS1Spectrum(spectra, double.MinValue, double.MaxValue, bin);
        }

        public static List<SpectrumPeak> GetAccumulatedMs2Spectra(IDataProvider provider,
           ChromatogramPeakFeature driftSpot, ChromatogramPeakFeature peakSpot, ParameterBase param) {
            var massSpectrum = CalcAccumulatedMs2Spectra(provider, peakSpot, driftSpot, param.CentroidMs1Tolerance);
            if (param.MS2DataType == MSDataType.Profile && massSpectrum.Count > 0) {
                //return SpectralCentroiding.Centroid(massSpectrum);
                return SpectralCentroiding.CentroidByLocalMaximumMethod(massSpectrum);
            }
            else {
                return massSpectrum;
            }
        }

        public static List<SpectrumPeak> CalcAccumulatedMs2Spectra(IDataProvider provider,
            ChromatogramPeakFeature rtChromFeature, ChromatogramPeakFeature dtChromFeature, double mzTol) {
            var rt = rtChromFeature.PeakFeature.ChromXsTop.Value;
            var rtLeft = rtChromFeature.PeakFeature.ChromXsLeft.Value;
            var rtRight = rtChromFeature.PeakFeature.ChromXsRight.Value;

            var rtRange = 1f;

            if (rtRight - rt > rtRange) {
                //Console.WriteLine("Peak: " + pSpot.PeakID + " has large peak width (left: " + rtLeft + ", top: " + rt + ", right: " + rtRight + ").");
                rtRight = rt + rtRange;
            }
            if (rt - rtLeft > rtRange) {
                //Console.WriteLine("Peak: " + rtChromFeature.PeakID + " has large peak width (left: " + rtLeft + ", top: " + rt + ", right: " + rtRight + ").");
                rtLeft = rt - rtRange;
            }

            var mz = rtChromFeature.PeakFeature.Mass;
            var scanID = dtChromFeature.MS1RawSpectrumIdTop;
            var dataPointDriftBin = (int)(dtChromFeature.PeakFeature.ChromXsTop.Value * 1000);

            var spectrumBin = new Dictionary<int, double[]>();
            //accumulating peaks from peak top to peak left
            for (int i = scanID; i >= 0; i--) {
                var spectrum = provider.LoadMsSpectrumFromIndex(i);
                if (spectrum.MsLevel == 1) continue;

                var driftTime = spectrum.DriftTime;
                var driftBin = (int)(driftTime * 1000);
                if (driftBin != dataPointDriftBin) continue;

                var retention = spectrum.ScanStartTime;
                if (retention < rtLeft) break;

                var massSpectra = spectrum.Spectrum;
                foreach (var s in massSpectra) {
                    var massBin = (int)(s.Mz * 1000);
                    if (!spectrumBin.TryGetValue(massBin, out var binnedSpectrum)) {
                        spectrumBin[massBin] = new double[3] { s.Mz, s.Intensity, s.Intensity };
                    }
                    else {
                        binnedSpectrum[1] += s.Intensity;
                        if (binnedSpectrum[2] < s.Intensity) {
                            binnedSpectrum[0] = s.Mz;
                            binnedSpectrum[2] = s.Intensity;
                        }
                    }
                }
            }

            var count = provider.Count();
            for (int i = scanID + 1; i < count; i++) {
                var spectrum = provider.LoadMsSpectrumFromIndex(i);
                if (spectrum.MsLevel == 1) continue;

                var driftTime = spectrum.DriftTime;
                var driftBin = (int)(driftTime * 1000);
                if (driftBin != dataPointDriftBin) continue;

                var retention = spectrum.ScanStartTime;
                if (retention > rtRight) break;

                var massSpectra = spectrum.Spectrum;
                foreach (var s in massSpectra) {
                    var massBin = (int)(s.Mz * 1000);
                    if (!spectrumBin.TryGetValue(massBin, out var binnedSpectrum)) {
                        // [accurate mass, intensity, max intensity]
                        spectrumBin[massBin] = new double[3] { s.Mz, s.Intensity, s.Intensity };
                    }
                    else {
                        binnedSpectrum[1] += s.Intensity;
                        if (binnedSpectrum[2] < s.Intensity) {
                            binnedSpectrum[0] = s.Mz;
                            binnedSpectrum[2] = s.Intensity;
                        }
                    }
                }
            }

            var peaklist = new List<SpectrumPeak>();
            foreach (var value in spectrumBin.Values) {
                peaklist.Add(new SpectrumPeak() { Mass = value[0], Intensity = value[1] });
            }
            peaklist = peaklist.OrderBy(n => n.Mass).ToList();
            return peaklist;
        }

        public static MSScanProperty GetNormalizedMSScanProperty(IMSScanProperty scanProp, MsRefSearchParameterBase specMatchParam) {
            var prop = new MSScanProperty() {
                ChromXs = scanProp.ChromXs, IonMode = scanProp.IonMode, PrecursorMz = scanProp.PrecursorMz,
                Spectrum = GetNormalizedMs2Spectra(scanProp.Spectrum, specMatchParam.AbsoluteAmpCutoff, specMatchParam.RelativeAmpCutoff), ScanID = scanProp.ScanID
            };
            return prop;
        }

        public static MSScanProperty GetNormalizedMSScanProperty(ChromatogramPeakFeature chromPeak, MSDecResult result, ParameterBase param) {
            var specMatchParam = param.MspSearchParam;
            var prop = new MSScanProperty() {
                ChromXs = chromPeak.ChromXs, IonMode = chromPeak.IonMode, PrecursorMz = chromPeak.PrecursorMz,
                Spectrum = GetNormalizedMs2Spectra(result.Spectrum, specMatchParam.AbsoluteAmpCutoff, specMatchParam.RelativeAmpCutoff), ScanID = chromPeak.ScanID
            };
            return prop;
        }

        public static List<SpectrumPeak> GetNormalizedMs2Spectra(List<SpectrumPeak> spectrum, double abscutoff, double relcutoff) {
            if (spectrum.IsEmptyOrNull()) return null;
            var massSpec = new List<SpectrumPeak>();
            var maxIntensity = spectrum.Max(n => n.Intensity);
            foreach (var peak in spectrum) {
                if (peak.Intensity > maxIntensity * relcutoff && peak.Intensity > abscutoff) {
                    massSpec.Add(new SpectrumPeak() { Mass = peak.Mass, Intensity = peak.Intensity / maxIntensity * 100.0, Resolution = peak.Intensity });
                }
            }
            return massSpec;
        }

        public static List<SpectrumPeak> GetAndromedaMS2Spectrum(List<SpectrumPeak> spectrum, ParameterBase param, IupacDatabase iupac, int precursorCharge) {
            if (spectrum.IsEmptyOrNull()) return new List<SpectrumPeak>();
            var peaks = ConvertToDeisotopeAndSingleChargeStateMS2Spectrum(spectrum, param, iupac, precursorCharge);
            if (peaks.IsEmptyOrNull()) return spectrum;
            return SpectrumHandler.GetBinnedSpectrum(peaks, param.AndromedaDelta, param.AndromedaMaxPeaks);
        }

        /// <summary>
        /// Give centroid spectrum
        /// </summary>
        /// <param name="spectrum"></param>
        /// <param name="abscutoff"></param>
        /// <param name="relcutoff"></param>
        /// <returns></returns>
        public static List<SpectrumPeak> ConvertToDeisotopeAndSingleChargeStateMS2Spectrum(List<SpectrumPeak> spectrum, ParameterBase param, IupacDatabase iupac, int precursorCharge) {
            if (spectrum.IsEmptyOrNull()) return new List<SpectrumPeak>();
            IsotopeEstimator.EstimateIsotopes(spectrum, param, iupac, param.CentroidMs2Tolerance, precursorCharge);
            var peaks = new List<SpectrumPeak>();

            // De isotoping
            foreach (var peak in spectrum.OrderBy(n => n.IsotopeParentPeakID).ThenBy(n => n.IsotopeWeightNumber)) {
                if (peak.IsotopeWeightNumber == 0) {
                    peaks.Add(peak);
                }
                else {
                    peaks[peaks.Count - 1].Intensity += peak.Intensity;
                }
            }

            // collapse charge state
            foreach (var peak in peaks) {
                if (peak.Charge >= 2) {
                    peak.Mass = peak.Mass * (double)peak.Charge;
                }
            }

            return peaks.OrderBy(n => n.PeakID).ToList();
        }

      
        

        // annotation

        public static void SetPeptideMsProperty(ChromatogramPeakFeature feature, PeptideMsReference reference, MsScanMatchResult result) {
            if (reference == null) return;
            SetPeptidePropertyCore(feature, reference);
            feature.Name = result.Name;

            var chargeNum = feature.PeakCharacter.Charge;
            var chargeString = chargeNum == 1 ? string.Empty : chargeNum.ToString();
            var adductString = "[M+" + chargeString + "H]" + chargeString + "+";
            var type = AdductIon.GetAdductIon(adductString);

            feature.SetAdductType(type);
        }

        private static void SetPeptidePropertyCore(IMoleculeProperty property, PeptideMsReference reference) {
            property.Formula = reference.Peptide.Formula;
            property.Ontology = "Peptide";
            property.SMILES = reference.Peptide.Position.ToString();
            property.InChIKey = reference.Peptide.DatabaseOrigin;
        }

        public static void SetPeptideMsPropertyAsSuggested(ChromatogramPeakFeature feature, PeptideMsReference reference, MsScanMatchResult result) {
            if (reference == null) return;
            SetPeptidePropertyCore(feature, reference);

            var chargeNum = feature.PeakCharacter.Charge;
            var chargeString = chargeNum == 1 ? string.Empty : chargeNum.ToString();
            var adductString = "[M+" + chargeString + "H]" + chargeString + "+";
            var type = AdductIon.GetAdductIon(adductString);

            feature.SetAdductType(type);
            feature.Name = AnnotationName.AsWithoutMs2(result.Name);
        }

        public static void SetMoleculeMsProperty(ChromatogramPeakFeature feature, MoleculeMsReference reference, MsScanMatchResult result, bool isTextDB = false) {
            SetMoleculePropertyCore(feature, reference);
            feature.Name = result.Name;
            feature.SetAdductType(reference.AdductType);
            if (isTextDB) return;
            //if (!result.IsSpectrumMatch) {
            //    feature.Name = "w/o MS2: " + result.Name;
            //}
        }

        public static void SetTextDBMoleculeMsProperty(ChromatogramPeakFeature feature, MoleculeMsReference reference, MsScanMatchResult result) {
            SetMoleculeMsProperty(feature, reference, result, true);
        }

        public static void SetMoleculeMsPropertyAsSuggested(ChromatogramPeakFeature feature, MoleculeMsReference reference, MsScanMatchResult result) {
            SetMoleculePropertyCore(feature, reference);
            feature.SetAdductType(reference.AdductType);
            if (feature.MS2RawSpectrumID < 0) {
                feature.Name = AnnotationName.AsNoMs2(result.Name);
            }
            else {
                feature.Name = AnnotationName.AsLowScore(result.Name);
            }
        }

        public static void SetMoleculeMsPropertyAsConfidence(IMoleculeProperty feature, MoleculeMsReference reference) {
            SetMoleculePropertyCore(feature, reference);
            if (feature is IIonProperty ionProperty) {
                ionProperty.SetAdductType(reference.AdductType);
            }

            if (!reference.CompoundClass.IsEmptyOrNull()) { // meaning lipidomics
                feature.Name = MsScanMatching.GetLipidNameFromReference(reference);
            }
            else {
                feature.Name = reference.Name;
            }
        }

        public static void SetMoleculeMsPropertyAsUnsettled(IMoleculeProperty feature, MoleculeMsReference reference) {
            SetMoleculePropertyCore(feature, reference);
            if (feature is IIonProperty ionProperty) {
                ionProperty.SetAdductType(reference.AdductType);
            }
            feature.Name = $"Unsettled: {reference.Name}";
        }

        private static void SetMoleculePropertyCore(IMoleculeProperty property, MoleculeMsReference reference) {
            property.Formula = reference.Formula;
            property.Ontology = (!string.IsNullOrEmpty(reference.Ontology) ? reference.Ontology : reference.CompoundClass) ?? string.Empty;
            property.SMILES = reference.SMILES;
            property.InChIKey = reference.InChIKey;
        }

        public static void ClearMoleculePropertyInfomation(IMoleculeProperty property) {
            property.Name = string.Empty;
            property.Formula = new Formula();
            property.Ontology = string.Empty;
            property.SMILES = string.Empty;
            property.InChIKey = string.Empty;
        }

        /// <summary>
        /// The "Annotation tag (VS1.0)" of a match result: MS-DIAL's compound identification
        /// confidence code, written as the reliability of mzTab-M (MS:1003032) and in every text export.
        /// </summary>
        /// <remarks>
        /// The first digit is what supports the match besides m/z, the second what the spectrum
        /// established:
        ///
        /// <code>
        /// 1x0  RT + CCS + MS/MS (ion mobility)      500  RT + CCS + m/z (ion mobility)
        /// 2x0  CCS + MS/MS (ion mobility)           510  CCS + m/z (ion mobility)
        /// 3x0  RT (or RI) + MS/MS                   520  RT + m/z
        /// 340  RT/RI + EI-MS (GC-MS)                530  m/z
        /// 4x0  MS/MS                                999  unknown
        /// 440  EI-MS (GC-MS)
        /// 450  MS/MS matched to an in-silico (predicted) reference spectrum
        ///
        /// x = 0 lipid acyl position resolved, 1 acyl chains resolved, 2 lipid class resolved,
        ///     3 MS/MS matched to an acquired reference spectrum
        /// </code>
        ///
        /// 450 is the author's decision of 2026-10-28 (D-C). A match against a spectrum that was
        /// predicted from a structure is still an MS/MS match, so it stays in the 4xx series, but it
        /// is not the same claim as a match against an acquired reference spectrum, which 430 makes;
        /// 440 was already taken by EI-MS. The test is the evidence record the annotator wrote --
        /// <see cref="AnnotationEvidenceSource.BySpectrumPredictionTool"/>, which ForDatabaseMatch
        /// records for a library declared <see cref="DataBaseSource.PredictedMsp"/> -- applied
        /// wherever a spectrum match is reported, so under exactly the conditions 430 is given.
        ///
        /// The author settled its boundaries on the same day:
        ///
        /// - Lipid levels do not apply. An in-silico hit on a lipid is 450 even when the lipid flags
        ///   are set, and never falls into 400-420. Those codes belong to rule-based lipid annotation
        ///   (the LBM's diagnostic-ion rules, recorded RuleBased), which is a different kind of
        ///   evidence from matching a predicted MS/MS spectrum, and the two are kept apart. So the
        ///   in-silico test comes before the lipid levels, and a RuleBased result never reaches it.
        /// - RT or CCS support does not change it. An in-silico match with RT, CCS or both is 450,
        ///   not 330/230/130, which would claim an acquired reference spectrum. Codes such as
        ///   350/250/150 for those combinations are a possible future extension, not defined now.
        /// - Peptides are out of scope and keep 430, although LcmsFastaAnnotator records their b/y
        ///   ladder as predicted too; see <see cref="IsInSilicoMsmsMatch"/>.
        /// - GC-MS is out of scope: an in-silico EI match keeps 440/340.
        /// </remarks>
        public static int GetAnnotationCode(MsScanMatchResult result, MachineCategory category) {
            var code = 999; // unknown
            if (result == null) return code;
            if (category == MachineCategory.GCMS) {
                if (result.IsSpectrumMatch) code = 440; //440: EI-MS matched
                if (result.IsRiMatch || result.IsRtMatch) code = 340; //340: RT/RI+EI-MS matched
                return code;
            }
            else if (category == MachineCategory.LCIMMS || category == MachineCategory.IMMS) {
                if (result.IsPrecursorMzMatch) code = 530; // 530: m/z matched
                if (result.IsSpectrumMatch) code = 430; // 430: m/z+MS/MS matched
                if (code == 430 && IsInSilicoMsmsMatch(result)) {
                    return 450; // 450: MS/MS matched to an in-silico (predicted) reference spectrum, whatever the lipid level, RT or CCS
                }
                if (code == 430) {
                    if (result.IsLipidPositionMatch) {
                        code = 400; // 400: MS/MS matched, lipid acyl position resolved
                    }
                    else if (result.IsLipidChainsMatch) {
                        code = 410; //410: MS/MS matched, lipid acyl chain resolved
                    }
                    else if (result.IsLipidClassMatch) {
                        code = 420; //420: MS/MS matched, lipid class resolved
                    }
                }

                if (result.IsRtMatch && result.IsCcsMatch) {
                    if (result.IsSpectrumMatch) {
                        switch (code) {
                            case 400: return 100;
                            case 410: return 110;
                            case 420: return 120;
                            case 430: return 130;
                        }
                    }
                    else if (result.IsPrecursorMzMatch) {
                        return 500;
                    }
                }
                else if (result.IsRtMatch) {
                    if (result.IsSpectrumMatch) {
                        switch (code) {
                            case 400: return 300;
                            case 410: return 310;
                            case 420: return 320;
                            case 430: return 330;
                        }
                    }
                    else if (result.IsPrecursorMzMatch) {
                        return 520;
                    }
                }
                else if (result.IsCcsMatch) {
                    if (result.IsSpectrumMatch) {
                        switch (code) {
                            case 400: return 200;
                            case 410: return 210;
                            case 420: return 220;
                            case 430: return 230;
                        }
                    }
                    else if (result.IsPrecursorMzMatch) {
                        return 510;
                    }
                }

                return code;
            }
            else {
                if (result.IsPrecursorMzMatch) code = 530; // 530: m/z matched
                if (result.IsSpectrumMatch) code = 430; // 430: m/z+MS/MS matched
                if (code == 430 && IsInSilicoMsmsMatch(result)) {
                    return 450; // 450: MS/MS matched to an in-silico (predicted) reference spectrum, whatever the lipid level, RT or CCS
                }
                if (code == 430) {
                    if (result.IsLipidPositionMatch) {
                        code = 400; // 400: MS/MS matched, lipid acyl position resolved
                    }
                    else if (result.IsLipidChainsMatch) {
                        code = 410; //410: MS/MS matched, lipid acyl chain resolved
                    }
                    else if (result.IsLipidClassMatch) {
                        code = 420; //420: MS/MS matched, lipid class resolved
                    }
                }

                if (result.IsRtMatch || result.IsRiMatch) {
                    if (result.IsSpectrumMatch) {
                        switch (code) {
                            case 400: return 300;
                            case 410: return 310;
                            case 420: return 320;
                            case 430: return 330;
                        }
                    }
                    else if (result.IsPrecursorMzMatch) {
                        return 520;
                    }
                }

                return code;
            }
        }

        public static int GetAnnotationCode(MsScanMatchResult result, ParameterBase param) {
            return GetAnnotationCode(result, param.MachineCategory);
        }

        /// <summary>
        /// Whether a spectrum match was made against a reference spectrum predicted in silico from a
        /// structure, as opposed to an acquired one.
        /// </summary>
        /// <remarks>
        /// The peptide carve-out is explicit: a FASTA result is excluded although LcmsFastaAnnotator
        /// records its b/y ladder as BySpectrumPredictionTool, because peptides are outside the
        /// author's decision on 450 and keep 430.
        ///
        /// Public because the QA matrix splits its "Reference matched" cells by the same test (see
        /// <see cref="IsQaReferenceMatched"/>), so that a cell it calls "In-silico matched" is one
        /// whose annotation the exports code 450. A null result is no match.
        /// </remarks>
        public static bool IsInSilicoMsmsMatch(MsScanMatchResult? result) {
            return result != null
                && result.EvidenceSource == AnnotationEvidenceSource.BySpectrumPredictionTool
                && (result.Source & SourceType.FastaDB) == 0;
        }

        /// <summary>The QA matrix column of the cells whose accepted annotation is an in-silico match.</summary>
        public const string QaInSilicoMatchedColumn = "In-silico matched";

        /// <summary>
        /// Whether the QA matrix (*.qa.tsv) marks one file's peak of an alignment spot "Reference
        /// matched": its name reads as an accepted annotation, and that annotation -- the peak's own
        /// representative match result -- is not an in-silico match.
        /// </summary>
        /// <remarks>
        /// The author's decision of 2026-10-28: an MS/MS match against a spectrum predicted in silico
        /// is never an identification, so the QA's reference-match count must not count it. Such a
        /// cell is "In-silico matched" instead (<see cref="IsQaInSilicoMatched"/>); the two are
        /// disjoint, and together they are the cells a Console before this change marked "Reference
        /// matched". Acquired-spectrum and LBM rule-based matches are unchanged.
        ///
        /// The test is the cell's own peak, as the column always was: the matrix is per injection, and
        /// a spot's representative is the annotation of one of its peaks. Among the peaks with a
        /// product-ion spectrum, <see cref="DataObjConverter.CompareRepresentativePrecedence"/> ranks an
        /// accepted acquired or rule-based match above an in-silico one, so a spot an in-silico match
        /// represents has no such peak; a cell of it that stays "Reference matched" is one whose own
        /// peak, with no product-ion spectrum, carries another kind of accepted match.
        /// </remarks>
        public static bool IsQaReferenceMatched(AlignmentChromPeakFeature peak) {
            return IsReferenceMatchedName(peak.Name) && !IsInSilicoMsmsMatch(peak.MatchResults?.Representative);
        }

        /// <summary>
        /// Whether the QA matrix marks one file's peak of an alignment spot "In-silico matched": its
        /// name reads as an accepted annotation, and that annotation is an in-silico match
        /// (<see cref="IsInSilicoMsmsMatch"/>). Never true where <see cref="IsQaReferenceMatched"/> is.
        /// </summary>
        public static bool IsQaInSilicoMatched(AlignmentChromPeakFeature peak) {
            return IsReferenceMatchedName(peak.Name) && IsInSilicoMsmsMatch(peak.MatchResults?.Representative);
        }

        // Alignment result
        public static double GetInterpolatedValueForMissingValue(List<AlignmentChromPeakFeature> features,
            bool replaceZeroToHalf, string exportType) {
            if (exportType == "Height" || exportType == "Area" || exportType == "Normalized height" || exportType == "Normalized area") {
                if (replaceZeroToHalf) {
                    var nonZeroMin = double.MaxValue;
                    foreach (var peak in features) {
                        var variable = GetSpotValue(peak, exportType);
                        if (variable > 0 && nonZeroMin > variable)
                            nonZeroMin = variable;
                    }

                    if (nonZeroMin == double.MaxValue)
                        nonZeroMin = 1;
                    return nonZeroMin;
                }
                else {
                    return -1;
                }
            }
            else {
                return -1;
            }
        }

        /// <summary>
        /// The peak ID written to the "ID" matrix: the file's own peak, or the cell's negative ID when the cell is not
        /// detected. A GC-MS peak joined to the spot but re-extracted without signal at the spot's quant mass keeps its
        /// MasterPeakID (the link to the file's peak) and has PeakID -2; it is exported as -2, like a gap-filled cell,
        /// so the matrix agrees with the fill percentage. Every other cell exports its MasterPeakID as before.
        /// </summary>
        public static int ExportedPeakId(AlignmentChromPeakFeature spotProperty) {
            return spotProperty.PeakID < 0 ? spotProperty.PeakID : spotProperty.MasterPeakID;
        }

        public static string GetSpotValueAsString(AlignmentChromPeakFeature spotProperty, string exportType) {
            switch (exportType) {
                case "Height": return Math.Round(spotProperty.PeakHeightTop, 0).ToString();
                case "Normalized height": return spotProperty.NormalizedPeakHeight.ToString();
                case "Normalized area": return spotProperty.NormalizedPeakAreaAboveZero.ToString();
                case "Area": return Math.Round(spotProperty.PeakAreaAboveZero, 0).ToString();
                case "ID": return ExportedPeakId(spotProperty).ToString();
                case "RT": return Math.Round(spotProperty.ChromXsTop.RT.Value, 3).ToString();
                case "RI": return Math.Round(spotProperty.ChromXsTop.RI.Value, 2).ToString();
                case "Mobility": return Math.Round(spotProperty.ChromXsTop.Drift.Value, 5).ToString();
                case "CCS": return Math.Round(spotProperty.CollisionCrossSection, 3).ToString();
                case "MZ": return Math.Round(spotProperty.Mass, 5).ToString();
                case "SN": return Math.Round(spotProperty.PeakShape.SignalToNoise, 1).ToString();
                case "MSMS": return spotProperty.MS2RawSpectrumID >= 0 ? "TRUE" : "FALSE";
                case "Reference matched": return IsQaReferenceMatched(spotProperty) ? "TRUE" : "FALSE";
                case QaInSilicoMatchedColumn: return IsQaInSilicoMatched(spotProperty) ? "TRUE" : "FALSE";
                default: return string.Empty;
            }
        }

        public static double GetSpotValue(AlignmentChromPeakFeature spotProperty, string exportType) {
            switch (exportType) {
                case "Height": return spotProperty.PeakHeightTop;
                case "Normalized height": return spotProperty.NormalizedPeakHeight;
                case "Normalized area": return spotProperty.NormalizedPeakAreaAboveZero;
                case "Area": return spotProperty.PeakAreaAboveZero;
                case "ID": return ExportedPeakId(spotProperty);
                case "RT": return spotProperty.ChromXsTop.RT.Value;
                case "RI": return spotProperty.ChromXsTop.RI.Value;
                case "Mobility": return spotProperty.ChromXsTop.Drift.Value;
                case "CCS": return spotProperty.CollisionCrossSection;
                case "MZ": return spotProperty.Mass;
                case "SN": return spotProperty.PeakShape.SignalToNoise;
                case "MSMS": return spotProperty.MS2RawSpectrumID;
                case "Reference matched": return IsQaReferenceMatched(spotProperty) ? 1d : 0d;
                case QaInSilicoMatchedColumn: return IsQaInSilicoMatched(spotProperty) ? 1d : 0d;
                default: return -1;
            }
        }

        public static bool IsReferenceMatchedName(string name) {
            return AnnotationName.IsReferenceMatched(name);
        }

        public static List<ChromatogramPeakFeature> GetChromPeakFeatureObjectsIntegratingRtAndDriftData(List<ChromatogramPeakFeature> features) {
            var objects = new List<ChromatogramPeakFeature>();
            foreach (var spot in features) {
                objects.Add(spot);
                foreach (var dSpot in spot.DriftChromFeatures.OrEmptyIfNull()) {
                    objects.Add(dSpot);
                }
            }
            return objects;
        }

        public static List<AlignmentSpotProperty> GetAlignmentSpotPropertiesIntegratingRtAndDriftData(IReadOnlyList<AlignmentSpotProperty> features) {
            var objects = new List<AlignmentSpotProperty>();
            foreach (var spot in features) {
                objects.Add(spot);
                foreach (var dSpot in spot.AlignmentDriftSpotFeatures.OrEmptyIfNull()) {
                    objects.Add(dSpot);
                }
            }
            return objects;
        }

        public static List<AlignmentSpotProperty> GetGlobalAlignmentSpotProperties4Statistics(IReadOnlyList<AlignmentSpotProperty> features) {
            var objects = new List<AlignmentSpotProperty>();
            foreach (var spot in features) {
                if (spot.IsMultiLayeredData()) {
                    foreach (var dSpot in spot.AlignmentDriftSpotFeatures.OrEmptyIfNull()) {
                        objects.Add(dSpot);
                    }
                }
                else {
                    objects.Add(spot);
                }

            }
            return objects;
        }
    }
}
