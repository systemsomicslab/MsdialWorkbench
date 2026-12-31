using CompMs.Common.Algorithm.IsotopeCalc;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Property;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.Common.FormulaGenerator.Function;
using CompMs.Common.Utility;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm
{

    public class IsotopeTemp {
        public int WeightNumber { get; set; }
        public double Mz { get; set; }
        public double MzClBr { get; set; }
        public double Intensity { get; set; }
        public int PeakID { get; set; }
    }

    public sealed class IsotopeEstimator
    {
        /// <summary>
        /// This method tries to decide if the detected peak is the isotopic ion or not.
        /// The peaks less than the abundance of the mono isotopic ion will be assigned to the isotopic ions within the same data point.
        /// </summary>
        /// <param name="peakAreaBeanCollection"></param>
        /// <param name="analysisParametersBean"></param>
        public static void Process(
            IReadOnlyList<ChromatogramPeakFeature> peakFeatures,
            ParameterBase param, 
            IupacDatabase iupac, bool isDriftAxis = false)
        {
            var peaks = peakFeatures.OrderBy(n => n.PrecursorMz).ToList();

            //var spectrumMargin = 2;
            var xMargin = isDriftAxis ? 0.01F : 0.25F;
            var isotopeMax = 8.1;
            foreach (var peak in peaks) {
                var peakCharacter = peak.PeakCharacter;
                //if (peak.MasterPeakID == 10999) {
                //    Console.WriteLine();
                //}
                //if (peak.PeakID == 10999) {
                //    Console.WriteLine();
                //} 
                if (peakCharacter.IsotopeWeightNumber >= 0) continue;

                // var focusedScan = peak.ScanNumberAtPeakTop;
                var focusedMass = peak.PrecursorMz;
                var focusedXValue = isDriftAxis ? peak.PeakFeature.ChromXsTop.Drift.Value : peak.PeakFeature.ChromXsTop.RT.Value;

                var startScanIndex = SearchCollection.LowerBound(peaks, focusedMass - param.CentroidMs1Tolerance, (a, b) => a.PeakFeature.Mass.CompareTo(b));
                //DataAccess.GetScanStartIndexByMz((float)focusedMass - param.CentroidMs1Tolerance, peakFeatures);
                var isotopeCandidates = new List<ChromatogramPeakFeature>() { peak };

                for (int j = startScanIndex; j < peaks.Count; j++) {

                    var xValue = isDriftAxis ? peaks[j].PeakFeature.ChromXsTop.Drift.Value : peaks[j].PeakFeature.ChromXsTop.RT.Value;
                    if (peaks[j].PrecursorMz <= focusedMass) continue;
                    if (peaks[j].PrecursorMz > focusedMass + isotopeMax) break;
                    if (peaks[j].PeakID == peak.PeakID) continue;
                    if (xValue < focusedXValue - xMargin) continue;
                    if (xValue > focusedXValue + xMargin) continue;
                    if (peaks[j].PeakCharacter.IsotopeWeightNumber >= 0) continue;
                   
                    isotopeCandidates.Add(peaks[j]);
                }
                EstimateIsotopes(isotopeCandidates, param, iupac, isDriftAxis);
            }
        }
     
        public static void EstimateIsotopes(
            List<ChromatogramPeakFeature> peakFeatures,
            ParameterBase param,
            IupacDatabase iupac, bool isDriftAxis = false) {
            var c13_c12Diff = MassDiffDictionary.C13_C12;  //1.003355F;
            var br81_br79 = MassDiffDictionary.Br81_Br79; //1.9979535; also to be used for S34_S32 (1.9957959), Cl37_Cl35 (1.99704991)
            var tolerance = param.CentroidMs1Tolerance;
            var monoIsoPeak = peakFeatures[0];
            var ppm = MolecularFormulaUtility.PpmCalculator(200.0, 200.0 + param.CentroidMs1Tolerance); //based on m/z 200
            var accuracy = MolecularFormulaUtility.ConvertPpmToMassAccuracy(monoIsoPeak.PrecursorMz, ppm);
            var xMargin = isDriftAxis ? 0.005F : 0.06F;

            tolerance = (float)accuracy;
            if (tolerance < param.CentroidMs1Tolerance) tolerance = param.CentroidMs1Tolerance;
            var isFinished = false;

            monoIsoPeak.PeakCharacter.IsotopeWeightNumber = 0;
            //monoIsoPeak.PeakCharacter.IsotopeParentPeakID = monoIsoPeak.PeakID;
            monoIsoPeak.PeakCharacter.IsotopeParentPeakID = monoIsoPeak.PeakID;

            //if (Math.Abs(monoIsoPeak.AccurateMass - 762.5087) < 0.001) {
            //    Console.WriteLine();
            //}
            var xMonoisotope = isDriftAxis ? monoIsoPeak.PeakFeature.ChromXsTop.Drift.Value : monoIsoPeak.PeakFeature.ChromXsTop.RT.Value;
            var xFocused = isDriftAxis ? monoIsoPeak.PeakFeature.ChromXsTop.Drift.Value : monoIsoPeak.PeakFeature.ChromXsTop.RT.Value;
            //charge number check at M + 1
            var predChargeNumber = 1;
            for (int j = 1; j < peakFeatures.Count; j++) {
                var isotopePeak = peakFeatures[j];
                if (isotopePeak.PrecursorMz > monoIsoPeak.PrecursorMz + c13_c12Diff + tolerance) break;
                var isotopeXValue = isDriftAxis ? isotopePeak.PeakFeature.ChromXsTop.Drift.Value : isotopePeak.PeakFeature.ChromXsTop.RT.Value;

                for (int k = param.MaxChargeNumber; k >= 1; k--) {
                    var predIsotopeMass = (double)monoIsoPeak.PrecursorMz + (double)c13_c12Diff / (double)k;
                    var diff = Math.Abs(predIsotopeMass - isotopePeak.PrecursorMz);
                    var diffX = Math.Abs(xMonoisotope - isotopeXValue);
                    if (diff < tolerance && diffX < xMargin) {
                        predChargeNumber = k;
                        if (k <= 3) {
                            break;
                        } else if (k == 4 || k == 5) {
                            var predNextIsotopeMass = (double)monoIsoPeak.PrecursorMz + (double)c13_c12Diff / (double)(k - 1);
                            var nextDiff = Math.Abs(predNextIsotopeMass - isotopePeak.PrecursorMz);
                            if (diff > nextDiff) predChargeNumber = k - 1;
                            break;
                        } else if (k >= 6) {
                            var predNextIsotopeMass = (double)monoIsoPeak.PrecursorMz + (double)c13_c12Diff / (double)(k - 1);
                            var nextDiff = Math.Abs(predNextIsotopeMass - isotopePeak.PrecursorMz);
                            if (diff > nextDiff) {
                                predChargeNumber = k - 1;
                                diff = nextDiff;

                                predNextIsotopeMass = (double)monoIsoPeak.PrecursorMz + (double)c13_c12Diff / (double)(k - 2);
                                nextDiff = Math.Abs(predNextIsotopeMass - isotopePeak.PrecursorMz);

                                if (diff > nextDiff) {
                                    predChargeNumber = k - 2;
                                    diff = nextDiff;
                                }
                            }
                            break;
                        }
                    }
                }
                if (predChargeNumber != 1) break;
            }

            monoIsoPeak.PeakCharacter.Charge = predChargeNumber;

            var maxTraceNumber =15;
            var isotopeTemps = new IsotopeTemp[maxTraceNumber + 1];
            isotopeTemps[0] = new IsotopeTemp() {
                WeightNumber = 0, Mz = monoIsoPeak.PrecursorMz,
                MzClBr = monoIsoPeak.PrecursorMz,
                Intensity = monoIsoPeak.PeakFeature.PeakHeightTop, PeakID = monoIsoPeak.PeakID
            };
            //isotopeTemps[0] = new IsotopeTemp() {
            //    WeightNumber = 0, Mz = monoIsoPeak.PrecursorMz,
            //    MzClBr = monoIsoPeak.PrecursorMz,
            //    Intensity = monoIsoPeak.PeakHeightTop, PeakID = monoIsoPeak.MasterPeakID
            //};
            for (int i = 1; i < isotopeTemps.Length; i++) {
                isotopeTemps[i] = new IsotopeTemp() {
                    WeightNumber = i, Mz = monoIsoPeak.PrecursorMz + (double)i * c13_c12Diff / (double)predChargeNumber,
                    MzClBr = i % 2 == 0 ? monoIsoPeak.PrecursorMz + (double)i * c13_c12Diff / (double)predChargeNumber : monoIsoPeak.PrecursorMz + (double)i * br81_br79 * 0.5 / (double)predChargeNumber,
                    Intensity = 0, PeakID = -1
                };
            }

            var reminderIndex = 1;
            var mzFocused = (double)monoIsoPeak.PrecursorMz;
            for (int i = 1; i <= maxTraceNumber; i++) {

                //var predIsotopicMass = (double)monoIsoPeak.PrecursorMz + (double)i * c13_c12Diff / (double)predChargeNumber;
                var predIsotopicMass = mzFocused + (double)c13_c12Diff / (double)predChargeNumber;
                var predClBrIsotopicMass = mzFocused + (double)br81_br79 * 0.5 / (double)predChargeNumber;
                for (int j = reminderIndex; j < peakFeatures.Count; j++) {

                    var isotopePeak = peakFeatures[j];
                    var isotopeXValue = isDriftAxis ? isotopePeak.PeakFeature.ChromXsTop.Drift.Value : isotopePeak.PeakFeature.ChromXsTop.RT.Value;
                    var isotopeMz = isotopePeak.PrecursorMz;
                    var diffMz = Math.Abs(predIsotopicMass - isotopeMz);
                    var diffMzClBr = Math.Abs(predClBrIsotopicMass - isotopeMz);
                    var diffXValue = Math.Abs(xFocused - isotopeXValue);

                    if (diffMz < tolerance && diffXValue < xMargin) {

                        if (isotopeTemps[i].PeakID == -1) {
                            isotopeTemps[i] = new IsotopeTemp() {
                                WeightNumber = i, Mz = isotopeMz,
                                Intensity = isotopePeak.PeakFeature.PeakHeightTop, PeakID = j
                            };
                            xFocused = isotopeXValue;
                            mzFocused = isotopeMz;
                        }
                        else {
                            if (Math.Abs(isotopeTemps[i].Mz - predIsotopicMass) > Math.Abs(isotopeMz - predIsotopicMass)) {
                                isotopeTemps[i].Mz = isotopeMz;
                                isotopeTemps[i].Intensity = isotopePeak.PeakFeature.PeakHeightTop;
                                isotopeTemps[i].PeakID = j;

                                xFocused = isotopeXValue;
                                mzFocused = isotopeMz;
                            }
                        }
                    }
                    else if (param.IsBrClConsideredForIsotopes && i % 2 == 0 && diffMzClBr < tolerance && diffXValue < xMargin) {
                        if (isotopeTemps[i].PeakID == -1) {
                            isotopeTemps[i] = new IsotopeTemp() {
                                WeightNumber = i, Mz = isotopeMz, MzClBr = isotopeMz,
                                Intensity = isotopePeak.PeakFeature.PeakHeightTop, PeakID = j
                            };
                            xFocused = isotopeXValue;
                            mzFocused = isotopeMz;
                        }
                        else {
                            if (Math.Abs(isotopeTemps[i].Mz - predIsotopicMass) > Math.Abs(isotopeMz - predIsotopicMass)) {
                                isotopeTemps[i].Mz = isotopeMz;
                                isotopeTemps[i].MzClBr = isotopeMz;
                                isotopeTemps[i].Intensity = isotopePeak.PeakFeature.PeakHeightTop;
                                isotopeTemps[i].PeakID = j;

                                xFocused = isotopeXValue;
                                mzFocused = isotopeMz;
                            }
                        }
                    }
                    else if (isotopePeak.PrecursorMz >= predIsotopicMass + tolerance) {
                        if (j == peakFeatures.Count - 1) break;
                        reminderIndex = j;
                        if (isotopeTemps[i - 1].PeakID == -1 && isotopeTemps[i].PeakID == -1) {
                            isFinished = true;
                        }
                        else if (isotopeTemps[i].PeakID == -1) {
                            mzFocused += (double)c13_c12Diff / (double)predChargeNumber;
                        }
                        break;
                    }
                }
                if (isFinished)
                    break;
            }

            var monoisotopicMass = (double)monoIsoPeak.PrecursorMz * (double)predChargeNumber;
            var simulatedFormulaByAlkane = getSimulatedFormulaByAlkane(monoisotopicMass);

            //from here, simple decreasing will be expected for <= 800 Da
            //simulated profiles by alkane formula will be projected to the real abundances for the peaks of more than 800 Da
            IsotopeProperty simulatedIsotopicPeaks = null;
            var isIsotopeDetected = false;
            if (monoisotopicMass > 800)
                simulatedIsotopicPeaks = IsotopeCalculator.GetNominalIsotopeProperty(simulatedFormulaByAlkane, maxTraceNumber + 1, iupac);
            for (int i = 1; i <= maxTraceNumber; i++) {
                if (isotopeTemps[i].PeakID == -1) continue;
                if (isotopeTemps[i - 1].PeakID == -1 && isotopeTemps[i].PeakID == -1) break;

                if (monoisotopicMass <= 800) {
                    if (IsIntensityAcceptedUpTo800Da(isotopeTemps, i, param.IsBrClConsideredForIsotopes)) {
                        peakFeatures[isotopeTemps[i].PeakID].PeakCharacter.IsotopeParentPeakID = monoIsoPeak.PeakID;
                        peakFeatures[isotopeTemps[i].PeakID].PeakCharacter.IsotopeWeightNumber = i;
                        peakFeatures[isotopeTemps[i].PeakID].PeakCharacter.Charge = monoIsoPeak.PeakCharacter.Charge;
                        isIsotopeDetected = true;
                    }
                    else {
                        break;
                    }
                }
                else {
                    if (isotopeTemps[i - 1].Intensity <= 0) break;
                    var expRatio = isotopeTemps[i].Intensity / isotopeTemps[i - 1].Intensity;
                    var simRatio = simulatedIsotopicPeaks.IsotopeProfile[i].RelativeAbundance / simulatedIsotopicPeaks.IsotopeProfile[i - 1].RelativeAbundance;

                    if (Math.Abs(expRatio - simRatio) < 5.0 && IsIntensityAcceptedAbove800Da(isotopeTemps, i, simulatedIsotopicPeaks, param.IsBrClConsideredForIsotopes)) {
                        peakFeatures[isotopeTemps[i].PeakID].PeakCharacter.IsotopeParentPeakID = monoIsoPeak.PeakID;
                        peakFeatures[isotopeTemps[i].PeakID].PeakCharacter.IsotopeWeightNumber = i;
                        peakFeatures[isotopeTemps[i].PeakID].PeakCharacter.Charge = monoIsoPeak.PeakCharacter.Charge;
                        isIsotopeDetected = true;
                    }
                    else {
                        break;
                    }
                }
            }
            if (!isIsotopeDetected) {
                monoIsoPeak.PeakCharacter.Charge = 1;
            }
        }

        /// <summary>
        /// peak list must be sorted by m/z (ordering)
        /// peak should be initialized by new Peak() { Mz = spec[0], Intensity = spec[1], Charge = 1, IsotopeFrag = false  }
        /// </summary>
        public static void EstimateIsotopes(List<SpectrumPeak> peaks, ParameterBase param, IupacDatabase iupac, double mztolerance, int maxChargeNumber = 0) {

            var c13_c12Diff = MassDiffDictionary.C13_C12;  //1.003355F;
            var br81_br79 = MassDiffDictionary.Br81_Br79; //1.9979535; also to be used for S34_S32 (1.9957959), Cl37_Cl35 (1.99704991)
            var tolerance = mztolerance;
            for (int i = 0; i < peaks.Count; i++) {
                var peak = peaks[i];
                peak.PeakID = i;
                if (peak.IsotopeWeightNumber >= 0) continue;

                peak.IsotopeWeightNumber = 0;
                peak.IsotopeParentPeakID = i;

                // charge state checking at M + 1
                var predChargeNumber = 1;
                for (int j = i + 1; j < peaks.Count; j++) {
                    var isotopePeak = peaks[j];
                    if (isotopePeak.Mass > peak.Mass + c13_c12Diff + tolerance) break;
                    if (isotopePeak.IsotopeWeightNumber >= 0) continue;

                    for (int k = maxChargeNumber; k >= 1; k--) {
                        var predIsotopeMass = (double)peak.Mass + (double)c13_c12Diff / (double)k;
                        var diff = Math.Abs(predIsotopeMass - isotopePeak.Mass);
                        if (diff < tolerance) {
                            predChargeNumber = k;
                            if (k <= 3) {
                                break;
                            }
                            else if (k == 4 || k == 5) {
                                var predNextIsotopeMass = (double)peak.Mass + (double)c13_c12Diff / (double)(k - 1);
                                var nextDiff = Math.Abs(predNextIsotopeMass - isotopePeak.Mass);
                                if (diff > nextDiff) predChargeNumber = k - 1;
                                break;
                            }
                            else if (k >= 6) {
                                var predNextIsotopeMass = (double)peak.Mass + (double)c13_c12Diff / (double)(k - 1);
                                var nextDiff = Math.Abs(predNextIsotopeMass - isotopePeak.Mass);
                                if (diff > nextDiff) {
                                    predChargeNumber = k - 1;
                                    diff = nextDiff;

                                    predNextIsotopeMass = (double)peak.Mass + (double)c13_c12Diff / (double)(k - 2);
                                    nextDiff = Math.Abs(predNextIsotopeMass - isotopePeak.Mass);

                                    if (diff > nextDiff) {
                                        predChargeNumber = k - 2;
                                        diff = nextDiff;
                                    }
                                }
                                break;
                            }
                        }
                    }
                    if (predChargeNumber != 1) break;
                }
                peak.Charge = predChargeNumber;

                // isotope grouping till M + 8
                var maxTraceNumber = 15;
                var isotopeTemps = new IsotopeTemp[maxTraceNumber + 1];
                isotopeTemps[0] = new IsotopeTemp() { WeightNumber = 0, 
                    Mz = peak.Mass, Intensity = peak.Intensity, PeakID = i, MzClBr = peak.Mass };

                for (int j = 1; j < isotopeTemps.Length; j++) {
                    isotopeTemps[j] = new IsotopeTemp() {
                        WeightNumber = j, Mz = peak.Mass + (double)j * c13_c12Diff / (double)predChargeNumber,
                        MzClBr = j % 2 == 0 ? peak.Mass + (double)j * c13_c12Diff / (double)predChargeNumber : peak.Mass + (double)j * br81_br79 * 0.5 / (double)predChargeNumber,
                        Intensity = 0, PeakID = -1
                    };
                }

                var reminderIndex = i + 1;
                var isFinished = false;
                var mzFocused = peak.Mass;
                for (int j = 1; j <= maxTraceNumber; j++) {
                    var predIsotopicMass = mzFocused + (double)c13_c12Diff / (double)predChargeNumber;
                    var predClBrIsotopicMass = mzFocused + (double)br81_br79 * 0.5 / (double)predChargeNumber;

                    for (int k = reminderIndex; k < peaks.Count; k++) {
                        var isotopePeak = peaks[k];
                        if (isotopePeak.IsotopeWeightNumber >= 0) continue;

                        var isotopeMz = isotopePeak.Mass;
                        var diffMz = Math.Abs(predIsotopicMass - isotopeMz);
                        var diffMzClBr = Math.Abs(predClBrIsotopicMass - isotopeMz);

                        if (diffMz < tolerance) {

                            if (isotopeTemps[j].PeakID == -1) {
                                isotopeTemps[j] = new IsotopeTemp() {
                                    WeightNumber = j, Mz = isotopeMz,
                                    Intensity = isotopePeak.Intensity, PeakID = k
                                };
                                mzFocused = isotopeMz;
                            }
                            else {
                                if (Math.Abs(isotopeTemps[j].Mz - predIsotopicMass) > Math.Abs(isotopeMz - predIsotopicMass)) {
                                    isotopeTemps[j].Mz = isotopeMz;
                                    isotopeTemps[j].Intensity = isotopePeak.Intensity;
                                    isotopeTemps[j].PeakID = k;

                                    mzFocused = isotopeMz;
                                }
                            }
                        }
                        else if (param.IsBrClConsideredForIsotopes && j % 2 == 0 && diffMzClBr < tolerance) {
                            if (isotopeTemps[j].PeakID == -1) {
                                isotopeTemps[j] = new IsotopeTemp() {
                                    WeightNumber = j, Mz = isotopeMz, MzClBr = isotopeMz,
                                    Intensity = isotopePeak.Intensity, PeakID = k
                                };
                                mzFocused = isotopeMz;
                            }
                            else {
                                if (Math.Abs(isotopeTemps[j].Mz - predIsotopicMass) > Math.Abs(isotopeMz - predIsotopicMass)) {
                                    isotopeTemps[j].Mz = isotopeMz;
                                    isotopeTemps[j].MzClBr = isotopeMz;
                                    isotopeTemps[j].Intensity = isotopePeak.Intensity;
                                    isotopeTemps[j].PeakID = k;

                                    mzFocused = isotopeMz;
                                }
                            }
                        }
                        else if (isotopePeak.Mass >= predIsotopicMass + tolerance) {
                            if (k == peaks.Count - 1) break;
                            reminderIndex = k;
                            if (isotopeTemps[j - 1].PeakID == -1 && isotopeTemps[j].PeakID == -1) {
                                isFinished = true;
                            }
                            else if (isotopeTemps[j].PeakID == -1) {
                                mzFocused += (double)c13_c12Diff / (double)predChargeNumber;
                            }
                            break;
                        }
                        #region
                        //if (predIsotopicMass - tolerance < isotopePeak.Mass && isotopePeak.Mass < predIsotopicMass + tolerance) {
                        //    if (isotopeTemps[j] == null) {
                        //        isotopeTemps[j] = new IsotopeTemp() {
                        //            WeightNumber = j,
                        //            Mz = isotopePeak.Mass,
                        //            Intensity = isotopePeak.Intensity,
                        //            PeakID = k
                        //        };
                        //    } else {
                        //        if (Math.Abs(isotopeTemps[j].Mz - predIsotopicMass) > Math.Abs(isotopePeak.Mass - predIsotopicMass)) {
                        //            isotopeTemps[j].Mz = isotopePeak.Mass;
                        //            isotopeTemps[j].Intensity = isotopePeak.Intensity;
                        //            isotopeTemps[j].PeakID = k;
                        //        }
                        //    }
                        //}
                        //else if (isotopePeak.Mass >= predIsotopicMass + tolerance) {
                        //    reminderIndex = k;
                        //    if (isotopeTemps[j] == null) isFinished = true;
                        //    break;
                        //}
                        #endregion
                    }
                    if (isFinished)
                        break;
                }

                // finalize and store
                var monoisotopicMass = (double)peak.Mass * (double)predChargeNumber;
                var simulatedFormulaByAlkane = getSimulatedFormulaByAlkane(monoisotopicMass);

                //from here, simple decreasing will be expected for <= 800 Da
                //simulated profiles by alkane formula will be projected to the real abundances for the peaks of more than 800 Da
                IsotopeProperty simulatedIsotopicPeaks = null;
                var isIsotopeDetected = false;
                if (monoisotopicMass > 800)
                    simulatedIsotopicPeaks = IsotopeCalculator.GetNominalIsotopeProperty(simulatedFormulaByAlkane, maxTraceNumber + 1, iupac);

                for (int j = 1; j <= maxTraceNumber; j++) {
                    if (isotopeTemps[j].PeakID == -1) continue;
                    if (isotopeTemps[j - 1].PeakID == -1 && isotopeTemps[j].PeakID == -1) break;

                    if (monoisotopicMass <= 800) {
                        if (IsIntensityAcceptedUpTo800Da(isotopeTemps, j, param.IsBrClConsideredForIsotopes)) {
                            peaks[isotopeTemps[j].PeakID].IsotopeParentPeakID = peak.PeakID;
                            peaks[isotopeTemps[j].PeakID].IsotopeWeightNumber = j;
                            peaks[isotopeTemps[j].PeakID].Charge = peak.Charge;
                            isIsotopeDetected = true;
                        }
                        else {
                            break;
                        }
                    }
                    else {
                        if (isotopeTemps[j - 1].Intensity <= 0) break;
                        var expRatio = isotopeTemps[j].Intensity / isotopeTemps[j - 1].Intensity;
                        var simRatio = simulatedIsotopicPeaks.IsotopeProfile[j].RelativeAbundance / simulatedIsotopicPeaks.IsotopeProfile[j - 1].RelativeAbundance;

                        if (Math.Abs(expRatio - simRatio) < 5.0) {
                            peaks[isotopeTemps[j].PeakID].IsotopeParentPeakID = peak.PeakID;
                            peaks[isotopeTemps[j].PeakID].IsotopeWeightNumber = j;
                            peaks[isotopeTemps[j].PeakID].Charge = peak.Charge;
                            isIsotopeDetected = true;
                        }
                        else {
                            break;
                        }
                    }


                    //if (monoisotopicMass <= 800) {
                    //    if (isotopeTemps[j - 1].Intensity > isotopeTemps[j].Intensity) {
                    //        peaks[isotopeTemps[j].PeakID].IsotopeFrag = true;
                    //        peaks[isotopeTemps[j].PeakID].Charge = peak.Charge;
                    //        peaks[isotopeTemps[j].PeakID].Comment = i.ToString();
                    //    }
                    //    else {
                    //        break;
                    //    }
                    //}
                    //else {
                    //    var expRatio = isotopeTemps[j].Intensity / isotopeTemps[j - 1].Intensity;
                    //    var simRatio = simulatedIsotopicPeaks.IsotopeProfile[j].RelativeAbundance / simulatedIsotopicPeaks.IsotopeProfile[j - 1].RelativeAbundance;

                    //    if (Math.Abs(expRatio - simRatio) < 5.0) {
                    //        peaks[isotopeTemps[j].PeakID].IsotopeFrag = true;
                    //        peaks[isotopeTemps[j].PeakID].Charge = peak.Charge;
                    //        peaks[isotopeTemps[j].PeakID].Comment = i.ToString();
                    //    }
                    //    else {
                    //        break;
                    //    }
                    //}
                }
                if (!isIsotopeDetected) {
                    peak.Charge = 1;
                }
            }
        }

        public static void Process(IEnumerable<AlignmentSpotProperty> alignmentSpots, ParameterBase param, IupacDatabase iupac) {
            var rtMargin = 0.06F;
            var isotopeMax = 8.1;
            var spots = alignmentSpots.OrderBy(spot => spot.MassCenter).ToList();
            var dummy = new AlignmentSpotProperty(); // used for binary search

            foreach (var target in spots) {
                if (target.PeakCharacter.IsotopeWeightNumber > 0) continue;

                var spotRt = target.TimesCenter;
                var spotMz = target.MassCenter;

                dummy.MassCenter = spotMz - 0.0001f;
                var idx = SearchCollection.LowerBound(spots, dummy, (x, y) => x.MassCenter.CompareTo(y.MassCenter));

                var isotopeCandidates = new List<AlignmentSpotProperty> { target };

                for (int i = idx; i < spots.Count; i++) {
                    var spot = spots[i];
                    if (spot.MassCenter <= spotMz) continue;
                    if (spot.MassCenter > spotMz + isotopeMax) break;
                    if (spot.MasterAlignmentID == target.MasterAlignmentID) continue;
                    if (!spot.IsUnknown) continue;
                    if (spot.TimesCenter.Value < spotRt.Value - rtMargin) continue;
                    if (spot.TimesCenter.Value > spotRt.Value + rtMargin) continue;
                    if (spot.PeakCharacter.IsotopeWeightNumber >= 0) continue;

                    isotopeCandidates.Add(spot);
                }
                EstimateIsotopes(isotopeCandidates, param, iupac);
            }
        }

        public static void EstimateIsotopes(List<AlignmentSpotProperty> spots, ParameterBase param, IupacDatabase iupac) {
            EstimateIsotopes(spots, iupac, param.CentroidMs1Tolerance, param.IsBrClConsideredForIsotopes);
        }

        public static void EstimateIsotopes(List<AlignmentSpotProperty> spots, IupacDatabase iupac, double ms1Tolerance, bool isBrClConsidreredForIsotopes = false) {

            var maxTraceNumber = 15;
            var c13_c12Diff = MassDiffDictionary.C13_C12;  //1.003355F;
            var br81_br79 = MassDiffDictionary.Br81_Br79;  //1.9979535; also to be used for S34_S32 (1.9957959), Cl37_Cl35 (1.99704991)
            var monoIsoPeak = spots[0];
            monoIsoPeak.PeakCharacter.IsotopeWeightNumber = 0;
            monoIsoPeak.PeakCharacter.IsotopeParentPeakID = monoIsoPeak.AlignmentID;

            var ppm = MolecularFormulaUtility.PpmCalculator(200.0, 200.0 + ms1Tolerance); //based on m/z 400
            var tolerance = MolecularFormulaUtility.ConvertPpmToMassAccuracy(monoIsoPeak.MassCenter, ppm);
            if (tolerance < ms1Tolerance) tolerance = ms1Tolerance;
            var predChargeNumber = monoIsoPeak.PeakCharacter.Charge;

            var isotopeTemps = GetIsotopeCandidates(spots, monoIsoPeak, c13_c12Diff / predChargeNumber, br81_br79 / predChargeNumber, tolerance, maxTraceNumber, isBrClConsidreredForIsotopes);
            SetParentToIsotopes(spots, monoIsoPeak, isotopeTemps, maxTraceNumber, iupac, isBrClConsidreredForIsotopes);
        }

        private static IsotopeTemp[] GetIsotopeCandidates(IReadOnlyList<AlignmentSpotProperty> spots,
            AlignmentSpotProperty monoIsoPeak, double isotopeUnit, double isotopeUnitBr, double tolerance, int maxTraceNumber, bool isBrClConsidreredForIsotopes) {

            var isotopeTemps = new IsotopeTemp[maxTraceNumber + 1];

            var mzFocused = monoIsoPeak.MassCenter;
            isotopeTemps[0] = new IsotopeTemp() {
                WeightNumber = 0, Mz = mzFocused, MzClBr = mzFocused,
                Intensity = monoIsoPeak.HeightAverage, PeakID = monoIsoPeak.AlignmentID
            };
            for (int i = 1; i < isotopeTemps.Length; i++) {
                isotopeTemps[i] = new IsotopeTemp() {
                    WeightNumber = i, Mz = mzFocused + i * isotopeUnit,
                    MzClBr = i % 2 == 0 ? mzFocused + i * isotopeUnit : mzFocused + i * isotopeUnitBr * 0.5,
                    Intensity = 0, PeakID = -1
                };
            }
            
            var j = 1;
            for (int i = 1; i <= maxTraceNumber; i++) {
                var predIsotopicMass = mzFocused + isotopeUnit;
                var predClBrIsotopicMass = mzFocused + isotopeUnitBr * 0.5;
                for (; j < spots.Count; j++) {

                    var isotopePeak = spots[j];
                    var isotopeMz = isotopePeak.MassCenter;

                    if (Math.Abs(predIsotopicMass - isotopeMz) < tolerance) {

                        if (isotopeTemps[i].PeakID == -1 || Math.Abs(isotopeTemps[i].Mz - predIsotopicMass) > Math.Abs(isotopeMz - predIsotopicMass)) {
                            isotopeTemps[i].Mz = isotopeMz;
                            isotopeTemps[i].Intensity = isotopePeak.HeightAverage;
                            isotopeTemps[i].PeakID = j;

                            mzFocused = isotopeMz;
                        }
                    }
                    else if (isBrClConsidreredForIsotopes && i % 2 == 0 && Math.Abs(predClBrIsotopicMass - isotopeMz) < tolerance) {
                        if (isotopeTemps[i].PeakID == -1) {
                            isotopeTemps[i] = new IsotopeTemp() {
                                WeightNumber = i, Mz = isotopeMz, MzClBr = isotopeMz,
                                Intensity = isotopePeak.HeightAverage, PeakID = j
                            };
                            mzFocused = isotopeMz;
                        }
                        else {
                            if (Math.Abs(isotopeTemps[i].Mz - predIsotopicMass) > Math.Abs(isotopeMz - predIsotopicMass)) {
                                isotopeTemps[i].Mz = isotopeMz;
                                isotopeTemps[i].MzClBr = isotopeMz;
                                isotopeTemps[i].Intensity = isotopePeak.HeightAverage;
                                isotopeTemps[i].PeakID = j;

                                mzFocused = isotopeMz;
                            }
                        }
                    }
                    else if (isotopeMz >= predIsotopicMass + tolerance) {
                        if (isotopeTemps[i].PeakID == -1) {
                            if (isotopeTemps[i - 1].PeakID == -1)
                                return isotopeTemps;
                            mzFocused += isotopeUnit;
                        }
                        break;
                    }
                }
            }

            return isotopeTemps;
        }

        private static void SetParentToIsotopes(IList<AlignmentSpotProperty> spots, AlignmentSpotProperty monoIsoPeak,
            IReadOnlyList<IsotopeTemp> isotopeTemps, int maxTraceNumber, IupacDatabase iupac, bool isBrClConsidered) {

            Func<int, bool> predicate = i => IsIntensityAcceptedUpTo800Da(isotopeTemps, i, isBrClConsidered);
            var monoisotopicMass = monoIsoPeak.MassCenter * monoIsoPeak.PeakCharacter.Charge;

            //from here, simple decreasing will be expected for <= 800 Da
            //simulated profiles by alkane formula will be projected to the real abundances for the peaks of more than 800 Da
            if (monoisotopicMass > 800) {
                var simulatedFormulaByAlkane = getSimulatedFormulaByAlkane(monoisotopicMass);
                var simulatedIsotopicPeaks = IsotopeCalculator.GetNominalIsotopeProperty(simulatedFormulaByAlkane, maxTraceNumber + 1, iupac);
                predicate = i => {
                    if (isotopeTemps[i - 1].Intensity <= 0) return false;
                    var expRatio = isotopeTemps[i].Intensity / isotopeTemps[i - 1].Intensity;
                    var simRatio = simulatedIsotopicPeaks.IsotopeProfile[i].RelativeAbundance / simulatedIsotopicPeaks.IsotopeProfile[i - 1].RelativeAbundance;

                    return Math.Abs(expRatio - simRatio) < 5.0;
                };
            }

            for (int i = 1; i <= maxTraceNumber; i++) {
                if (isotopeTemps[i].PeakID == -1) {
                    if (isotopeTemps[i - 1].PeakID == -1) break;
                    continue;
                }
                if (!predicate(i)) break;

                spots[isotopeTemps[i].PeakID].PeakCharacter.IsotopeParentPeakID = monoIsoPeak.AlignmentID;
                spots[isotopeTemps[i].PeakID].PeakCharacter.IsotopeWeightNumber = i;
                spots[isotopeTemps[i].PeakID].PeakCharacter.Charge = monoIsoPeak.PeakCharacter.Charge;
            }
        }

        /// <summary>
        /// Largest accepted ratio between an even isotope position and the even position two below it
        /// (M + 2 against M, M + 4 against M + 2, ...) when Cl and Br are considered. With n bromine atoms
        /// M + 2 is about n times M, and with n chlorine atoms about 0.32 n times, so 4 accepts up to four
        /// bromine or twelve chlorine atoms.
        /// </summary>
        internal const double MaxClBrIsotopeStepRatio = 4.0;

        /// <summary>
        /// The intensity rule for isotope position <paramref name="position"/> of a cluster whose
        /// monoisotopic mass is 800 Da or less.
        /// Without Cl and Br, every position must be weaker than the position before it.
        /// With Cl and Br, an even position may be stronger than the odd position before it, because a
        /// 37Cl or 81Br isotope can exceed the 13C isotope; but it may be at most
        /// <see cref="MaxClBrIsotopeStepRatio"/> times the nearest detected position two or more below it.
        /// An odd position is a 13C isotope and may not be stronger than the nearest detected position
        /// below it. These bounds keep a strong ion from being taken as an isotope of a much weaker ion
        /// 1 to 15 Da lower, which would skip it in the library search and remove it from the alignment.
        /// </summary>
        internal static bool IsIntensityAcceptedUpTo800Da(IReadOnlyList<IsotopeTemp> isotopeTemps, int position, bool isBrClConsidered) {
            var intensity = isotopeTemps[position].Intensity;
            if (!isBrClConsidered) {
                return isotopeTemps[position - 1].Intensity > intensity;
            }
            if (position % 2 == 1) {
                return NearestDetectedIntensity(isotopeTemps, position - 1) >= intensity;
            }
            return intensity <= MaxClBrIsotopeStepRatio * NearestDetectedIntensity(isotopeTemps, position - 2);
        }

        /// <summary>
        /// How many times higher than expected a 13C isotope above 800 Da may be, compared with the position below it.
        /// </summary>
        internal const double MaxExcessOverExpectedIsotopeRatio = 2.0;

        /// <summary>
        /// The upper limit of the intensity of isotope position <paramref name="position"/> of a cluster whose
        /// monoisotopic mass is more than 800 Da. The position below it must have been detected.
        /// Up to about 1300 Da every position is expected to be weaker than the one before it, as at 800 Da or less.
        /// Above that M + 1 is expected to exceed M. So a position may be as strong as the one before it, or
        /// <see cref="MaxExcessOverExpectedIsotopeRatio"/> times the expected ratio, whichever is more.
        /// With Cl and Br, an even position may instead be up to <see cref="MaxClBrIsotopeStepRatio"/> times the nearest
        /// detected position two or more below it, as in <see cref="IsIntensityAcceptedUpTo800Da"/>.
        /// Without this limit an ion up to about five times as strong as a small ion 1 or 2 Da lower was taken as its
        /// isotope, for example a triacylglycerol beside the one with a double bond more, and left the alignment.
        /// </summary>
        internal static bool IsIntensityAcceptedAbove800Da(IReadOnlyList<IsotopeTemp> isotopeTemps, int position, IsotopeProperty expected, bool isBrClConsidered) {
            var below = position - 1;
            var step = 1.0;
            if (isBrClConsidered && position % 2 == 0) {
                below = NearestDetectedPosition(isotopeTemps, position - 2);
                step = MaxClBrIsotopeStepRatio;
            }
            var expectedRatio = expected.IsotopeProfile[position].RelativeAbundance / expected.IsotopeProfile[below].RelativeAbundance;
            return isotopeTemps[position].Intensity <= Math.Max(step, MaxExcessOverExpectedIsotopeRatio * expectedRatio) * isotopeTemps[below].Intensity;
        }

        /// <summary>The height of M + <paramref name="number"/> relative to M that is expected of an alkane with this mass.</summary>
        internal static double GetExpectedIsotopeRatio(double monoisotopicMass, int number, IupacDatabase iupac) {
            var expected = IsotopeCalculator.GetNominalIsotopeProperty(getSimulatedFormulaByAlkane(monoisotopicMass), number + 1, iupac);
            return expected is null ? 0d : expected.IsotopeProfile[number].RelativeAbundance / expected.IsotopeProfile[0].RelativeAbundance;
        }

        private static double NearestDetectedIntensity(IReadOnlyList<IsotopeTemp> isotopeTemps, int from) {
            return isotopeTemps[NearestDetectedPosition(isotopeTemps, from)].Intensity;
        }

        private static int NearestDetectedPosition(IReadOnlyList<IsotopeTemp> isotopeTemps, int from) {
            for (int k = from; k > 0; k--) {
                if (isotopeTemps[k].PeakID != -1) {
                    return k;
                }
            }
            return 0;
        }

        private static string getSimulatedFormulaByAlkane(double mass) {

            var ch2Mass = 14.0;
            var carbonCount = (int)(mass / ch2Mass);
            var hCount = (int)(carbonCount * 2);

            if (carbonCount == 0 || carbonCount == 1)
                return "CH2";
            else {
                return "C" + carbonCount.ToString() + "H" + hCount.ToString();
            }

        }
    }
}
