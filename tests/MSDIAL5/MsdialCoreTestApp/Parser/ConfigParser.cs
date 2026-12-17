using CompMs.Common.DataObj.Property;
using CompMs.App.MsdialConsole.Process;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.Parser;
using CompMs.MsdialCore.Algorithm.MassCalibration;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialImmsCore.Parameter;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using System.Globalization;
using System.Text;
using System.IO;
using CompMs.Common.Query;
using CompMs.Common.Parameter;
using System.Linq;

using CompMs.MsdialIntegrate.Parser;
using static CompMs.MsdialIntegrate.Parser.MethodParameterReader;
using MethodKeyOutcome = CompMs.MsdialIntegrate.Parser.MethodParameterReader.MethodKeyOutcome;

namespace CompMs.App.MsdialConsole.Parser
{
    public sealed class ConfigParser
    {
        private ConfigParser() { }

        public static MethodKeyOutcome ReadCommonParameter(ParameterBase param, string method, string value)
            => IsAcquisitionTypeKey(method) ? MethodKeyOutcome.NotApplicable : MethodParameterReader.ReadCommonParameter(param, method, value);

        /// <summary>The method-file key that used to set the acquisition type of every raw file.</summary>
        public const string AcquisitionTypeKey = "Acquisition type";

        /// <summary>
        /// Whether <paramref name="key"/>, in any letter case, is "Acquisition type", which a method
        /// file no longer sets.
        /// </summary>
        /// <remarks>
        /// The acquisition type belongs to each raw file, not to the method. An analysis-files CSV
        /// gives it in its acquisition_type column, and a raw-data folder or file takes it from
        /// --acquisitiontype (CommonProcess.SetProjectProperty). A method file used to set it as
        /// well, and with a CSV input that line was ignored without a word, so a method saying SWATH
        /// processed the data as DDA whenever the column was blank. The line is therefore reported as
        /// having no effect (not_applicable in the key record) instead of being applied.
        /// </remarks>
        public static bool IsAcquisitionTypeKey(string? key) {
            return key is not null && string.Equals(key.Trim(), AcquisitionTypeKey, StringComparison.OrdinalIgnoreCase);
        }

        public static MethodKeyOutcome ReadGcmsSpecificParameter(MsdialGcmsParameter param, string method, string value) => ReadModeParameter(param, method, value);

        public static MethodKeyOutcome ReadLcImMsSpecificParameter(MsdialLcImMsParameter param, string method, string value) => ReadModeParameter(param, method, value);

        public static MethodKeyOutcome ReadAutomaticRtCorrectionParameter(MsdialLcmsParameter param, string method, string value) => ReadModeParameter(param, method, value);

        private static MethodKeyOutcome Apply<T>(T value, Action<T> assign) {
            assign(value);
            return MethodKeyOutcome.Applied;
        }

        private static T ReadAnalysisParameter<T>(string path, Func<string, T> readMethodFile, out string? textMethodFile) where T : ParameterBase, new() {
            textMethodFile = BinaryAnalysisParameterFile.HasExtension(path) ? null : path;
            return textMethodFile is null ? ReadBinaryParameter<T>(path) : readMethodFile(textMethodFile);
        }

        private static T ReadBinaryParameter<T>(string filepath) where T : ParameterBase, new() {
            var defaults = new T();
            var parameter = BinaryAnalysisParameterFile.Read<T>(filepath, defaults.MachineCategory);
            // The GUI's binary export preference never controlled Console output. Preserve that
            // behaviour; the text method-file key is the Console's explicit opt-out.
            parameter.IsExportedAsMzTabM = true;
            if (parameter.TogetherWithAlignment && parameter.ProcessOption.HasFlag(ProcessOption.Alignment)) {
                Console.Error.WriteLine($"Alignment reference file ID ({parameter.AlignmentReferenceFileID}): file IDs belong to the saved dataset. The first input file is used.");
            }
            // Both console input readers assign IDs starting at zero.
            parameter.AlignmentReferenceFileID = defaults.AlignmentReferenceFileID;
            var rtCorrection = parameter.AlignmentBaseParam.AutomaticRtCorrection;
            if (rtCorrection.ReferenceFileId >= 0) {
                Console.Error.WriteLine($"Automatic RT correction reference file ID ({rtCorrection.ReferenceFileId}): the reference will be selected from the current files.");
                rtCorrection.ReferenceFileId = defaults.AlignmentBaseParam.AutomaticRtCorrection.ReferenceFileId;
            }
            if (parameter.TrackingIsotopeLabels) {
                Console.Error.WriteLine("Tracking isotope label, non labeled reference ID and fully labeled reference ID: the saved sample references do not apply to the current files.");
                parameter.TrackingIsotopeLabels = false;
                parameter.SetFullyLabeledReferenceFile = false;
                parameter.NonLabeledReferenceID = defaults.NonLabeledReferenceID;
                parameter.FullyLabeledReferenceID = defaults.FullyLabeledReferenceID;
            }
            if (!parameter.ProcessOption.HasFlag(ProcessOption.Alignment)) {
                parameter.TogetherWithAlignment = false;
            }
            if (parameter.ProcessOption != ProcessOption.All) {
                Console.Error.WriteLine("Process option: the console runs peak detection and annotation from the input files. Only the alignment selection is applied.");
            }
            if (parameter is MsdialImmsParameter { ProviderFactoryParameter: not null }
                || parameter is MsdialDimsParameter { ProviderFactoryParameter: not null }) {
                Console.Error.WriteLine("Data provider settings: the console uses its own data provider for this processing mode.");
            }
            if (parameter is MsdialImmsParameter imms) {
                if (imms.FileID2CcsCoefficients.Count > 0 || imms.IsAllCalibrantDataImported) {
                    Console.Error.WriteLine("CCS calibration coefficients and all calibrant data imported: calibration belongs to the saved dataset.");
                    imms.FileID2CcsCoefficients.Clear();
                    imms.IsAllCalibrantDataImported = false;
                }
            }
            if (parameter is MsdialLcImMsParameter lcimms) {
                if (lcimms.FileID2CcsCoefficients.Count > 0 || lcimms.IsAllCalibrantDataImported) {
                    Console.Error.WriteLine("CCS calibration coefficients and all calibrant data imported: calibration belongs to the saved dataset.");
                    lcimms.FileID2CcsCoefficients.Clear();
                    lcimms.IsAllCalibrantDataImported = false;
                }
            }
            if (parameter is MsdialGcmsParameter gc) {
                if (gc.FileIdRiInfoDictionary.Count > 0 || !string.IsNullOrWhiteSpace(gc.RiDictionaryFilePath)) {
                    Console.Error.WriteLine("Per-file RI dictionaries and RI dictionary file path: the map belongs to the saved dataset. Supply a map for the current files in a text method file.");
                }
                gc.RiDictionaryFilePath = string.Empty;
                if (gc.RetentionType == RetentionType.RI) {
                    gc.RetentionType = RetentionType.RT;
                    Console.Error.WriteLine("Retention type: using RT because the current files have no RI dictionary map.");
                }
                if (gc.AlignmentIndexType == AlignmentIndexType.RI) {
                    gc.AlignmentIndexType = AlignmentIndexType.RT;
                    Console.Error.WriteLine("Alignment index type: using RT because the current files have no RI dictionary map.");
                }
            }
            if (!string.IsNullOrWhiteSpace(parameter.MspFilePath)) {
                Console.Error.WriteLine("MSP file path: annotation library settings are excluded from binary import.");
                parameter.MspFilePath = string.Empty;
            }
            if (!string.IsNullOrWhiteSpace(parameter.LbmFilePath)) {
                Console.Error.WriteLine("LBM file path: annotation library settings are excluded from binary import.");
                parameter.LbmFilePath = string.Empty;
            }
            if (!string.IsNullOrWhiteSpace(parameter.TextDBFilePath)) {
                Console.Error.WriteLine("Text DB file path: annotation library settings are excluded from binary import.");
                parameter.TextDBFilePath = string.Empty;
            }
            Console.Error.WriteLine("Annotation search settings and annotator configuration: use a text method file to set up annotation in the console.");
            parameter.RefSpecMatchBaseParam = defaults.RefSpecMatchBaseParam;
            return parameter;
        }

        #region // to get analysisparamOfMsdialGcms

        /// <summary>
        /// Try the second reader only when the first did not recognise the key.
        /// </summary>
        /// <remarks>
        /// This replaces `first(...) || second(...)`. The difference matters: a key the first
        /// reader claims and whose value it cannot read must NOT be offered to the second reader,
        /// or an unusable value comes back as an unknown key and is reported as a misspelling.
        /// </remarks>
        private static MethodKeyOutcome Either(MethodKeyOutcome first, Func<MethodKeyOutcome> second) {
            return first.IsUnknownKey ? second() : first;
        }

        private sealed class MethodFileKeys
        {
            private readonly List<string> _applied = new List<string>();
            private readonly List<string> _unrecognised = new List<string>();
            private readonly List<string> _unusable = new List<string>();
            private readonly List<string> _unusableKeys = new List<string>();
            private readonly List<string> _blank = new List<string>();
            private readonly List<(string Key, string Value)> _notApplicable = new List<(string Key, string Value)>();
            private readonly List<Dictionary<string, object?>> _overridden = new List<Dictionary<string, object?>>();
            private readonly Dictionary<string, Occurrences> _occurrences = new Dictionary<string, Occurrences>(StringComparer.OrdinalIgnoreCase);
            private readonly List<Occurrences> _occurrenceOrder = new List<Occurrences>();

            /// <summary>
            /// Every line one key was written on, and the last value a reader accepted.
            /// </summary>
            private sealed class Occurrences
            {
                public Occurrences(string key) {
                    Key = key;
                }

                public string Key { get; }
                public int Count { get; set; }
                public string? Used { get; set; }

                /// <summary>True when another setting replaces the value a reader accepted (<see cref="Override"/>).</summary>
                public bool Overridden { get; set; }
            }

            public void Read(string method, string value, Func<MethodKeyOutcome> apply) {
                var occurrences = Count(method);
                if (value.IsEmptyOrNull()) {
                    _blank.Add(method);
                    return;
                }
                var outcome = apply();
                if (outcome.IsUnknownKey) {
                    _unrecognised.Add(method);
                }
                else if (outcome.IsUnusableValue) {
                    _unusable.Add($"{method}: {value}");
                    _unusableKeys.Add(method);
                }
                else if (outcome.IsNotApplicable) {
                    _notApplicable.Add((method, value));
                }
                else {
                    _applied.Add(method);
                    occurrences.Used = value;
                }
            }

            /// <summary>
            /// Records that the run does not use the value it applied for <paramref name="key"/>:
            /// another setting replaces it. The key leaves "applied" for "overridden", with the
            /// value the method file gave and why, so a check comparing declared and used settings
            /// is not told the declared value governed the run.
            /// </summary>
            public void Override(string key, string reason) {
                var removed = _applied.RemoveAll(applied => string.Equals(applied, key, StringComparison.OrdinalIgnoreCase));
                if (removed == 0) {
                    return;
                }
                var written = _occurrences.TryGetValue(key, out var occurrences) ? occurrences : null;
                _overridden.Add(new Dictionary<string, object?> {
                    ["key"] = written?.Key ?? key,
                    ["value"] = written?.Used,
                    ["reason"] = reason,
                });
                // So that a key written on several lines is not also reported as used.
                if (written is not null) {
                    written.Overridden = true;
                }
            }

