using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.Parser;
using CompMs.Common.Proteomics.DataObj;
using CompMs.Common.Proteomics.Function;
using CompMs.Common.Query;
using CompMs.MsdialCore.Parameter;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Utility {
    public static class LibraryHandler {
        public static List<MoleculeMsReference> ReadMsLibrary(string filepath, ParameterBase param, out string error) {
            var extension = Path.GetExtension(filepath).ToLower();
            error = string.Empty;
            switch (extension) {
                case ".msp":
                    return MspFileParser.MspFileReader(filepath, compactSpectra: true);
                case ".lbm":
                case ".lbm2":
                    return ReadLipidMsLibrary(filepath, param);
                case ".txt":
                    return TextLibraryParser.TextLibraryReader(filepath, out error);
                //case ".fasta":
                default:
                    error = "The file extension is not supported.";
                    return null;
            }
        }

        /// <summary>
        /// As <see cref="ReadMsLibrary(string, ParameterBase, out string)"/>, and, with the stage timing on
        /// (<see cref="StageTiming"/>), writes rows for the read under <paramref name="timingLabel"/>: "library parse"
        /// for the whole read, "library compact" for compacting the spectra the parser did not store compact itself, and for an LBM "lbm2 read+filter" (or
        /// "lbm read+filter") for reading the records and keeping those the lipid queries select. The records read are
        /// the same as without the timing.
        /// </summary>
        /// <param name="timingLabel">
        /// The library's label in the rows, its kind and ordinal (<see cref="StageTiming.LibraryLabel"/>). Never the
        /// library's file name or id: the file names of private libraries must not reach the timing CSV.
        /// </param>
        public static List<MoleculeMsReference> ReadMsLibrary(string filepath, ParameterBase param, out string error, string timingLabel) {
            if (!StageTiming.IsEnabled) {
                return ReadMsLibrary(filepath, param, out error);
            }
            using (StageTiming.Measure(timingLabel, "library parse")) {
                var extension = Path.GetExtension(filepath).ToLower();
                error = string.Empty;
                switch (extension) {
                    case ".msp":
                        using (var compact = StageTiming.Accumulate(timingLabel, "library compact")) {
                            return MspFileParser.MspFileReader(filepath, compactSpectra: true, compactTicks: ticks => compact.Add(ticks));
                        }
                    case ".lbm":
                    case ".lbm2":
                        var lipidQueries = param.LipidQueryContainer;
                        List<MoleculeMsReference> mspQueries;
                        using (StageTiming.Measure(timingLabel, extension == ".lbm2" ? "lbm2 read+filter" : "lbm read+filter")) {
                            mspQueries = ReadLipidMsLibraryCore(filepath, lipidQueries, param.IonMode, param.ProcessBaseParam.UsableNumThreads);
                        }
                        using (StageTiming.Measure(timingLabel, "library compact")) {
                            CompactSpectra(mspQueries);
                        }
                        return mspQueries;
                    default:
                        return ReadMsLibrary(filepath, param, out error);
                }
            }
        }

        public static List<MoleculeMsReference> ReadLipidMsLibrary(string filepath, ParameterBase param) {
            return ReadLipidMsLibrary(filepath, param.LipidQueryContainer, param.IonMode, param.ProcessBaseParam.UsableNumThreads);
        }

        public static List<MoleculeMsReference> ReadLipidMsLibrary(string filepath, LipidQueryBean lipidQueries, IonMode ionMode, int numThreads = 1) {
            var mspQueries = ReadLipidMsLibraryCore(filepath, lipidQueries, ionMode, numThreads);
            CompactSpectra(mspQueries);
            return mspQueries;
        }

        // The spectra of an LBM2 are compact already; those of the text form are not.
        private static List<MoleculeMsReference> ReadLipidMsLibraryCore(string filepath, LipidQueryBean lipidQueries, IonMode ionMode, int numThreads) {

            var collosionType = lipidQueries.CollisionType;
            var solventType = lipidQueries.SolventType;

            var queries = new List<LbmQuery>();

            foreach (var lQuery in lipidQueries.LbmQueries) {
                if (lQuery.IsSelected == true && lQuery.IonMode == ionMode)
                    queries.Add(lQuery);
            }

            List<MoleculeMsReference> mspQueries = null;
            var extension = Path.GetExtension(filepath).ToLower();
            if (extension == ".lbm")
                mspQueries = MspFileParser.LbmFileReader(filepath, queries, ionMode, solventType, collosionType);
            else if (extension == ".lbm2")
                mspQueries = MspFileParser.ReadSerializedLbmLibrary(filepath, queries, ionMode, solventType, collosionType, compactSpectra: true, numThreads);

            return mspQueries;
        }

        private static void CompactSpectra(List<MoleculeMsReference> mspQueries) {
            if (mspQueries != null) {
                foreach (var reference in mspQueries) { reference?.TryCompactSpectrum(); }
            }
        }

        public static List<MoleculeMsReference> ReadMspLibrary(string filepath) {
            List<MoleculeMsReference> mspQueries = null;
            var extension = System.IO.Path.GetExtension(filepath).ToLower();
            if (extension.Contains("2")) {
                mspQueries = MspFileParser.ReadSerializedMspObject(filepath);
                foreach (var reference in mspQueries) { reference?.TryCompactSpectrum(); }
            }
            else {
                mspQueries = MspFileParser.MspFileReader(filepath, compactSpectra: true);
            }
            return mspQueries;
        }

        //public static ShotgunProteomicsDB GenerateShotgunProteomicsDB(string file, string id, ProteomicsParameter proteomicsParam, MsRefSearchParameterBase msrefSearchParam) {
        //    var db = new ShotgunProteomicsDB(file, id, proteomicsParam, msrefSearchParam.MassRangeBegin, msrefSearchParam.MassRangeEnd);
        //    return db;
        //}


        public static List<Peptide> GenerateTargetPeptideReference(List<FastaProperty> quereis,
                List<string> cleavageSites, ModificationContainer modContainer, ProteomicsParameter parameter) {
            var maxMissedCleavage = parameter.MaxMissedCleavage;
            var maxNumberOfModificationsPerPeptide = parameter.MaxNumberOfModificationsPerPeptide;
            var adduct = AdductIon.GetAdductIon("[M+H]+");
            var minimumPeptideLength = parameter.MinimumPeptideLength;
            if (minimumPeptideLength <= 1) minimumPeptideLength = 2;
            var maxPeptideMass = parameter.MaxPeptideMass;
            var minPeptideMass = parameter.MinPeptideMass;
            var char2AA = PeptideCalc.GetSimpleChar2AminoAcidDictionary();
            var syncObj = new object();
            var error = string.Empty;
            var peptides = new List<Peptide>();
            var sequence2Count = new Dictionary<string, int>();

            Parallel.ForEach(quereis, fQuery => {
                if (fQuery.IsValidated) {
                    var sequence = fQuery.Sequence;
                    var digestedPeptides = ProteinDigestion.GetDigestedPeptideSequences(sequence, cleavageSites, char2AA, maxMissedCleavage, fQuery.UniqueIdentifier, fQuery.Index, minimumPeptideLength);
                    if (!digestedPeptides.IsEmptyOrNull()) {
                        var mPeptides = ModificationUtility.GetModifiedPeptides(digestedPeptides, modContainer, maxNumberOfModificationsPerPeptide, minPeptideMass, maxPeptideMass);
                        lock (syncObj) {
                            foreach (var peptide in mPeptides) {
                                peptides.Add(peptide);
                            }

                            // generating peptidekey2unique dictionary
                            foreach (var oPeptide in digestedPeptides) {
                                var pepSeq = oPeptide.Sequence;
                                if (sequence2Count.ContainsKey(pepSeq)) {
                                    sequence2Count[pepSeq]++;
                                }
                                else {
                                    sequence2Count[pepSeq] = 1;
                                }
                            }
                        }
                    }
                }
            });
            foreach (var peptide in peptides) {
                //Console.WriteLine(peptide.SequenceObj.Count);
                peptide.SamePeptideNumberInSearchedProteins = sequence2Count[peptide.Sequence];
            }

            return peptides.OrderBy(n => n.ExactMass).ToList();
        }

        public static List<Peptide> GenerateFastTargetPeptideReference(List<FastaProperty> quereis,
               List<string> cleavageSites, ModificationContainer modContainer, ProteomicsParameter parameter) {
            var maxMissedCleavage = parameter.MaxMissedCleavage;
            var maxNumberOfModificationsPerPeptide = parameter.MaxNumberOfModificationsPerPeptide;
            var adduct = AdductIon.GetAdductIon("[M+H]+");
            var minimumPeptideLength = parameter.MinimumPeptideLength;
            var maxPeptideMass = parameter.MaxPeptideMass;
            var char2AA = PeptideCalc.GetSimpleChar2AminoAcidDictionary();
            var syncObj = new object();
            var error = string.Empty;
            var peptides = new List<Peptide>();
            var sequence2Count = new Dictionary<string, int>();

            Parallel.ForEach(quereis, fQuery => {
                if (fQuery.IsValidated) {
                    var sequence = fQuery.Sequence;
                    var digestedPeptides = ProteinDigestion.GetDigestedPeptideSequences(sequence, cleavageSites, char2AA, maxMissedCleavage, fQuery.UniqueIdentifier, fQuery.Index);
                    if (!digestedPeptides.IsEmptyOrNull()) {
                        var mPeptides = ModificationUtility.GetFastModifiedPeptides(digestedPeptides, modContainer, maxNumberOfModificationsPerPeptide);
                        lock (syncObj) {
                            foreach (var peptide in mPeptides) {
                                peptides.Add(peptide);
                            }

                            // generating peptidekey2unique dictionary
                            foreach (var oPeptide in digestedPeptides) {
                                var pepSeq = oPeptide.Sequence;
                                if (sequence2Count.ContainsKey(pepSeq)) {
                                    sequence2Count[pepSeq]++;
                                }
                                else {
                                    sequence2Count[pepSeq] = 1;
                                }
                            }
                        }
                    }
                }
            });
            foreach (var peptide in peptides) {
                //Console.WriteLine(peptide.ModifiedSequence);
                peptide.SamePeptideNumberInSearchedProteins = sequence2Count[peptide.Sequence];
            }

            return peptides.OrderBy(n => n.ExactMass).ToList();
        }


        public static List<Peptide> GenerateDecoyPeptideReference(List<Peptide> forwardPeps) {
            if (forwardPeps.IsEmptyOrNull()) return null;
            var pepArray = new Peptide[forwardPeps.Count];
            Parallel.For(0, forwardPeps.Count, i => {
                var decoyPep = DecoyCreator.Convert2DecoyPeptide(forwardPeps[i]);
                pepArray[i] = decoyPep;
            });

            return new List<Peptide>(pepArray);
        }
    }
}