            /// <summary>The keys, as written, whose values a reader claimed and could not read.</summary>
            public IReadOnlyList<string> UnusableKeys => _unusableKeys;

            private Occurrences Count(string method) {
                if (!_occurrences.TryGetValue(method, out var occurrences)) {
                    occurrences = new Occurrences(method);
                    _occurrences.Add(method, occurrences);
                    _occurrenceOrder.Add(occurrences);
                }
                occurrences.Count++;
                return occurrences;
            }

            /// <summary>
            /// The keys written on more than one line, and the value the run used for each.
            /// </summary>
            /// <remarks>
            /// Every reader keeps the last line it accepts, so a key written twice is not an error,
            /// but "applied" alone cannot say WHICH of the two lines was applied, and a method file
            /// edited by appending a corrected line looks, to anyone reading it top to bottom, as
            /// if the first value governs. This names the value that did.
            ///
            /// The used value is the last line a reader accepted; a blank or unusable later line
            /// leaves it in place, as it leaves the parameter in place. Keys are matched by
            /// spelling, ignoring letter case. Two aliases of one setting -- "LBM annotator
            /// priority" and "LBM annotation priority" -- are different spellings and are not
            /// matched here, because only the readers know which spellings are one setting.
            ///
            /// An overridden key has no used value: the run uses none of its lines, and "overridden"
            /// gives the last one read.
            /// </remarks>
            public IEnumerable<Dictionary<string, object?>> Repeated =>
                _occurrenceOrder
                    .Where(occurrences => occurrences.Count > 1)
                    .Select(occurrences => new Dictionary<string, object?> {
                        ["key"] = occurrences.Key,
                        ["lines"] = occurrences.Count,
                        ["used"] = occurrences.Overridden ? null : occurrences.Used,
                    });

            /// <summary>
            /// True when a reader accepted at least one line written with any of these keys.
            /// </summary>
            public bool WasApplied(params string[] keys) {
                return _applied.Any(applied => keys.Contains(applied.Trim(), StringComparer.OrdinalIgnoreCase));
            }

            /// <summary>
            /// True when the method file contained a key no reader claimed.
            /// </summary>
            public bool HasUnrecognised => _unrecognised.Count > 0;

            public IReadOnlyList<string> Unrecognised => _unrecognised;

            /// <summary>
            /// True when a reader claimed a key and could not read its value. The parameter kept
            /// its built-in default and the method file says otherwise.
            /// </summary>
            public bool HasUnusableValues => _unusable.Count > 0;

            public IReadOnlyList<string> UnusableValues => _unusable;

            /// <summary>
            /// Write what happened to every key beside the method file that was read.
            /// </summary>
            /// <remarks>
            /// The Console said all of this on stdout and nowhere else. Stdout reaches a log the
            /// caller keeps for as long as it keeps the job, and the project contract's retained
            /// artifacts do not include it, so an audit reading a unit's workspace could see the
            /// method file's declared settings and could not see which of them the run had used.
            /// A parameter that had no effect is invisible in exactly the place it matters.
            ///
            /// It lands beside the method file because that is the directory the reader was
            /// pointed at, which for a repository reanalysis is the unit's own output directory.
            /// The method file's hash ties the record to the exact file that was read, so a
            /// check comparing the two cannot be satisfied by a record left over from a different
            /// method file.
            ///
            /// A failure to write it is reported and never stops the run: this describes the run,
            /// it does not perform it.
            ///
            /// <paramref name="targetPath"/>, when given, replaces the file beside the method file,
            /// and its folder is created; only the validate command gives one. Returns the file
            /// written, or null.
            /// </remarks>
            private string? WriteRecord(string filepath, string? targetPath) {
                try {
                    var record = new Dictionary<string, object> {
                        ["schema"] = "msdial-method-file-keys.v1",
                        ["method_file"] = Path.GetFileName(filepath),
                        ["method_file_sha256"] = FileDigest(filepath),
                        ["read_at"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
                        ["applied"] = _applied,
                        ["unrecognised"] = _unrecognised,
                        ["unusable"] = _unusable,
                        ["blank"] = _blank,
                        ["repeated"] = Repeated.ToList(),
                        // Added after the lists above; a reader that addresses them by name is unaffected.
                        ["not_applicable"] = _notApplicable.Select(entry => entry.Key).ToList(),
                        ["overridden"] = _overridden,
                    };
                    var target = targetPath;
                    if (target is null) {
                        var directory = Path.GetDirectoryName(Path.GetFullPath(filepath));
                        if (string.IsNullOrEmpty(directory)) {
                            return null;
                        }
                        target = Path.Combine(directory, Path.GetFileNameWithoutExtension(filepath) + ".keys.json");
                    }
                    else if (Path.GetDirectoryName(Path.GetFullPath(target)) is { Length: > 0 } targetDirectory) {
                        Directory.CreateDirectory(targetDirectory);
                    }
                    File.WriteAllText(target, JsonConvert.SerializeObject(record, Formatting.Indented), new UTF8Encoding(false));
                    return target;
                }
                catch (Exception error) {
                    Console.WriteLine($"Method file key record could not be written: {error.Message}");
                    return null;
                }
            }

            private static string FileDigest(string filepath) {
                try {
                    using (var stream = File.OpenRead(filepath))
                    using (var sha = System.Security.Cryptography.SHA256.Create()) {
                        var hash = sha.ComputeHash(stream);
                        var text = new StringBuilder(hash.Length * 2);
                        foreach (var octet in hash) {
                            text.Append(octet.ToString("x2", CultureInfo.InvariantCulture));
                        }
                        return text.ToString();
                    }
                }
                catch (Exception) {
                    return string.Empty;
                }
            }

            /// <summary>
            /// Write the key record, say on the console what it holds, and refuse the run when the
            /// file's lines contradict each other.
            /// </summary>
            /// <remarks>
            /// <paramref name="record"/> is null for a processing command, whose record goes beside
            /// the method file. The validate command passes one: the record is written only to the
            /// file it names, if any, and its lists are copied into it before anything is refused,
            /// so validate can summarise a file the run would refuse.
            /// </remarks>
            public void Report(string filepath, MethodFileKeyRecord? record = null) {
                if (record?.IsDeferredRun == true) {
                    record.DeferWrite(() => WriteRecord(filepath, null));
                }
                var written = record is null ? WriteRecord(filepath, null)
                    : record.Path is { } requested ? WriteRecord(filepath, requested)
                    : null;
                record?.Fill(
                    written,
                    _applied.ToList(),
                    _unrecognised.ToList(),
                    _unusable.ToList(),
                    _blank.ToList(),
                    _notApplicable.Select(entry => entry.Key).ToList(),
                    _occurrenceOrder.Where(occurrences => occurrences.Count > 1).Select(occurrences => occurrences.Key).ToList(),
                    _overridden.Select(overridden => $"{overridden["key"]}: {overridden["reason"]}").ToList());
                var name = Path.GetFileName(filepath);
                // Where the names are listed: the record, or, when validate wrote none, its summary.
                var recordName = record is null || record.IsDeferredRun ? $"'{Path.GetFileNameWithoutExtension(filepath)}.keys.json'"
                    : written is not null ? $"'{Path.GetFileName(written)}'"
                    : "the summary below";
                if (_unrecognised.Count > 5) {
                    Console.WriteLine($"Method file '{name}': {_unrecognised.Count} parameter(s) had NO EFFECT in this mode. See {recordName} for every key and check whether the Console controls that setting elsewhere.");
                }
                else if (_unrecognised.Count > 0) {
                    foreach (var key in _unrecognised) {
                        Console.WriteLine($"Method file '{name}': the parameter '{key}' was not recognised and had NO EFFECT. The built-in default was used instead.");
                    }
                    Console.WriteLine($"Method file '{name}': {_unrecognised.Count} parameter(s) had no effect. Check the spelling against the template for this mode.");
                }
                foreach (var entry in _unusable) {
                    Console.WriteLine($"Method file '{name}': the value of '{entry}' could not be read and had NO EFFECT. The built-in default was used instead.");
                }
                if (_unusable.Count > 0) {
                    Console.WriteLine($"Method file '{name}': {_unusable.Count} parameter(s) named a value this reader cannot parse. The run did NOT use them.");
                }
                if (_blank.Count > 5) {
                    Console.WriteLine($"Method file '{name}': {_blank.Count} parameter(s) were left blank; their defaults apply. See {recordName} for the names.");
                }
                else if (_blank.Count > 0) {
                    Console.WriteLine($"Method file '{name}': left blank, so the default applies: {string.Join(", ", _blank)}");
                }
                foreach (var repeated in _occurrenceOrder.Where(occurrences => occurrences.Count > 1)) {
                    var used = repeated.Overridden
                        ? "the run uses none of them, as reported below"
                        : repeated.Used is null
                            ? "no line was applied"
                            : $"the last line applied was used: '{repeated.Used}'";
                    Console.WriteLine($"Method file '{name}': the parameter '{repeated.Key}' is written on {repeated.Count} lines; {used}.");
                }
                foreach (var (key, _) in _notApplicable) {
                    Console.WriteLine(IsAcquisitionTypeKey(key)
                        ? $"Method file '{name}': '{key}' had NO EFFECT. A method file does not set the acquisition type: give it for each file in the analysis-files CSV (acquisition_type: DDA, SWATH or AIF), or with --acquisitiontype for a raw-data folder."
                        : $"Method file '{name}': '{key}' belongs to the automatic alignment RT correction, which only LC-MS runs have; it had NO EFFECT in this mode.");
                }
                foreach (var overridden in _overridden) {
                    Console.WriteLine($"Method file '{name}': '{overridden["key"]}: {overridden["value"]}' is not used: {overridden["reason"]}.");
                }
                // Last, so the record and every other finding above are already out when this refuses the run.
                var blankFilteringConflict = BlankFilteringConflict(Used);
                if (blankFilteringConflict != null) {
                    throw new FormatException($"Method file '{name}': {blankFilteringConflict}");
                }
                // A preview stops before anything is saved beside the raw data. A mode without the
                // correction has no preview to stop at, and running in full instead would do
                // exactly what the person asked it not to do yet.
                var preview = _notApplicable.LastOrDefault(entry => string.Equals(entry.Key, AutomaticRtCorrectionPreviewOnlyKey, StringComparison.OrdinalIgnoreCase));
                if (preview.Key is not null && !string.Equals(preview.Value.Trim(), "false", StringComparison.OrdinalIgnoreCase)) {
                    throw new FormatException($"Method file '{name}': '{preview.Key}: {preview.Value}' asks for an automatic alignment RT correction preview, which only LC-MS runs have; the run is refused rather than run in full.");
                }
            }

            /// <summary>
            /// The last value a reader accepted for this key, or null when no line of it was applied.
            /// </summary>
            private string? Used(string key) {
                return _occurrences.TryGetValue(key, out var occurrences) ? occurrences.Used : null;
            }
        }

        private const string GcmsMs1AlignmentToleranceKey = "MS1 tolerance for alignment";
        private const string GcmsMs1AlignmentFactorKey = "MS1 factor for alignment";

        // Read for every method type, but only LC-MS and GC-MS alignment use it.
        private const string RefMatchedPeaksOnlyAlignmentKey = "Use reference matched peaks only for alignment";
        private const string RefMatchedPeaksOnlyAlignmentNotRead = "only LC-MS and GC-MS alignment reads it; this alignment joins every peak";

        public static MsdialGcmsParameter ReadForGcms(string filepath) =>
            ReadAnalysisParameter(filepath, path => ReadGcmsMethodFile(path, null), out _);

        /// <summary>
        /// As <see cref="ReadForGcms(string)"/>, with the key record written and summarised as
        /// <paramref name="record"/> asks (see <see cref="MethodFileKeyRecord"/>).
        /// </summary>
        internal static MsdialGcmsParameter ReadForGcms(string filepath, MethodFileKeyRecord? record) =>
            ReadAnalysisParameter(filepath, path => ReadGcmsMethodFile(path, record), out _);

        private static MsdialGcmsParameter ReadGcmsMethodFile(string filepath, MethodFileKeyRecord? record) {

            var param = new MsdialGcmsParameter { IsExportedAsMzTabM = true };
            var keys = new MethodFileKeys();
            using (var sr = new StreamReader(filepath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                while (sr.Peek() > -1)
                {
                    ReadFieldValues(sr.ReadLine(), out string method, out string value, out bool isReadable);
                    if (isReadable) {
                        // A generic spectrum similarity line is checked and recorded, never assigned, and reported below.
                        keys.Read(method, value, () => IsGcmsLegacySpectrumSimilarityKey(param, method)
                            ? Number(value, _ => { })
                            : Either(ReadCommonParameter(param, method, value),
                                () => Either(ReadModeParameter(param, method, value),
                                    () => Either(GcmsAlignmentExportLine(param, method, value),
                                        () => AutomaticRtCorrectionLineOutsideLcms(method)))));
                    }
                }
            }
            // GC-MS alignment compares EI spectra by "EI similarity tolerance / factor for GC-MS alignment"
            // (GcmsPeakJoiner). It applies neither the generic spectrum similarity keys, which every MS-DIAL 5 release
            // wrote into parameter files without applying them to GC-MS, nor the MS1 alignment settings, which the
            // releases' GC-MS alignment read as its threshold and weight. The MS1 tolerance is still the m/z tolerance
            // of isotope label tracking, when that is on.
            // The report names the GC-MS key's value when the file set it, and otherwise asks for that key and gives
            // the value the run uses.
            var alignment = param.AlignmentBaseParam;
            string NotUsedReason(string key, float used) {
                var value = used.ToString(CultureInfo.InvariantCulture);
                return keys.WasApplied(GcmsEiSimilarityKeyReplacing(key))
                    ? GcmsLegacyEiSimilarityReason(key, value)
                    : $"{GcmsLegacyEiSimilarityReason(key, null)} ({value} in this run)";
            }
            keys.Override(MethodParameterKeys.SpectrumSimilarityToleranceForAlignment,
                NotUsedReason(MethodParameterKeys.SpectrumSimilarityToleranceForAlignment, alignment.SpectrumSimilarityAlignmentTolerance));
            keys.Override(MethodParameterKeys.SpectrumSimilarityFactorForAlignment,
                NotUsedReason(MethodParameterKeys.SpectrumSimilarityFactorForAlignment, alignment.SpectrumSimilarityAlignmentFactor));
            if (!param.TrackingIsotopeLabels) {
                keys.Override(GcmsMs1AlignmentToleranceKey,
                    NotUsedReason(GcmsMs1AlignmentToleranceKey, alignment.SpectrumSimilarityAlignmentTolerance));
            }
            keys.Override(GcmsMs1AlignmentFactorKey,
                NotUsedReason(GcmsMs1AlignmentFactorKey, alignment.SpectrumSimilarityAlignmentFactor));
            keys.Report(filepath, record);
            if (param.AccuracyType == AccuracyType.IsNominal) {
                param.MassSliceWidth = 0.5F;
                param.CentroidMs1Tolerance = 0.5F;
            }
            ResolveGcmsFilePaths(param, filepath);
            
            return param;
        }

        public static MsdialLcmsParameter ReadForLcmsParameter(string filepath) {
            return ReadForLcmsParameter(filepath, out _);
        }

        /// <summary>
        /// As <see cref="ReadForLcmsParameter(string)"/>, and the keys, as written, whose values
        /// could not be read: each kept its built-in default. LcmsProcess refuses a run in which
        /// one of them is a setting of the automatic alignment RT correction it runs (see
        /// <see cref="IsAutomaticRtCorrectionKey(string)"/>).
        /// </summary>
        public static MsdialLcmsParameter ReadForLcmsParameter(string filepath, out IReadOnlyList<string> unusableKeys) =>
            ReadForLcmsParameter(filepath, out unusableKeys, out _);

        internal static MsdialLcmsParameter ReadForLcmsParameter(string filepath, out IReadOnlyList<string> unusableKeys, out string? textMethodFile, MethodFileKeyRecord? record = null) {
            IReadOnlyList<string> invalid = Array.Empty<string>();
            var parameter = ReadAnalysisParameter(filepath, path => ReadLcmsMethodFile(path, out invalid, record), out textMethodFile);
            unusableKeys = invalid;
            return parameter;
        }

        private static MsdialLcmsParameter ReadLcmsMethodFile(string filepath, out IReadOnlyList<string> unusableKeys, MethodFileKeyRecord? record) {

            var param = new MsdialLcmsParameter { IsExportedAsMzTabM = true };
            var keys = new MethodFileKeys();
            using (var sr = new StreamReader(filepath, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    ReadFieldValues(sr.ReadLine(), out string method, out string value, out bool isReadable);
                    if (isReadable) {
                        keys.Read(method, value, () => Either(ReadCommonParameter(param, method, value),
                            () => Either(ReadModeParameter(param, method, value),
                                () => ReadLcmsConsoleParameter(param, method, value))));
                    }
                }
            }
            ApplyGeneratedLipidLbmDefaults(param, keys);
            if (param.AlignmentBaseParam.AutomaticRtCorrection.Execute) {
                // LcmsProcess aligns on the correction's reference file, whatever this key says:
                // the corrected RTs are that file's axis. The record says so rather than listing
                // the key as applied.
                keys.Override(AlignmentReferenceFileIdKey, "the alignment uses the automatic RT correction's reference file, whose RT axis the corrected RTs are on");
            }
            unusableKeys = keys.UnusableKeys;
            keys.Report(filepath, record);
            ResolveFilePaths(param, filepath);
            return param;
        }

        /// <summary>
        /// Give the LBM annotator the GUI's spectrum cut-offs for EAD, OAD and EID where the method
        /// file does not set them.
        /// </summary>
        /// <remarks>
        /// In these modes the LBM match is the gate to the generated lipid library: only a peak the
        /// LBM library reference-matches is expanded into chain and double-bond positions. The GUI
        /// therefore gives the LBM annotator much lower spectrum cut-offs for these collision types
        /// (LcmsMspAnnotatorSettingModel) than the built-in search parameter has, which was written
        /// for a CID spectrum against an acquired library. Without this the Console would pass far
        /// fewer peaks to the generated library than the GUI does from the same data.
        ///
        /// Only the keys the method file leaves unset change, and it is decided after the whole
        /// file is read, so the order of "Collision type", "Target omics" and the cut-off lines
        /// does not matter. What changed is said on the console.
        /// </remarks>
        private static void ApplyGeneratedLipidLbmDefaults(ParameterBase param, MethodFileKeys keys) {
            if (GeneratedLipidLibrary.SourceFor(param) is null) {
                return;
            }
            var lbm = param.LbmSearchParam;
            var changed = new List<string>();
            void Default(string name, Action apply, params string[] methodKeys) {
                if (!keys.WasApplied(methodKeys)) {
                    apply();
                    changed.Add(name);
                }
            }
            Default("weighted dot product cutoff 0.05", () => lbm.WeightedDotProductCutOff = 0.05F,
                "weighted dot product cutoff for lbm-based annotation", "square root of weighted dot product cutoff for lbm-based annotation");
            Default("simple dot product cutoff 0.05", () => lbm.SimpleDotProductCutOff = 0.05F,
                "simple dot product cutoff for lbm-based annotation", "square root of simple dot product cutoff for lbm-based annotation");
            Default("reverse dot product cutoff 0.05", () => lbm.ReverseDotProductCutOff = 0.05F,
                "reverse dot product cutoff for lbm-based annotation", "square root of reverse dot product cutoff for lbm-based annotation");
            Default("matched peaks percentage cutoff 0", () => lbm.MatchedPeaksPercentageCutOff = 0F,
                "matched peaks percentage cutoff for lbm-based annotation");
            Default("minimum spectrum match 1", () => lbm.MinimumSpectrumMatch = 1F,
                "minimum spectrum match for lbm-based annotation");
            if (changed.Count > 0) {
                Console.WriteLine($"LBM-based annotation for collision type {param.CollistionType}: using the GUI defaults for the keys the method file does not set ({string.Join(", ", changed)}).");
            }
        }

        /// <summary>
        /// Say what the settings only an LC-MS run uses would do with one line.
        /// </summary>
        /// <remarks>
        /// LcmsProcess reads seven settings with readers of their own, and calls them after
        /// ReadForLcmsParameter has already written the key record. The record knew only
        /// ReadCommonParameter, so it listed those keys as unrecognised with NO EFFECT while they
        /// governed the run. A repository run's record put "MSP annotator settings file path",
        /// "LBM annotator priority" and "Alignment light mode" among its twenty-nine keys with no
        /// effect, and the audits that trust the record were told the opposite of what happened.
        ///
        /// This asks the same line readers the side readers use, so the record cannot disagree
        /// with the run: a value the side reader takes is applied, and a value it passes over --
        /// "yes" for a switch, "2.0" for a priority -- is unusable, because the run used the
        /// default. For those seven nothing is assigned here, so which keys take effect is
        /// unchanged. A new setting LcmsProcess reads for itself belongs in this list.
        ///
        /// The lipid RT check keys are here for the same reason, and are the exception to "nothing
        /// is assigned": their setting lives on the parameter, which is assigned here, in the
        /// same pass. They are LC-MS keys rather than common ones because only LC-MS processing
        /// runs the check (hooks A and B), and a key read by every mode would be recorded as
        /// applied in a GC-MS run that never uses it. The automatic alignment RT correction's keys
        /// are here for that reason too, and are assigned here as well.
        ///
        /// Only the LC-MS reader asks. No other mode calls these readers, so in a GC-MS, DIMS,
        /// IMMS or LC-IM-MS method file the same keys really have no effect and are still
        /// reported as unrecognised, except the automatic RT correction's, which those modes
        /// record as not applicable.
        /// </remarks>
        private static MethodKeyOutcome ReadLcmsConsoleParameter(MsdialLcmsParameter param, string method, string value) {
            foreach (var line in LcmsConsoleLines) {
                var outcome = line(param, method, value);
                if (!outcome.IsUnknownKey) {
                    return outcome;
                }
            }
            return MethodKeyOutcome.UnknownKey;
        }

        private const string AutomaticRtCorrectionPreviewOnlyKey = "Automatic RT correction preview only";
        private const string AlignmentReferenceFileIdKey = "Alignment reference file ID";

        // Every key of the automatic alignment RT correction, lower case. Only LC-MS reads them.
        private static readonly HashSet<string> AutomaticRtCorrectionKeys = new HashSet<string>(StringComparer.Ordinal) {
            "execute automatic rt correction for alignment",
            "automatic rt correction reference file id",
            "automatic rt correction rt bin width",
            "automatic rt correction match rt tolerance",
            "automatic rt correction minimum anchors",
            "automatic rt correction maximum anchors",
            "automatic rt correction minimum sample coverage",
            "automatic rt correction intensity quantile",
            "automatic rt correction maximum peak width quantile",
            "automatic rt correction minimum signal to noise",
            "automatic rt correction minimum gaussian similarity",
            "automatic rt correction minimum ideal slope",
            "automatic rt correction outlier mad threshold",
            "automatic rt correction reference centrality weight",
            "automatic rt correction interpolate blanks by analytical order",
            "automatic rt correction local support rt window",
            "automatic rt correction anchor mode",
            "automatic rt correction anchor library file path",
            "automatic rt correction anchor peak selection mode",
            "automatic rt correction anchor peak selection rt weight",
            "automatic rt correction preview only",
        };

        /// <summary>
        /// Whether <paramref name="key"/>, in any letter case, is a setting of the automatic
        /// alignment RT correction, its preview switch included.
        /// </summary>
        public static bool IsAutomaticRtCorrectionKey(string key) {
            return key is not null && AutomaticRtCorrectionKeys.Contains(key.Trim().ToLowerInvariant());
        }

        /// <summary>
        /// Outside LC-MS, an automatic alignment RT correction key is not applicable: it is
        /// recorded as such, not as applied, and not as a misspelling. A preview asked for there
        /// refuses the run (see MethodFileKeys.Report).
        /// </summary>
        private static MethodKeyOutcome AutomaticRtCorrectionLineOutsideLcms(string method) {
            return IsAutomaticRtCorrectionKey(method) ? MethodKeyOutcome.NotApplicable : MethodKeyOutcome.UnknownKey;
        }

        private static readonly Func<MsdialLcmsParameter, string, string, MethodKeyOutcome>[] LcmsConsoleLines = {
            (param, method, value) => MspAnnotatorSettingsFilePathLine(method, value, _ => { }),
            (param, method, value) => TextAnnotatorSettingsFilePathLine(method, value, _ => { }),
            (param, method, value) => LbmAnnotatorPriorityLine(method, value, _ => { }),
            (param, method, value) => AlignmentLightModeLine(method, value, _ => { }),
            (param, method, value) => DetailedAlignmentProvenanceLine(method, value, _ => { }),
            (param, method, value) => AnnotationCandidateExportLine(method, value, _ => { }),
            (param, method, value) => AutomaticRtCorrectionPreviewOnlyLine(method, value, _ => { }),
            (param, method, value) => Ms2MassAccuracyPreviewOnlyLine(method, value, _ => { }),
            (param, method, value) => AnnotationMassAccuracyPreviewOnlyLine(method, value, _ => { }),
            (param, method, value) => AnnotationMassAccuracySearchWindowLine(method, value, _ => { }),
            (param, method, value) => LipidRtCheckLine(param.LipidRtCheckParam, method, value),
            (param, method, value) => GeneratedLipidAnnotatorLine(method, value, new GeneratedLipidAnnotatorSetting()),
        };

        /// <summary>
        /// The lipid retention-time order check's settings (SPEC section 11 with the addendum's
        /// defaults).
        /// </summary>
        /// <remarks>
        /// "Lipid RT check" takes Auto, True or False. Auto is the default and runs the check when
        /// Target omics is Lipidomics; True does not make it run for another target omics, because
        /// the rules are lipid retention rules, so only False changes anything. The choices take
        /// the names of their values in any letter case, and nothing else: a number is refused
        /// rather than read as the value it happens to index.
        /// </remarks>
        private static MethodKeyOutcome LipidRtCheckLine(LipidRtCheckParameter target, string method, string value) {
            switch (method.ToLowerInvariant()) {
                case "lipid rt check":
                    if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase)) {
                        return Apply<bool?>(null, v => target.IsEnabled = v);
                    }
                    return TrueOrFalse(value, v => target.IsEnabled = v);
                case "lipid rt check operating point":
                    return Named<LipidRtOperatingPoint>(value, v => target.OperatingPoint = v);
                case "lipid rt check chromatography":
                    return Named<LipidRtChromatography>(value, v => target.Chromatography = v);
                case "lipid rt check plausibility profile":
                    return Named<LipidRtPlausibilityProfileKind>(value, v => target.PlausibilityProfile = v);
                case "lipid rt check class-level matches":
                    return Named<LipidRtClassLevelPolicy>(value, v => target.ClassLevelPolicy = v);
                case "lipid rt check minor duplicates":
                    return Named<LipidRtMinorDuplicatePolicy>(value, v => target.MinorDuplicatePolicy = v);
                case "lipid rt check secondary-only features":
                    return Named<LipidRtSecondaryOnlyPolicy>(value, v => target.SecondaryOnlyPolicy = v);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        /// <summary>
        /// Read a setting from the last line its line reader takes.
        /// </summary>
        /// <remarks>
        /// THE LAST USABLE LINE WINS, as it does in the main readers. These readers used to stop
        /// at the first usable line, so a key written twice meant the later value for every
        /// setting ReadCommonParameter reads and the earlier value for these six, while the key
        /// record said both lines had been applied. One rule for the whole file ends that.
        ///
        /// A blank value is skipped, as the main readers skip it: "Msp file path:" does not clear
        /// a path an earlier line set, and neither does a blank settings-file path here. A value
        /// the line reader cannot use is skipped too, so it leaves the earlier value in place,
        /// exactly as an unparseable number leaves a main-reader parameter alone.
        /// </remarks>
        private static T ReadLast<T>(string? filepath, T fallback, Func<string, string, Action<T>, MethodKeyOutcome> line) {
            if (filepath is null) {
                return fallback;
            }

            var result = fallback;
            using (var sr = new StreamReader(filepath, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    ReadFieldValues(sr.ReadLine(), out string method, out string value, out bool isReadable);
                    if (!isReadable || value.IsEmptyOrNull()) {
                        continue;
                    }
                    var read = fallback;
                    if (line(method, value, v => read = v).IsApplied) {
                        result = read;
                    }
                }
            }
            return result;
        }

        public static List<MspAnnotatorSetting> ReadMspAnnotatorSettings(string? filepath, ParameterBase param) {
            var settingsFilePath = MspAnnotatorSettingsFile(filepath);
            if (settingsFilePath is null) {
                return new List<MspAnnotatorSetting>();
            }
            return ReadMspAnnotatorSettingsTable(settingsFilePath, param);
        }

        public static List<TextAnnotatorSetting> ReadTextAnnotatorSettings(string? filepath, ParameterBase param) {
            var settingsFilePath = TextAnnotatorSettingsFile(filepath);
            if (settingsFilePath is null) {
                return new List<TextAnnotatorSetting>();
            }
            return ReadTextAnnotatorSettingsTable(settingsFilePath, param);
        }

        /// <summary>
        /// The MSP annotator settings table the method file names, relative paths taken from the
        /// method file's folder; null when it names none.
        /// </summary>
        internal static string? MspAnnotatorSettingsFile(string? filepath) {
            return AnnotatorSettingsFile(filepath, ReadMspAnnotatorSettingsFilePath(filepath));
        }

        /// <summary>
        /// The text annotator settings table the method file names, as <see cref="MspAnnotatorSettingsFile"/>.
        /// </summary>
        internal static string? TextAnnotatorSettingsFile(string? filepath) {
            return AnnotatorSettingsFile(filepath, ReadTextAnnotatorSettingsFilePath(filepath));
        }

        private static string? AnnotatorSettingsFile(string? filepath, string settingsFilePath) {
            if (settingsFilePath.IsEmptyOrNull()) {
                return null;
            }
            if (!Path.IsPathRooted(settingsFilePath)) {
                var baseDirectory = Path.GetDirectoryName(filepath) ?? string.Empty;
                settingsFilePath = Path.Combine(baseDirectory, settingsFilePath);
            }
            return settingsFilePath;
        }

        public static bool ReadAlignmentLightMode(string? filepath) {
            return ReadLast(filepath, false, AlignmentLightModeLine);
        }

        public static int ReadLbmAnnotatorPriority(string? filepath) {
            return ReadLast(filepath, 1, LbmAnnotatorPriorityLine);
        }

        public static bool ReadDetailedAlignmentProvenance(string? filepath) {
            return ReadLast(filepath, false, DetailedAlignmentProvenanceLine);
        }

        public static bool ReadAnnotationCandidateExport(string? filepath) {
            return ReadLast(filepath, false, AnnotationCandidateExportLine);
        }

        /// <summary>
        /// Whether the run stops once the automatic alignment RT correction has chosen its anchors
        /// and written its audit, for a person to review them before the run that aligns.
        /// </summary>
        public static bool ReadAutomaticRtCorrectionPreviewOnly(string? filepath) {
            return ReadAutomaticRtCorrectionPreviewOnly(filepath, out _);
        }

        /// <summary>
        /// As <see cref="ReadAutomaticRtCorrectionPreviewOnly(string)"/>, and the value of the last
        /// line that says neither True nor False, or null. LcmsProcess refuses such a line rather
        /// than read it as False, as every other setting would be: this switch is what keeps a
        /// preview from becoming a production run.
        /// </summary>
        public static bool ReadAutomaticRtCorrectionPreviewOnly(string? filepath, out string? unusableValue) {
            if (filepath is null) {
                unusableValue = null;
                return false;
            }

            string? unusable = null;
            var result = false;
            using (var sr = new StreamReader(filepath, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    ReadFieldValues(sr.ReadLine(), out string method, out string value, out bool isReadable);
                    if (!isReadable || value.IsEmptyOrNull()) {
                        continue;
                    }
                    var read = false;
                    var outcome = AutomaticRtCorrectionPreviewOnlyLine(method, value, v => read = v);
                    if (outcome.IsApplied) {
                        result = read;
                    }
                    else if (outcome.IsUnusableValue) {
                        unusable = value;
                    }
                }
            }
            unusableValue = unusable;
            return result;
        }

        /// <summary>
        /// Whether the run stops once every file's peaks are picked and their product-ion scans' m/z measured against
        /// the MS1 survey (the MS2 mass accuracy report), without deconvolution, annotation or alignment, and the value
        /// of the last line that says neither True nor False, or null. LcmsProcess refuses such a line, as it refuses an
        /// unusable automatic RT correction preview switch: read as False, it would turn the quick look someone asked
        /// for into a full run.
        /// </summary>
        public static bool ReadMs2MassAccuracyPreviewOnly(string? filepath, out string? unusableValue) {
            return ReadLastSwitch(filepath, Ms2MassAccuracyPreviewOnlyLine, out unusableValue);
        }

        /// <summary>
        /// Whether the run stops once every file's features are deconvoluted, annotated once more with wide m/z windows
        /// and their m/z measured against the theoretical m/z of what they matched (the annotation mass accuracy
        /// report), and the value of the last line that says neither True nor False, or null. LcmsProcess refuses such a
        /// line, as it refuses the other preview switches.
        /// </summary>
        public static bool ReadAnnotationMassAccuracyPreviewOnly(string? filepath, out string? unusableValue) {
            return ReadLastSwitch(filepath, AnnotationMassAccuracyPreviewOnlyLine, out unusableValue);
        }

        /// <summary>
        /// The half width, in ppm, of the m/z windows of the annotation mass accuracy preview (default
        /// <see cref="AnnotationCalibrantCollector.DefaultSearchPpm"/>), and the value of the last line that is not a
        /// positive number, or null.
        /// </summary>
        public static double ReadAnnotationMassAccuracySearchWindow(string? filepath, out string? unusableValue) {
            return ReadLastNumber(filepath, AnnotationCalibrantCollector.DefaultSearchPpm, AnnotationMassAccuracySearchWindowLine, out unusableValue);
        }

        /// <summary>
        /// Whether each file's m/z are recalibrated before its peaks are picked for good: a first, permissive annotation
        /// measures its MS1 and MS2 error, a model of each is chosen and judged, and a model worth applying is recorded
        /// with the file and taken out of its spectra wherever they are read. False by default. The value of the last
        /// line that says neither True nor False, or null, is returned too: LcmsProcess refuses it, since either reading
        /// would run another analysis than the one asked for.
        /// </summary>
        public static bool ReadMassRecalibration(string? filepath, out string? unusableValue) {
            return ReadLastSwitch(filepath, MassRecalibrationLine, out unusableValue);
        }

        /// <summary>
        /// The half width, in ppm, of the m/z windows of the recalibration's first annotation (default
        /// <see cref="AnnotationCalibrantCollector.DefaultSearchPpm"/>), and the value of the last line that is not a
        /// positive number, or null.
        /// </summary>
        public static double ReadMassRecalibrationSearchWindow(string? filepath, out string? unusableValue) {
            return ReadLastNumber(filepath, AnnotationCalibrantCollector.DefaultSearchPpm, MassRecalibrationSearchWindowLine, out unusableValue);
        }

        /// <summary>
        /// The smallest modelled error, in ppm, that the recalibration applies (default
        /// <see cref="MassCalibrationDecision.DefaultMinimumCorrectionPpm"/>), and the value of the last line that is
        /// not a number of ppm of zero or more, or null.
        /// </summary>
        public static double ReadMassRecalibrationMinimumCorrection(string? filepath, out string? unusableValue) {
            return ReadLastNumber(filepath, MassCalibrationDecision.DefaultMinimumCorrectionPpm, MassRecalibrationMinimumCorrectionLine, out unusableValue);
        }

        private static double ReadLastNumber(string? filepath, double defaultValue, Func<string, string, Action<double>, MethodKeyOutcome> line, out string? unusableValue) {
            if (filepath is null) {
                unusableValue = null;
                return defaultValue;
            }

            string? unusable = null;
            var result = defaultValue;
            using (var sr = new StreamReader(filepath, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    ReadFieldValues(sr.ReadLine(), out string method, out string value, out bool isReadable);
                    if (!isReadable || value.IsEmptyOrNull()) {
                        continue;
                    }
                    var read = result;
                    var outcome = line(method, value, v => read = v);
                    if (outcome.IsApplied) {
                        result = read;
                    }
                    else if (outcome.IsUnusableValue) {
                        unusable = value;
                    }
                }
            }
            unusableValue = unusable;
            return result;
        }

        private static bool ReadLastSwitch(string? filepath, Func<string, string, Action<bool>, MethodKeyOutcome> line, out string? unusableValue) {
            if (filepath is null) {
                unusableValue = null;
                return false;
            }

            string? unusable = null;
            var result = false;
            using (var sr = new StreamReader(filepath, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    ReadFieldValues(sr.ReadLine(), out string method, out string value, out bool isReadable);
                    if (!isReadable || value.IsEmptyOrNull()) {
                        continue;
                    }
                    var read = false;
                    var outcome = line(method, value, v => read = v);
                    if (outcome.IsApplied) {
                        result = read;
                    }
                    else if (outcome.IsUnusableValue) {
                        unusable = value;
                    }
                }
            }
            unusableValue = unusable;
            return result;
        }

        /// <summary>
        /// Read how the in silico lipid library for EAD, OAD and EID spectra is built and searched.
        /// </summary>
        /// <remarks>
        /// Several keys share one setting object, so this cannot be ReadLast, but it keeps
        /// ReadLast's rules: the last usable line of each key wins, and a blank or unusable line
        /// leaves the earlier value in place.
        /// </remarks>
        public static GeneratedLipidAnnotatorSetting ReadGeneratedLipidAnnotatorSetting(string? filepath) {
            if (filepath is null) {
                return new GeneratedLipidAnnotatorSetting { Enabled = false };
            }

            var setting = new GeneratedLipidAnnotatorSetting();
            using (var sr = new StreamReader(filepath, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    ReadFieldValues(sr.ReadLine(), out string method, out string value, out bool isReadable);
                    if (!isReadable || value.IsEmptyOrNull()) {
                        continue;
                    }
                    GeneratedLipidAnnotatorLine(method, value, setting);
                }
            }
            return setting;
        }

        private static string ReadMspAnnotatorSettingsFilePath(string? filepath) {
            return ReadLast(filepath, string.Empty, MspAnnotatorSettingsFilePathLine);
        }

        private static string ReadTextAnnotatorSettingsFilePath(string? filepath) {
            return ReadLast(filepath, string.Empty, TextAnnotatorSettingsFilePathLine);
        }

        private static MethodKeyOutcome AlignmentLightModeLine(string method, string value, Action<bool> assign) {
            switch (method.ToLowerInvariant()) {
                case "alignment light mode":
                case "alignment light":
                case "console alignment light mode":
                    return TrueOrFalse(value, assign);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        private static MethodKeyOutcome LbmAnnotatorPriorityLine(string method, string value, Action<int> assign) {
            switch (method.ToLowerInvariant()) {
                case "lbm annotator priority":
                case "lbm annotation priority":
                    return int.TryParse(value, out var priority)
                        ? Apply(priority, assign)
                        : MethodKeyOutcome.UnusableValue;
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        private const string GcmsExportFolderKey = "Export folder path";

        /// <summary>
        /// The alignment matrices GcmsProcess writes beside the .mdalign, under the keys the GUI writes into a
        /// parameter text, so that a GUI GC-MS parameter file asks the Console for the same matrices. "Export folder
        /// path" names the folder they go to; blank, they go to the output folder.
        /// </summary>
        /// <remarks>
        /// GC-MS only. The LC-MS Console honours the same flags but has never read these keys, so an LC-MS method file
        /// that sets them still gets the defaults (a height matrix and its QA table) and lists them as unrecognised; reading
        /// them there would change what existing LC-MS runs write, and is left to a change of its own. The GC-MS Console
        /// does not normalize, and writes no spectra, GNPS or networking files, so those keys stay unrecognised here.
        /// </remarks>
        internal static MethodKeyOutcome GcmsAlignmentExportLine(ParameterBase param, string method, string value) {
            switch (method.Trim().ToLowerInvariant()) {
                case "export folder path": return Apply(value.Trim(), v => param.ExportFolderPath = v);
                case "height matrix export": return TrueOrFalse(value.Trim(), v => param.IsHeightMatrixExport = v);
                case "peak area matrix export": return TrueOrFalse(value.Trim(), v => param.IsPeakAreaMatrixExport = v);
                case "peak id matrix export": return TrueOrFalse(value.Trim(), v => param.IsPeakIdMatrixExport = v);
                case "retention time matrix export": return TrueOrFalse(value.Trim(), v => param.IsRetentionTimeMatrixExport = v);
                case "mass matrix export": return TrueOrFalse(value.Trim(), v => param.IsMassMatrixExport = v);
                case "sn matrix export": return TrueOrFalse(value.Trim(), v => param.IsSnMatrixExport = v);
                default: return MethodKeyOutcome.UnknownKey;
            }
        }

        private static MethodKeyOutcome DetailedAlignmentProvenanceLine(string method, string value, Action<bool> assign) {
            switch (method.ToLowerInvariant()) {
                case "detailed alignment provenance":
                case "export detailed alignment provenance":
                    return TrueOrFalse(value, assign);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        private static MethodKeyOutcome AnnotationCandidateExportLine(string method, string value, Action<bool> assign) {
            switch (method.ToLowerInvariant()) {
                case "annotation candidates":
                case "export annotation candidates":
                    return TrueOrFalse(value, assign);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        private static MethodKeyOutcome GeneratedLipidAnnotatorLine(string method, string value, GeneratedLipidAnnotatorSetting setting) {
            var search = setting.SearchParameter;
            switch (method.ToLowerInvariant()) {
                case "use generated lipid library":
                case "generated lipid annotation":
                    return TrueOrFalse(value, v => setting.Enabled = v);
                case "generated lipid annotator priority":
                case "generated lipid annotation priority":
                    return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var priority)
                        ? Apply(priority, v => setting.Priority = v)
                        : MethodKeyOutcome.UnusableValue;
                case "ms1 tolerance for generated lipid annotation": return Number(value, v => search.Ms1Tolerance = (float)v);
                case "ms2 tolerance for generated lipid annotation": return Number(value, v => search.Ms2Tolerance = (float)v);
                case "mass range begin for generated lipid annotation": return Number(value, v => search.MassRangeBegin = (float)v);
                case "mass range end for generated lipid annotation": return Number(value, v => search.MassRangeEnd = (float)v);
                // Percent of the base peak, as for the MSP and LBM keys.
                case "relative amplitude cutoff for generated lipid annotation": return Number(value, v => search.RelativeAmpCutoff = (float)(v / 100d));
                case "absolute amplitude cutoff for generated lipid annotation": return Number(value, v => search.AbsoluteAmpCutoff = (float)v);
                case "square root of weighted dot product cutoff for generated lipid annotation": return Number(value, v => search.WeightedDotProductCutOff = (float)v);
                case "square root of simple dot product cutoff for generated lipid annotation": return Number(value, v => search.SimpleDotProductCutOff = (float)v);
                case "square root of reverse dot product cutoff for generated lipid annotation": return Number(value, v => search.ReverseDotProductCutOff = (float)v);
                case "matched peaks percentage cutoff for generated lipid annotation": return Number(value, v => search.MatchedPeaksPercentageCutOff = (float)v);
                case "minimum spectrum match for generated lipid annotation": return Number(value, v => search.MinimumSpectrumMatch = (float)v);
                case "total score cutoff for generated lipid annotation": return Number(value, v => search.TotalScoreCutoff = (float)v);
                case "rt tolerance for generated lipid annotation": return Number(value, v => search.RtTolerance = (float)v);
                case "ccs tolerance for generated lipid annotation": return Number(value, v => search.CcsTolerance = (float)v);
                case "use retention information for generated lipid annotation scoring": return TrueOrFalse(value, v => search.IsUseTimeForAnnotationScoring = v);
                case "use retention information for generated lipid annotation filtering": return TrueOrFalse(value, v => search.IsUseTimeForAnnotationFiltering = v);
                case "use ccs for generated lipid annotation scoring": return TrueOrFalse(value, v => search.IsUseCcsForAnnotationScoring = v);
                case "use ccs for generated lipid annotation filtering": return TrueOrFalse(value, v => search.IsUseCcsForAnnotationFiltering = v);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        private static MethodKeyOutcome AutomaticRtCorrectionPreviewOnlyLine(string method, string value, Action<bool> assign) {
            switch (method.ToLowerInvariant()) {
                case "automatic rt correction preview only":
                    return TrueOrFalse(value, assign);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        private static MethodKeyOutcome AnnotationMassAccuracyPreviewOnlyLine(string method, string value, Action<bool> assign) {
            switch (method.ToLowerInvariant()) {
                case "annotation mass accuracy preview only":
                    return TrueOrFalse(value, assign);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        private static MethodKeyOutcome AnnotationMassAccuracySearchWindowLine(string method, string value, Action<double> assign) {
            switch (method.ToLowerInvariant()) {
                case "annotation mass accuracy search window (ppm)":
                    return Number(value, ppm => {
                        if (!(ppm > 0d) || double.IsInfinity(ppm)) {
                            throw new ArgumentOutOfRangeException(nameof(value), ppm, "The search window must be a positive number of ppm.");
                        }
                        assign(ppm);
                    });
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        private static MethodKeyOutcome Ms2MassAccuracyPreviewOnlyLine(string method, string value, Action<bool> assign) {
            switch (method.ToLowerInvariant()) {
                case "ms2 mass accuracy preview only":
                    return TrueOrFalse(value, assign);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        // ReadLast skips a blank line before asking, so a blank path neither clears an earlier one
        // nor stops a later one from applying. The key record never asks about a blank value
        // either, because it lists it as blank first.
        private static MethodKeyOutcome MspAnnotatorSettingsFilePathLine(string method, string value, Action<string> assign) {
            switch (method.ToLowerInvariant()) {
                case "msp annotator settings file path":
                case "msp annotation settings file path":
                case "msp search settings file path":
                    return Apply(value, assign);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        private static MethodKeyOutcome TextAnnotatorSettingsFilePathLine(string method, string value, Action<string> assign) {
            switch (method.ToLowerInvariant()) {
                case "text annotator settings file path":
                case "text library annotator settings file path":
                case "text db annotator settings file path":
                case "text annotation settings file path":
                    return Apply(value, assign);
                default:
                    return MethodKeyOutcome.UnknownKey;
            }
        }

        private static List<string> ReadAnnotatorSettingsRows(string filepath) {
            var rows = new List<string>();
            using var reader = new StreamReader(filepath, Encoding.ASCII);
            while (reader.ReadLine() is string line) {
                if (line.Length > 0 && !line.TrimStart().StartsWith("#")) {
                    rows.Add(line);
                }
            }
            return rows;
        }

        private static List<MspAnnotatorSetting> ReadMspAnnotatorSettingsTable(string filepath, ParameterBase param) {
            if (!File.Exists(filepath)) {
                Console.WriteLine($"MSP annotator settings file was not found: {filepath}");
                return new List<MspAnnotatorSetting>();
            }

            var rows = ReadAnnotatorSettingsRows(filepath);
            if (rows.Count == 0) {
                return new List<MspAnnotatorSetting>();
            }

            var headers = rows[0].Split('\t').Select(NormalizeHeader).ToArray();
            var pathIndex = FindColumn(headers, "mspfilepath", "mspfile", "filepath", "path");
            if (pathIndex < 0) {
                Console.WriteLine("MSP annotator settings TSV requires a 'msp_file_path' column.");
                return new List<MspAnnotatorSetting>();
            }

            var settings = new List<MspAnnotatorSetting>();
            var usedAnnotatorIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var baseDirectory = Path.GetDirectoryName(filepath) ?? string.Empty;
            for (var i = 1; i < rows.Count; i++) {
                var fields = rows[i].Split('\t');
                var mspFilePath = GetField(fields, pathIndex);
                if (mspFilePath.IsEmptyOrNull()) {
                    continue;
                }
                if (!Path.IsPathRooted(mspFilePath)) {
                    mspFilePath = Path.Combine(baseDirectory, mspFilePath);
                }

                var settingIndex = settings.Count + 1;
                var annotatorId = GetField(fields, headers, "annotatorid", "id", "name");
                if (annotatorId.IsEmptyOrNull()) {
                    annotatorId = $"MspDB_{settingIndex}";
                }
                if (!usedAnnotatorIds.Add(annotatorId)) {
                    Console.WriteLine($"Duplicated MSP annotator_id was skipped: {annotatorId}");
                    continue;
                }

                var priority = settingIndex;
                var priorityText = GetField(fields, headers, "priority");
                if (!priorityText.IsEmptyOrNull() && int.TryParse(priorityText, out var parsedPriority)) {
                    priority = parsedPriority;
                }

                var searchParameter = new MsRefSearchParameterBase(param.MspSearchParam);
                ApplyMspSearchParameter(searchParameter, fields, headers);
                TargetOmics? targetOmics = null;
                var targetOmicsText = GetField(fields, headers, "targetomics", "annotationmode", "omics");
                if (!targetOmicsText.IsEmptyOrNull()) {
                    if (Enum.TryParse(targetOmicsText, true, out TargetOmics parsedTargetOmics)) {
                        targetOmics = parsedTargetOmics;
                    }
                    else {
                        Console.WriteLine($"Unknown target_omics '{targetOmicsText}' for MSP annotator '{annotatorId}'. The project Target omics setting will be used.");
                    }
                }
                var dataBaseSource = ReadLibraryKind(GetField(fields, headers, "librarykind", "librarytype", "spectrasource", "mspkind"), annotatorId);
                var allowsSuggestions = ReadSuggestions(GetField(fields, headers, "suggestions", "annotationsuggestions"), annotatorId, filepath);
                settings.Add(new MspAnnotatorSetting(annotatorId, mspFilePath, priority, searchParameter, targetOmics, dataBaseSource, allowsSuggestions));
                ReportEffectiveAnnotatorSettings("MSP", annotatorId, mspFilePath, priority, searchParameter);
                Console.WriteLine($"MSP annotator {annotatorId}: library kind {dataBaseSource}");
                Console.WriteLine($"MSP annotator {annotatorId}: {SuggestionsText(allowsSuggestions)}");
            }
            return settings;
        }

        /// <summary>
        /// Whether an MSP annotator may keep the candidates it did not accept, as suggestions.
        /// </summary>
        /// <remarks>
        /// Silence means yes, which is what every annotator did before the column existed, so an
        /// existing settings file runs unchanged. Anything other than true or false REFUSES THE RUN,
        /// unlike library_kind, where a typo falls back to the old meaning. The two failures are not
        /// alike: here the fallback is the very behaviour the column exists to switch off, so a
        /// misspelt "flase" would publish a suggestion from every record in the library's mass window
        /// while the settings file says there are none.
        /// </remarks>
        private static bool ReadSuggestions(string text, string annotatorId, string filepath) {
            if (text.IsEmptyOrNull()) {
                return true;
            }
            if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
            if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) {
                return false;
            }
            throw new FormatException(
                $"MSP annotator settings '{Path.GetFileName(filepath)}': suggestions '{text}' for MSP annotator '{annotatorId}' "
                + "is neither true nor false. Write true, false, or leave it blank for true.");
        }

        /// <summary>
        /// The run log's statement of an annotator's suggestion switch.
        /// </summary>
        /// <remarks>
        /// TWO WHOLE LITERALS ON PURPOSE. MS-DIAL Interactive learns whether a Console build can switch
        /// suggestions off by finding the text "annotation suggestions disabled" in the binary, so the
        /// phrase must reach the assembly as one string and not be assembled from parts.
        /// ConfigParserTests.TheConsoleAssemblyHoldsTheSuggestionsSwitchMarkerAsOneString reads the assembly for it.
        /// </remarks>
        private static string SuggestionsText(bool allowsSuggestions) {
            return allowsSuggestions ? "annotation suggestions enabled" : "annotation suggestions disabled";
        }

        private static List<TextAnnotatorSetting> ReadTextAnnotatorSettingsTable(string filepath, ParameterBase param) {
            if (!File.Exists(filepath)) {
                Console.WriteLine($"Text annotator settings file was not found: {filepath}");
                return new List<TextAnnotatorSetting>();
            }

            var rows = ReadAnnotatorSettingsRows(filepath);
            if (rows.Count == 0) {
                return new List<TextAnnotatorSetting>();
            }

            var headers = rows[0].Split('\t').Select(NormalizeHeader).ToArray();
            var pathIndex = FindColumn(headers, "textdbfilepath", "textlibraryfilepath", "textfilepath", "filepath", "path");
            if (pathIndex < 0) {
                Console.WriteLine("Text annotator settings TSV requires a 'text_db_file_path' column.");
                return new List<TextAnnotatorSetting>();
            }

            var settings = new List<TextAnnotatorSetting>();
            var usedAnnotatorIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var baseDirectory = Path.GetDirectoryName(filepath) ?? string.Empty;
            for (var i = 1; i < rows.Count; i++) {
                var fields = rows[i].Split('\t');
                var textDbFilePath = GetField(fields, pathIndex);
                if (textDbFilePath.IsEmptyOrNull()) {
                    continue;
                }
                if (!Path.IsPathRooted(textDbFilePath)) {
                    textDbFilePath = Path.Combine(baseDirectory, textDbFilePath);
                }

                var settingIndex = settings.Count + 1;
                var annotatorId = GetField(fields, headers, "annotatorid", "id", "name");
                if (annotatorId.IsEmptyOrNull()) {
                    annotatorId = $"TextDB_{settingIndex}";
                }
                if (!usedAnnotatorIds.Add(annotatorId)) {
                    Console.WriteLine($"Duplicated Text annotator_id was skipped: {annotatorId}");
                    continue;
                }

                var priority = settingIndex;
                var priorityText = GetField(fields, headers, "priority");
                if (!priorityText.IsEmptyOrNull() && int.TryParse(priorityText, out var parsedPriority)) {
                    priority = parsedPriority;
                }

                var searchParameter = new MsRefSearchParameterBase(param.TextDbSearchParam);
                ApplyMspSearchParameter(searchParameter, fields, headers);
                settings.Add(new TextAnnotatorSetting(annotatorId, textDbFilePath, priority, searchParameter));
                ReportEffectiveAnnotatorSettings("Text", annotatorId, textDbFilePath, priority, searchParameter);
            }
            return settings;
        }

        /// <summary>
        /// States the settings an annotator will actually use.
        /// </summary>
        /// <remarks>
        /// A settings row starts from the method file's annotation block and overrides,
        /// column by column, whatever the table supplies. So the same setting is written
        /// down in two places with two different values and neither file says which one
        /// governs. Printing the resolved value settles it in the run log, where a reader
        /// of the artifacts can see it.
        /// </remarks>
        private static void ReportEffectiveAnnotatorSettings(
            string kind, string annotatorId, string filePath, int priority, MsRefSearchParameterBase parameter) {
            Console.WriteLine(
                $"{kind} annotator {annotatorId} ({Path.GetFileName(filePath)}), priority {priority}: "
                + $"RT tolerance {parameter.RtTolerance}, MS1 tolerance {parameter.Ms1Tolerance}, "
                + $"MS2 tolerance {parameter.Ms2Tolerance}, total score cutoff {parameter.TotalScoreCutoff}");
        }

        private static void ApplyMspSearchParameter(MsRefSearchParameterBase parameter, string[] fields, string[] headers) {
            SetFloat(fields, headers, value => parameter.MassRangeBegin = value, "massrangebegin", "massbegin");
            SetFloat(fields, headers, value => parameter.MassRangeEnd = value, "massrangeend", "massend");
            SetFloat(fields, headers, value => parameter.RtTolerance = value, "rttolerance", "retentiontimetolerance");
            SetFloat(fields, headers, value => parameter.RiTolerance = value, "ritolerance", "retentionindextolerance");
            SetFloat(fields, headers, value => parameter.CcsTolerance = value, "ccstolerance");
            SetFloat(fields, headers, value => parameter.Ms1Tolerance = value, "ms1tolerance", "accuratems1tolerance");
            SetFloat(fields, headers, value => parameter.Ms2Tolerance = value, "ms2tolerance");
            // Percent of the base peak, as the method file's "Relative amplitude cutoff for MSP-based annotation".
            SetFloat(fields, headers, value => parameter.RelativeAmpCutoff = (float)(value / 100d), "relativeamplitudecutoff", "relativeampcutoff");
            SetFloat(fields, headers, value => parameter.AbsoluteAmpCutoff = value, "absoluteamplitudecutoff", "absoluteampcutoff");
            SetFloat(fields, headers, value => parameter.WeightedDotProductCutOff = value, "weighteddotproductcutoff");
            SetFloat(fields, headers, value => parameter.SimpleDotProductCutOff = value, "simpledotproductcutoff");
            SetFloat(fields, headers, value => parameter.ReverseDotProductCutOff = value, "reversedotproductcutoff");
            SetFloat(fields, headers, value => parameter.MatchedPeaksPercentageCutOff = value, "matchedpeakspercentagecutoff", "matchedpeakpercentagecutoff");
            SetFloat(fields, headers, value => parameter.MinimumSpectrumMatch = value, "minimumspectrummatch", "minimumpeakmatch");
            SetFloat(fields, headers, value => parameter.TotalScoreCutoff = value, "totalscorecutoff");
            SetBool(fields, headers, value => parameter.IsUseTimeForAnnotationScoring = value, "useretentioninformationforscoring", "useretentiontimeforscoring", "usertscoring", "usertimescoring");
            SetBool(fields, headers, value => parameter.IsUseTimeForAnnotationFiltering = value, "useretentioninformationforfiltering", "useretentiontimeforfiltering", "usertfiltering", "usetimefiltering");
            SetBool(fields, headers, value => parameter.IsUseCcsForAnnotationScoring = value, "useccsforscoring", "useccsscoring");
            SetBool(fields, headers, value => parameter.IsUseCcsForAnnotationFiltering = value, "useccsforfiltering", "useccsfiltering");
        }

        /// <summary>
        /// Whether a library's spectra were acquired or computed, as the settings file states it.
        /// </summary>
        /// <remarks>
        /// The distinction MS-DIAL cannot make by looking: a generated spectrum parses and scores
        /// exactly like an acquired one, and an MSP carries no field that says which. NEIMS for EI,
        /// CFM-ID and ICEBERG for MS/MS all produce libraries that arrive looking experimental.
        /// The answer reaches AnnotationEvidence.ForDatabaseMatch and decides whether a match
        /// against this library is published as a reference-spectrum match or as in silico.
        ///
        /// Silence means acquired, which is what every library was assumed to be before the question
        /// could be asked -- so an existing settings file runs unchanged. An unrecognised value is
        /// reported and treated as silence rather than failing the run: a typo here should not lose
        /// a whole reanalysis, and the run log says what was actually used.
        /// </remarks>
        private static DataBaseSource ReadLibraryKind(string text, string annotatorId) {
            if (text.IsEmptyOrNull()) {
                return DataBaseSource.Msp;
            }
            switch (NormalizeHeader(text)) {
                case "predicted":
                case "insilico":
                case "computed":
                case "generated":
                case "predictedmsp":
                    return DataBaseSource.PredictedMsp;
                case "acquired":
                case "experimental":
                case "measured":
                case "msp":
                    return DataBaseSource.Msp;
                default:
                    Console.WriteLine(
                        $"Unknown library_kind '{text}' for MSP annotator '{annotatorId}'. "
                        + "Expected 'acquired' or 'predicted'; the library will be treated as acquired.");
                    return DataBaseSource.Msp;
            }
        }

        private static string NormalizeHeader(string text) {
            return new string((text ?? string.Empty)
                .Trim()
                .Trim('"')
                .ToLowerInvariant()
                .Where(char.IsLetterOrDigit)
                .ToArray());
        }

        private static int FindColumn(string[] headers, params string[] aliases) {
            foreach (var alias in aliases.Select(NormalizeHeader)) {
                for (var i = 0; i < headers.Length; i++) {
                    if (headers[i] == alias) {
                        return i;
                    }
                }
            }
            return -1;
        }

        private static string GetField(string[] fields, int index) {
            return index >= 0 && index < fields.Length
                ? fields[index].Trim().Trim('"')
                : string.Empty;
        }

        private static string GetField(string[] fields, string[] headers, params string[] aliases) {
            return GetField(fields, FindColumn(headers, aliases));
        }

        private static void SetFloat(string[] fields, string[] headers, Action<float> setter, params string[] aliases) {
            var value = GetField(fields, headers, aliases);
            if (value.IsEmptyOrNull()) {
                return;
            }
            // Invariant only, as Number() reads the method file. The process culture is invariant
            // too, so a culture-dependent fallback would read a decimal comma as digit grouping and
            // turn "0,01" into 1 without a word.
            if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) {
                setter(parsed);
            }
            else {
                Console.WriteLine($"MSP annotator setting '{aliases[0]}': '{value}' is not a number written with a '.' decimal separator. The default is kept.");
            }
        }

        private static void SetBool(string[] fields, string[] headers, Action<bool> setter, params string[] aliases) {
            var value = GetField(fields, headers, aliases);
            if (value.IsEmptyOrNull()) {
                return;
            }
            if (bool.TryParse(value, out var parsed)) {
                setter(parsed);
            }
            else if (value == "1") {
                setter(true);
            }
            else if (value == "0") {
                setter(false);
            }
        }

        /// <summary>
        /// Read the molecular-networking keys of a method file.
        /// </summary>
        /// <exception cref="MethodFileException">
        /// A networking key has a value this Console cannot use (an unknown MsmsSimilarityCalc, a
        /// number that does not parse). Every such line is named; none is silently replaced by its
        /// default.
        /// </exception>
        public static MolecularSpectrumNetworkingBaseParameter ReadForMoleculerNetworkingParameter(string filepath) {
            var param = new MolecularSpectrumNetworkingBaseParameter();
            var unusable = new List<string>();
            // Unrecognised keys are not reported: this reader may be given the SAME method file as a
            // mode reader and claims only the networking subset, so every other key in the file would
            // be listed as unrecognised. Only the networking keys' own values get a verdict here.
            using (var sr = new StreamReader(filepath, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    ReadFieldValues(sr.ReadLine(), out string method, out string value, out bool isReadable);
                    if (isReadable) {
                        var outcome = ReadMoleculerNetworkingParameter(param, method, value);
                        if (outcome.IsUnusableValue) {
                            unusable.Add($"{method}: {value}");
                        }
                    }
                }
            }
            if (unusable.Count > 0) {
                throw new MethodFileException(
                    $"The method file {Path.GetFileName(filepath)} has molecular-networking values this Console cannot use: "
                    + string.Join("; ", unusable.Select(line => $"'{line}'"))
                    + $". MsmsSimilarityCalc must be one of {string.Join(", ", Enum.GetNames(typeof(MsmsSimilarityCalc)))}; numbers use a '.' decimal separator.",
                    unusable);
            }
            return param;
        }

        public static MsdialDimsParameter ReadForDimsParameter(string filepath) =>
            ReadAnalysisParameter(filepath, path => ReadDimsMethodFile(path, null), out _);

        internal static MsdialDimsParameter ReadForDimsParameter(string filepath, out string? textMethodFile, MethodFileKeyRecord? record = null) =>
            ReadAnalysisParameter(filepath, path => ReadDimsMethodFile(path, record), out textMethodFile);

        private static MsdialDimsParameter ReadDimsMethodFile(string filepath, MethodFileKeyRecord? record) {

            var param = new MsdialDimsParameter { IsExportedAsMzTabM = true };
            var keys = new MethodFileKeys();
            using (var sr = new StreamReader(filepath, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    ReadFieldValues(sr.ReadLine(), out string method, out string value, out bool isReadable);
                    if (isReadable) {
                        // DimsProcess reads the generated lipid keys itself; asked here only so the
                        // key record says they took effect.
                        keys.Read(method, value, () => Either(ReadCommonParameter(param, method, value),
                            () => Either(GeneratedLipidAnnotatorLine(method, value, new GeneratedLipidAnnotatorSetting()),
                                () => AutomaticRtCorrectionLineOutsideLcms(method))));
                    }
                }
            }
            ApplyGeneratedLipidLbmDefaults(param, keys);
            keys.Override(RefMatchedPeaksOnlyAlignmentKey, RefMatchedPeaksOnlyAlignmentNotRead);
            keys.Report(filepath, record);
            ResolveFilePaths(param, filepath);
            return param;
        }

        public static MsdialLcImMsParameter ReadForLcImMsParameter(string filepath) =>
            ReadAnalysisParameter(filepath, path => ReadLcImMsMethodFile(path, null), out _);

        internal static MsdialLcImMsParameter ReadForLcImMsParameter(string filepath, MethodFileKeyRecord? record) =>
            ReadAnalysisParameter(filepath, path => ReadLcImMsMethodFile(path, record), out _);

        private static MsdialLcImMsParameter ReadLcImMsMethodFile(string filepath, MethodFileKeyRecord? record) {

            var param = new MsdialLcImMsParameter { IsExportedAsMzTabM = true };
            var keys = new MethodFileKeys();
            using (var sr = new StreamReader(filepath, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    ReadFieldValues(sr.ReadLine(), out string method, out string value, out bool isReadable);
                    if (isReadable) {
                        keys.Read(method, value, () => Either(ReadCommonParameter(param, method, value),
                            () => Either(ReadModeParameter(param, method, value),
                                () => AutomaticRtCorrectionLineOutsideLcms(method))));
                    }
                }
            }
            keys.Override(RefMatchedPeaksOnlyAlignmentKey, RefMatchedPeaksOnlyAlignmentNotRead);
            keys.Report(filepath, record);
            ResolveFilePaths(param, filepath);
            return param;
        }

        public static MsdialImmsParameter ReadForImmsParameter(string filepath) =>
            ReadAnalysisParameter(filepath, path => ReadImmsMethodFile(path, null), out _);

        internal static MsdialImmsParameter ReadForImmsParameter(string filepath, MethodFileKeyRecord? record) =>
            ReadAnalysisParameter(filepath, path => ReadImmsMethodFile(path, record), out _);

        private static MsdialImmsParameter ReadImmsMethodFile(string filepath, MethodFileKeyRecord? record) {

            var param = new MsdialImmsParameter { IsExportedAsMzTabM = true };
            var keys = new MethodFileKeys();
            using (var sr = new StreamReader(filepath, Encoding.ASCII)) {
                while (sr.Peek() > -1) {
                    ReadFieldValues(sr.ReadLine(), out string method, out string value, out bool isReadable);
                    if (isReadable) {
                        keys.Read(method, value, () => Either(ReadCommonParameter(param, method, value),
                            () => Either(ReadModeParameter(param, method, value),
                                () => AutomaticRtCorrectionLineOutsideLcms(method))));
                    }
                }
            }
            keys.Override(RefMatchedPeaksOnlyAlignmentKey, RefMatchedPeaksOnlyAlignmentNotRead);
            keys.Report(filepath, record);
            ResolveFilePaths(param, filepath);
            return param;
        }

        /// <summary>
        /// Resolve every file path a method file names against the folder of that method file.
        /// </summary>
        /// <remarks>
        /// ONE RULE FOR EVERY MODE. Only GC-MS used to do this (#779); the other readers left a
        /// relative path as written, so it was opened from whatever directory the Console happened
        /// to run in, while the annotator settings tables named in the same file were already read
        /// relative to it. The same method file therefore meant different libraries depending on
        /// the mode and the shell it was launched from.
        ///
        /// A PATH THAT ONLY WORKED THE OLD WAY STILL WORKS, AND SAYS SO. When the method-file
        /// reading finds nothing but the working-directory reading finds a file, that file is used
        /// and the run prints which one, so an existing LC-MS job does not lose its library the day
        /// the rule changes. When both readings find a file and the two differ, the method file's
        /// is used and the run names both, because that job now reads a different library.
        /// </remarks>
        private static void ResolveFilePaths(ParameterBase param, string methodFilePath) {
            foreach (var (key, get, set) in FilePathKeys) {
                set(param, ResolvePathFromMethodFile(get(param), methodFilePath, key));
            }
        }

        /// <summary>
        /// The file paths every mode's method file may name, with the key that names each, in the
        /// order <see cref="ResolveFilePaths"/> resolves them.
        /// </summary>
        private static readonly (string Key, Func<ParameterBase, string> Get, Action<ParameterBase, string> Set)[] FilePathKeys = {
            ("MSP file path", p => p.MspFilePath, (p, v) => p.MspFilePath = v),
            ("LBM file path", p => p.LbmFilePath, (p, v) => p.LbmFilePath = v),
            ("Text DB file path", p => p.TextDBFilePath, (p, v) => p.TextDBFilePath = v),
            ("Isotope text DB file path", p => p.IsotopeTextDBFilePath, (p, v) => p.IsotopeTextDBFilePath = v),
            ("Compounds library file path for target detection", p => p.CompoundListInTargetModePath, (p, v) => p.CompoundListInTargetModePath = v),
            ("Compounds library file path for RT correction", p => p.CompoundListForRtCorrectionPath, (p, v) => p.CompoundListForRtCorrectionPath = v),
            ("RT correction peak selection file path", p => p.ReferenceFileParam.RtCorrectionPeakSelectionFilePath, (p, v) => p.ReferenceFileParam.RtCorrectionPeakSelectionFilePath = v),
            ("Automatic RT correction anchor library file path", p => p.AlignmentBaseParam.AutomaticRtCorrection.AnchorLibraryFilePath, (p, v) => p.AlignmentBaseParam.AutomaticRtCorrection.AnchorLibraryFilePath = v),
        };

        /// <summary>
        /// Each file path a method file named, as resolved, with the key that named it. Empty paths
        /// are left out. The GC-MS RI dictionary map is not among them.
        /// </summary>
        internal static IEnumerable<(string Key, string Path)> FilePaths(ParameterBase param) {
            return FilePathKeys
                .Select(entry => (entry.Key, Path: entry.Get(param)))
                .Where(entry => !entry.Path.IsEmptyOrNull());
        }

        private static void ResolveGcmsFilePaths(MsdialGcmsParameter param, string methodFilePath) {
            ResolveFilePaths(param, methodFilePath);
            param.RiDictionaryFilePath = ResolvePathFromMethodFile(param.RiDictionaryFilePath, methodFilePath, "RI dictionary file path");
            param.ExportFolderPath = ResolvePathFromMethodFile(param.ExportFolderPath, methodFilePath, GcmsExportFolderKey);
        }

        private static string ResolvePathFromMethodFile(string? path, string methodFilePath, string key) {
            if (path.IsEmptyOrNull()) {
                return string.Empty;
            }

            var expanded = Environment.ExpandEnvironmentVariables(path!.Trim());
            if (Path.IsPathRooted(expanded)) {
                return Path.GetFullPath(expanded);
            }

            var methodDirectory = Path.GetDirectoryName(Path.GetFullPath(methodFilePath)) ?? Environment.CurrentDirectory;
            var fromMethodFile = Path.GetFullPath(Path.Combine(methodDirectory, expanded));
            var fromWorkingDirectory = Path.GetFullPath(expanded);
            if (!File.Exists(fromWorkingDirectory) || IsSameFile(fromMethodFile, fromWorkingDirectory)) {
                return fromMethodFile;
            }
            var name = Path.GetFileName(methodFilePath);
            if (!File.Exists(fromMethodFile)) {
                Console.WriteLine(
                    $"Method file '{name}': '{key}: {path}' is not in the method file's folder, "
                    + $"so the file in the working directory was used instead: {fromWorkingDirectory}. "
                    + "Relative paths are read from the method file's folder; write this one relative to it or in full.");
                return fromWorkingDirectory;
            }
            // Before the rule was shared, LC-MS, DIMS, IMMS and LC-IM-MS opened this path from the
            // working directory. A job that still runs from a folder holding a different file of the
            // same name now reads another library, and that must not happen silently.
            Console.WriteLine(
                $"Method file '{name}': '{key}: {path}' names different files in the method file's folder and in the working directory. "
                + $"The one beside the method file was used: {fromMethodFile}. "
                + $"Until the Console read relative paths from the method file's folder, some modes used the other one: {fromWorkingDirectory}.");
            return fromMethodFile;
        }

        /// <summary>
        /// Whether two paths hold the same file, by location or by content.
        /// </summary>
        /// <remarks>
        /// NEITHER FILE IS READ IN THE USUAL CASES. The same spelling is the same file. Different
        /// lengths are different files. Equal length and equal write and creation times are taken
        /// as one file reached by two spellings - a short 8.3 name, a junction, a mapped drive -
        /// because a copy gets a creation time of its own. Only what remains, two files of one
        /// length and different histories, is compared byte by byte, and that stops at the first
        /// difference.
        ///
        /// A wrong "same" costs only the warning: the file beside the method file is used either
        /// way.
        /// </remarks>
        private static bool IsSameFile(string first, string second) {
            if (string.Equals(first, second, StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
            if (!File.Exists(first) || !File.Exists(second)) {
                return false;
            }
            try {
                var firstInfo = new FileInfo(first);
                var secondInfo = new FileInfo(second);
                if (firstInfo.Length != secondInfo.Length) {
                    return false;
                }
                if (firstInfo.LastWriteTimeUtc == secondInfo.LastWriteTimeUtc
                    && firstInfo.CreationTimeUtc == secondInfo.CreationTimeUtc) {
                    return true;
                }
                using (var a = File.OpenRead(first))
                using (var b = File.OpenRead(second)) {
                    var bufferA = new byte[81920];
                    var bufferB = new byte[81920];
                    while (true) {
                        var readA = ReadFully(a, bufferA);
                        var readB = ReadFully(b, bufferB);
                        if (readA != readB) {
                            return false;
                        }
                        if (readA == 0) {
                            return true;
                        }
                        for (var i = 0; i < readA; i++) {
                            if (bufferA[i] != bufferB[i]) {
                                return false;
                            }
                        }
                    }
                }
            }
            catch (IOException) {
                return false;
            }
            catch (UnauthorizedAccessException) {
                return false;
            }
        }

        private static int ReadFully(Stream stream, byte[] buffer) {
            var total = 0;
            while (total < buffer.Length) {
                var read = stream.Read(buffer, total, buffer.Length - total);
                if (read == 0) {
                    break;
                }
                total += read;
            }
            return total;
        }

        /// <summary>
        /// Read a molecular-networking similarity: ModDotLegacy, Bonanza, Cosine, All or
        /// ModifiedCosine in any letter case, or the old name ModDot, which is read as ModDotLegacy
        /// with a notice.
        /// </summary>
        internal static MethodKeyOutcome SimilarityCalc(string text, Action<MsmsSimilarityCalc> assign) {
            if (string.Equals(text.Trim(), "ModDot", StringComparison.OrdinalIgnoreCase)) {
                Console.Error.WriteLine("MsmsSimilarityCalc: ModDot is read as ModDotLegacy (msdial.moddot.legacy, the modified dot product over matched peaks only).");
                return Apply(MsmsSimilarityCalc.ModDotLegacy, assign);
            }
            return Named(text, assign);
        }

        /// <remarks>
        /// The numbers are kept as the doubles they are written as. They used to be cast to float, so
        /// an MnMassTolerance of 0.025 ran as 0.0250000004; that differs only for a peak pair exactly
        /// at the tolerance.
        /// </remarks>
        private static MethodKeyOutcome ReadMoleculerNetworkingParameter(MolecularSpectrumNetworkingBaseParameter param, string method, string value) {
            if (method.IsEmptyOrNull()) return false;
            method = method.ToLowerInvariant();
            if (method == "msmssimilaritycalc") {
                // A kernel name that cannot be read must not leave the default kernel running unseen.
                return value.IsEmptyOrNull()
                    ? MethodKeyOutcome.UnusableValue
                    : SimilarityCalc(value, v => param.MsmsSimilarityCalc = v);
            }
            if (value.IsEmptyOrNull()) return false;
            var valueLower = value.ToLowerInvariant();
            switch (method) {
                case "mnprecursorwindow":
                    return Number(valueLower, v => param.MnPrecursorWindow = v >= 0d ? v : throw new ArgumentOutOfRangeException(nameof(v)));
                case "mnintensitypower":
                    return Number(valueLower, v => param.MnIntensityPower = v > 0d ? v : throw new ArgumentOutOfRangeException(nameof(v)));
                case "mnrttolerance":
                    return Number(valueLower, v => param.MnRtTolerance = v);
                case "mnioncorrelationsimilaritycutoff":
                    return Number(valueLower, v => param.MnIonCorrelationSimilarityCutOff = v);
                case "mnspectrumsimilaritycutoff":
                    return Number(valueLower, v => param.MnSpectrumSimilarityCutOff = v);
                case "mnrelativeabundancecutoff":
                    return Number(valueLower, v => param.MnRelativeAbundanceCutOff = v);
                case "mnmasstolerance":
                    return Number(valueLower, v => param.MnMassTolerance = v);
                case "minimumpeakmatch":
                    return Number(valueLower, v => param.MinimumPeakMatch = v);
                case "maxedgenumberpernode":
                    return Number(valueLower, v => param.MaxEdgeNumberPerNode = v);
                case "maxprecursordifference":
                    return Number(valueLower, v => param.MaxPrecursorDifference = v);
                case "mnabsoluteabundancecutoff":
                    return Number(valueLower, v => param.MnAbsoluteAbundanceCutOff = v);
                case "mnisexportioncorrelation":
                    return TrueOrFalse(valueLower, v => param.MnIsExportIonCorrelation = v);
                default: return false;
            }
        }

        /// <summary>
        /// Why the blank filtering lines of a method file disagree, or null when they do not.
        /// </summary>
        /// <remarks>
        /// "Sample max / blank average: X" means "Blank filtering: SampleMaxOverBlankAve" with
        /// "Fold change for blank filtering: X", and "Sample average / blank average: X" the same for
        /// SampleAveOverBlankAve. A file that also says something different through the other keys
        /// names two comparisons or two fold changes, and whichever line came last would decide
        /// silently. Earlier text exports wrote "Blank filtering" and both ratio keys, of which only
        /// "Sample max / blank average" took effect, so such files are refused rather than reinterpreted.
        /// </remarks>

        #endregion
    }
}
