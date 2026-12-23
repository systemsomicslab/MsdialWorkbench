using CompMs.Common.Enum;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment;

/// <summary>What the report says about the run beside its audit.</summary>
public sealed class AutomaticRtCorrectionReportHeader {
    public AutomaticRtCorrectionReportHeader(string resultName, string run, string anchorLibrary, string anchorLibrarySha256, string? failure = null, double alignmentRtTolerance = 0d) {
        ResultName = resultName ?? string.Empty;
        Run = run ?? string.Empty;
        AnchorLibrary = anchorLibrary ?? string.Empty;
        AnchorLibrarySha256 = anchorLibrarySha256 ?? string.Empty;
        Failure = failure;
        AlignmentRtTolerance = alignmentRtTolerance;
    }

    /// <summary>The alignment result the correction was made for; empty when the caller has no name for it.</summary>
    public string ResultName { get; }
    /// <summary>"Run" or "Preview", as in the summary.</summary>
    public string Run { get; }
    /// <summary>The anchor library's file name, never its path.</summary>
    public string AnchorLibrary { get; }
    public string AnchorLibrarySha256 { get; }
    /// <summary>Why the correction failed; null when it did not.</summary>
    public string? Failure { get; }
    /// <summary>The RT tolerance of the alignment the correction is made for (min); 0 when unknown.</summary>
    public double AlignmentRtTolerance { get; }
}

/// <summary>
/// The audit of the automatic alignment RT correction as one page for a person who has not read the
/// code: what to check first, the reference file and why it was chosen, how far each file was moved,
/// the user anchors' chromatograms before and after, and, for every file and anchor, whether it was
/// found, whether it was used, and why.
/// </summary>
/// <remarks>
/// The page is one file without script or anything loaded from elsewhere, so it can be kept beside
/// the result, sent, and opened offline. It names the anchor library by file name and checksum, not
/// by its path. Its numbers are those of the tables <see cref="AutomaticAlignmentRetentionTimeCorrectionResult.WriteAudit"/>
/// writes, rounded; the chromatograms and what the peaks between the anchors say
/// (<see cref="AutomaticRtCorrectionFitCheck"/>) are the only things the tables do not hold.
/// </remarks>
public static class AutomaticRtCorrectionHtmlReport {
    // Overlaid chromatograms past this many files are unreadable and make the page heavy.
    private const int MaximumFilesPerChromatogram = 100;
    private const int MaximumPointsPerChromatogram = 160;
    private const int MaximumNamesInSentence = 8;
    private const int FilesShownOpen = 40;
    // A Blank's shift this many MS1 cycles or fewer beyond the other files' is not worth a warning.
    private const double MinimumCyclesFarOutside = 5d;
    // A shift is the difference of two peak tops, each rounded to a whole MS1 scan. Rounding alone
    // can therefore change it by up to two cycles from one anchor to the next; more than this many
    // is a change of the peaks.
    private const double MinimumCyclesOfSuddenChange = 2.5d;
    // And a change is sudden only when it is this many times what the shift usually changes by
    // between two anchors in these files: with a real drift every step is large.
    private const double SuddenAgainstUsualChange = 3d;

    public static void Write(string path, AutomaticAlignmentRetentionTimeCorrectionResult result, AutomaticAlignmentRetentionTimeCorrectionParameter parameter, AutomaticRtCorrectionReportHeader header) {
        File.WriteAllText(path, Render(result, parameter, header), new UTF8Encoding(false));
    }

    public static string Render(AutomaticAlignmentRetentionTimeCorrectionResult result, AutomaticAlignmentRetentionTimeCorrectionParameter parameter, AutomaticRtCorrectionReportHeader header) {
        if (result is null) throw new ArgumentNullException(nameof(result));
        if (parameter is null) throw new ArgumentNullException(nameof(parameter));
        if (header is null) throw new ArgumentNullException(nameof(header));
        return new Page(result, parameter, header).Render();
    }

    /// <summary>
    /// Why an anchor was or was not used in a file, in a sentence: the audit's
    /// <see cref="AutomaticRtCorrectionAnchorAudit.Status"/> in words.
    /// </summary>
    public static string Explain(AutomaticRtCorrectionAnchorAudit anchor) {
        var sentence = anchor.Status switch {
            "Reference" => "The reference file's own peak, which gives the anchor's target RT.",
            "Used" when anchor.OutlierFlagged => Invariant($"Used because you named it, although its shift differs from what the other anchors suggest ({Signed(anchor.ExpectedOffset)} min). Check that the right peak was taken."),
            "Used" => "Used.",
            "Missing" => anchor.Source == AutomaticRtCorrectionAnchorSource.User ? "Not found in this file." : "This file has no peak within the m/z and RT tolerances.",
            "Ambiguous" => "Not used: more than one peak fits, so it is not clear which is the anchor.",
            "LocalOutlier" => Invariant($"Not used: its shift disagrees with the other compounds near it, which suggest {Signed(anchor.ExpectedOffset)} min."),
            "MadOutlier" => Invariant($"Not used: its shift disagrees with the file's other anchors, which suggest {Signed(anchor.ExpectedOffset)} min."),
            "OffBothSides" => Invariant($"Not used: its shift lies outside what the compounds just before and just after it show, the nearest being {Signed(anchor.ExpectedOffset)} min."),
            "NonMonotonic" => "Not used: with it, the anchors would no longer be in the RT order of the reference file.",
            "SameOriginalRt" => "Not used: another anchor lies at the same RT in this file.",
            "InsufficientAnchors" => "Found, but the file has too few usable anchors to correct it.",
            "MissingInReference" => "Not used: it was not found in the reference file, so its target RT is unknown.",
            "Duplicate" => "Not used: another anchor of the library has the same peak.",
            "BlankAnchorTooLow" => "Not used: in this Blank its peak is lower than a tenth of the peak in the other files, so it is noise or carry-over.",
            "BlankAutomaticNotUsed" => "Not used: a Blank is corrected only with anchors you named.",
            "BlankInterpolateByOrder" => "Not used: this Blank takes the correction of the files next to it in the analytical order.",
            "BlankNotCorrected" => "Not used: this Blank keeps its measured RT.",
            "Detected" => "Found.",
            _ => anchor.Status + ".",
        };
        var detection = anchor.Status is "Reference" && string.IsNullOrEmpty(anchor.Detection) ? string.Empty : anchor.Detection;
        return string.IsNullOrEmpty(detection) ? sentence : sentence + " " + detection;
    }

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Rt(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);
    private static string Coordinate(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Signed(double? value) {
        if (value is not { } number) {
            return "?";
        }
        // A shift that rounds to nothing has no direction.
        return Math.Abs(number) < 0.0005d ? "0.000" : number.ToString("+0.000;-0.000", CultureInfo.InvariantCulture);
    }

    private static string Encode(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
    private static string Files(int count) => count == 1 ? "1 file" : Number(count) + " files";
    private static string Blanks(int count) => count == 1 ? "1 Blank was" : Number(count) + " Blanks were";

    private sealed class Page {
        private readonly AutomaticAlignmentRetentionTimeCorrectionResult _result;
        private readonly AutomaticAlignmentRetentionTimeCorrectionParameter _parameter;
        private readonly AutomaticRtCorrectionReportHeader _header;
        private readonly StringBuilder _html = new StringBuilder();
        // As in the summary table: the analytical order, batch by batch.
        private readonly List<AutomaticRtCorrectionFileAudit> _files;
        private readonly ILookup<int, AutomaticRtCorrectionAnchorAudit> _anchorsOfFile;
        private readonly List<IGrouping<int, AutomaticRtCorrectionAnchorAudit>> _anchors;
        private readonly AutomaticRtCorrectionFileAudit? _reference;
        private readonly bool _readsLibrary;
        private readonly HashSet<int> _blanks;
        // The user anchors a Blank was corrected with although no other file is moved nearly so.
        private readonly HashSet<AutomaticRtCorrectionAnchorAudit> _farOutside;
        // What the peaks that are no anchors say about the correction.
        private readonly AutomaticRtCorrectionFitCheck _fit;
        private readonly ILookup<int, AutomaticRtCorrectionMisfit> _misfitsOfFile;

        public Page(AutomaticAlignmentRetentionTimeCorrectionResult result, AutomaticAlignmentRetentionTimeCorrectionParameter parameter, AutomaticRtCorrectionReportHeader header) {
            _result = result;
            _parameter = parameter;
            _header = header;
            _files = result.Files.OrderBy(file => file.AnalysisBatch).ThenBy(file => file.AnalyticalOrder).ThenBy(file => file.FileId).ToList();
            _anchorsOfFile = result.Anchors.OrderBy(anchor => anchor.AnchorId).ToLookup(anchor => anchor.FileId);
            _anchors = result.Anchors.GroupBy(anchor => anchor.AnchorId).OrderBy(group => group.Key).ToList();
            _reference = result.Files.FirstOrDefault(file => file.FileId == result.Correction.ReferenceFileId);
            _readsLibrary = result.AnchorMode != AutomaticRtCorrectionAnchorMode.Automatic;
            _blanks = new HashSet<int>(_files.Where(file => file.FileType == AnalysisFileType.Blank).Select(file => file.FileId));
            _farOutside = new HashSet<AutomaticRtCorrectionAnchorAudit>(_anchors
                .Where(group => group.First().Source == AutomaticRtCorrectionAnchorSource.User)
                .SelectMany(FarOutside));
            _fit = new AutomaticRtCorrectionFitCheck(result.PeakShifts, result.Correction, header.AlignmentRtTolerance);
            _misfitsOfFile = _fit.Misfits.ToLookup(misfit => misfit.FileId);
        }

        public string Render() {
            var title = "Automatic RT correction" + (_header.ResultName.Length == 0 ? string.Empty : ": " + _header.ResultName);
            _html.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n")
                // Nothing is loaded and nothing runs, whatever a file or anchor name holds.
                .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">\n")
                .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<title>").Append(Encode(title)).Append("</title>\n<style>").Append(Style).Append("</style>\n</head>\n<body>\n<main>\n");
            _html.Append("<h1>Automatic RT correction</h1>\n");
            if (_header.ResultName.Length > 0) {
                _html.Append("<p class=\"sub\">").Append(Encode(_header.ResultName)).Append("</p>\n");
            }
            Lead();
            CheckFirst();
            if (_header.Failure is null) {
                ReferenceFile();
            }
            Anchors();
            if (_header.Failure is null) {
                Shifts();
            }
            Chromatograms();
            Details();
            Settings();
            return _html.Append("</main>\n</body>\n</html>\n").ToString();
        }

        private void Lead() {
            if (_header.Failure is not null) {
                Paragraph("lead", "The correction could not be made, so the files were not aligned.");
                return;
            }
            var moved = _files.Count(file => file.ModelSource is not (AutomaticRtCorrectionModelSource.Uncorrected or AutomaticRtCorrectionModelSource.Reference));
            var others = _files.Count(file => file.ModelSource != AutomaticRtCorrectionModelSource.Reference);
            var largest = _files.Where(file => file.ModelSource == AutomaticRtCorrectionModelSource.DetectedAnchors).Select(file => file.MaximumAbsoluteOffset).DefaultIfEmpty(0d).Max();
            Paragraph("lead", Invariant($"{moved} of {others} files were moved onto the retention times of the reference file, {_reference?.FileName}. The largest shift at an anchor is {Rt(largest)} min."));
            if (_header.Run == "Preview") {
                Paragraph("", "This was a preview: the correction was worked out for you to check, and nothing was aligned.");
            }
            Paragraph("", "An anchor is a compound found in many files. How far its peak lies from its peak in the reference file shows how far a file's retention times have drifted there. Peak lists and annotations keep the measured RT; only the alignment uses the corrected one.");
        }

        private void CheckFirst() {
            var items = new List<(bool Warning, string Text)>();
            if (_header.Failure is not null) {
                items.Add((true, _header.Failure));
            }
            else {
                var uncorrected = _files.Where(file => file.FileType != AnalysisFileType.Blank && file.ModelSource == AutomaticRtCorrectionModelSource.Uncorrected).ToList();
                if (uncorrected.Count > 0) {
                    items.Add((true, $"{Files(uncorrected.Count)} (Blanks not counted) could not be corrected, because too few anchors were usable: {Names(uncorrected.Select(file => $"{file.FileName} ({Number(file.MatchedAnchorCount)} found)"))}. They are aligned with their measured RT, so their peaks may not line up with the other files'."));
                }
            }
            foreach (var warning in _result.Warnings) {
                items.Add((true, warning));
            }
            foreach (var group in _anchors.Where(group => group.First().Source == AutomaticRtCorrectionAnchorSource.User)) {
                AddAnchorItems(items, group.ToList());
            }
            if (_header.Failure is null) {
                AddMisfits(items);
                AddSuddenChanges(items);
            }
            foreach (var exclusion in _result.Exclusions.Where(exclusion => exclusion.ExcludedCandidates == 0)) {
                items.Add((false, Invariant($"The False row {exclusion.AnchorName} (m/z {exclusion.Mass:0.####}, RT {Rt(exclusion.Rt)} min) of the anchor library excluded nothing: the reference file has no automatic anchor candidate there.")));
            }
            if (_header.Failure is null) {
                var notWithTheirOwn = _files.Where(file => _blanks.Contains(file.FileId) && file.ModelSource != AutomaticRtCorrectionModelSource.DetectedAnchors).ToList();
                foreach (var blank in notWithTheirOwn.Where(file => file.UserAnchorsDetected > 0)) {
                    items.Add((false, $"{blank.FileName}, a Blank, was not corrected with its own anchors. {blank.Note}"));
                }
                // One whose analytical order could not place it is in the warnings above.
                var leftAsMeasured = notWithTheirOwn
                    .Where(file => !(file.UserAnchorsDetected > 0) && file.ModelSource == AutomaticRtCorrectionModelSource.Uncorrected && !file.Note.StartsWith("Not interpolated", StringComparison.Ordinal))
                    .ToList();
                if (leftAsMeasured.Count > 0) {
                    items.Add((false, $"{Blanks(leftAsMeasured.Count)} left at the measured RT, because {(_readsLibrary ? "none of your anchors was found there and " : string.Empty)}\"Interpolate Blanks by analytical order\" is off: {Names(leftAsMeasured.Select(file => file.FileName))}."));
                }
            }

            _html.Append("<section>\n<h2>Check these first</h2>\n");
            if (items.Count == 0) {
                _html.Append("<p class=\"ok\"><span class=\"badge good\" aria-hidden=\"true\">&#10003;</span>Nothing to check: ")
                    .Append(_readsLibrary ? "every file was corrected and every anchor you named was found where it was needed." : "every file was corrected.")
                    .Append("</p>\n</section>\n");
                return;
            }
            _html.Append("<ul class=\"checks\">\n");
            foreach (var (warning, text) in items.OrderByDescending(item => item.Warning)) {
                _html.Append("<li><span class=\"badge ").Append(warning ? "warn\">Warning" : "note\">Note").Append("</span><span>").Append(Encode(text)).Append("</span></li>\n");
            }
            _html.Append("</ul>\n</section>\n");
        }

        private void AddAnchorItems(List<(bool Warning, string Text)> items, List<AutomaticRtCorrectionAnchorAudit> anchors) {
            var name = anchors[0].AnchorName;
            if (_reference is not null && anchors.FirstOrDefault(anchor => anchor.FileId == _reference.FileId) is { } inReference) {
                if (inReference.Status == "MissingInReference") {
                    items.Add((true, $"Your anchor {name} was not found in the reference file, so it is used in no file. {inReference.Detection}"));
                    return;
                }
                if (inReference.Status == "Duplicate") {
                    items.Add((true, $"Your anchor {name} is used in no file. {inReference.Detection}"));
                    return;
                }
            }
            var missing = anchors.Where(anchor => anchor.Status == "Missing" && !_blanks.Contains(anchor.FileId)).ToList();
            if (missing.Count > 0) {
                items.Add((true, $"Your anchor {name} was not found in {Number(missing.Count)} of {Files(anchors.Count(anchor => !_blanks.Contains(anchor.FileId)))} (Blanks not counted): {Names(missing.Select(anchor => anchor.FileName))}."));
            }
            var flagged = anchors.Where(anchor => anchor.OutlierFlagged).ToList();
            if (flagged.Count > 0) {
                items.Add((true, $"Your anchor {name} was moved differently from the other anchors in {Files(flagged.Count)}: {Names(flagged.Select(anchor => anchor.FileName))}. It was used because you named it; check in its chromatogram that the right peak was taken."));
            }
            var farOutside = anchors.Where(_farOutside.Contains).ToList();
            if (farOutside.Count > 0) {
                var others = ShiftsInOtherFiles(anchors);
                items.Add((true, $"Your anchor {name} was moved much farther in {Number(farOutside.Count)} Blank{(farOutside.Count == 1 ? string.Empty : "s")} than in any other file ({Signed(others.Min())} to {Signed(others.Max())} min): {Names(farOutside.Select(anchor => $"{anchor.FileName} ({Signed(Shift(anchor))} min)"))}. Check in its chromatogram that the right peak was taken, and not carry-over or another compound."));
            }
        }

        // The correction is right at its anchors, whatever lies between them. The clear peaks between
        // them say where it is not. One item for the files that are off at the same RT to the same
        // side, the place with the most files first.
        private void AddMisfits(List<(bool Warning, string Text)> items) {
            var left = _fit.Misfits.ToList();
            var texts = new List<string>();
            var explained = new List<Gap>();
            while (left.Count > 0) {
                var together = left
                    .Select(at => left.Where(other => other.Off > 0d == at.Off > 0d && other.Start <= at.Start && at.Start <= other.End).ToList())
                    .OrderByDescending(group => group.Count)
                    .ThenBy(group => group.Min(misfit => misfit.Start))
                    .First();
                left.RemoveAll(together.Contains);
                texts.Add(Describe(together, explained));
            }
            items.AddRange(texts.Select(text => (true, text)));
            var notes = string.Join(" ", OnTheStretches(texts, explained));
            if (notes.Length > 0) {
                items.Add((false, notes));
            }
            // Which file is chosen depends on the anchors found in it, so one more can change it, and
            // with it every shift the person has just looked at.
            if (explained.Count > 0 && _reference is not null && _result.ReferenceSelection != AutomaticAlignmentRetentionTimeCorrectionResult.ReferenceSelectionRequested) {
                items.Add((false, $"A compound you name can change which reference file is chosen automatically, and with it every shift on this page. To keep the present one, set \"Reference file\" of the automatic RT correction to {_reference.FileName} (in a method file, \"Automatic RT correction reference file ID: {Number(_reference.FileId)}\")."));
            }
        }

        // What holds for every stretch, said once.
        private IEnumerable<string> OnTheStretches(IReadOnlyList<string> texts, IReadOnlyList<Gap> explained) {
            if (_anchors.Select(group => group.First()).Any(anchor => anchor.Source == AutomaticRtCorrectionAnchorSource.Automatic && texts.Any(text => text.Contains(Label(anchor))))) {
                yield return "The RT in the name of an automatic anchor is its RT in the reference file. The stretches are given in the RT measured in each file.";
            }
            var missing = explained.SelectMany(gap => gap.Unused).Where(anchor => ReasonOf(anchor) == UnusedReason.NotFound).ToList();
            if (missing.Count > 0) {
                var tolerances = new[] {
                    missing.Any(anchor => anchor.Source == AutomaticRtCorrectionAnchorSource.Automatic) ? Invariant($"more than the match RT tolerance ({_parameter.MatchRtTolerance:0.###} min) away from its RT in the reference file") : null,
                    missing.Any(anchor => anchor.Source == AutomaticRtCorrectionAnchorSource.User) ? "farther from its RT in your library than the RT tolerance of its row" : null,
                };
                yield return $"A compound that elutes {string.Join(" or ", tolerances.Where(tolerance => tolerance is not null))} is not found either, so a large drift is possible where an anchor was not found.";
            }
            if (_result.AnchorMode != AutomaticRtCorrectionAnchorMode.UserOnly && explained.Any(gap => gap.Kind != GapKind.NoAnchor)) {
                yield return "More automatic anchors rarely help where an anchor was not found or not used.";
            }
        }

        private string Describe(IReadOnlyList<AutomaticRtCorrectionMisfit> misfits, List<Gap> explained) {
            var nameOf = _files.ToDictionary(file => file.FileId, file => file.FileName);
            var text = Invariant($"From about {MedianOf(misfits.Select(misfit => misfit.Start)):0.00} to {MedianOf(misfits.Select(misfit => misfit.End)):0.00} min, the correction moves the peaks of {Files(misfits.Count)} away from the reference file's: ")
                + Names(misfits.OrderByDescending(misfit => Math.Abs(misfit.Off)).Select(misfit => $"{nameOf[misfit.FileId]} ({InNumbers(misfit)})")) + ". ";

            var anchorsOf = misfits.ToDictionary(misfit => misfit, misfit => _anchorsOfFile[misfit.FileId].Where(anchor => anchor.Used && anchor.OriginalRt is not null).OrderBy(anchor => anchor.OriginalRt).ToList());
            // An anchor in the stretch that the peaks next to it do not confirm may be what is wrong.
            var suspect = misfits
                .SelectMany(misfit => anchorsOf[misfit].Where(anchor => misfit.Start <= anchor.OriginalRt && anchor.OriginalRt <= misfit.End && _fit.Agrees(misfit.FileId, anchor.OriginalRt.Value, Shift(anchor)) != true))
                .GroupBy(anchor => anchor.AnchorId)
                .OrderByDescending(group => group.Count())
                .FirstOrDefault(group => 2 * group.Count() > misfits.Count)?.ToList();
            if (suspect is not null) {
                var there = $"{LabelMeasured(suspect)} lies there{(suspect.Count < misfits.Count ? " in " + Names(suspect.Select(anchor => nameOf[anchor.FileId])) : string.Empty)}";
                var place = suspect.Count == 1 ? "this file" : "these files";
                return text + (suspect[0].Source == AutomaticRtCorrectionAnchorSource.User
                    ? $"Your anchor {there}. Check in its chromatogram that the right peak was taken in {place}."
                    : $"The automatic anchor {there}. Look at its peak in {place}; if it is wrong, {FalseRow} keeps it out.");
            }
            var gaps = misfits.Select(misfit => new Gap(misfit, _anchorsOfFile[misfit.FileId], anchorsOf[misfit])).ToList();
            explained.AddRange(gaps);
            text += WhatTheCorrectionFollows(gaps, some => Names(some.Select(gap => nameOf[gap.Misfit.FileId])));
            var kinds = gaps.GroupBy(gap => gap.Kind).OrderBy(kind => kind.Key).Select(kind => kind.ToList()).ToList();
            return text + string.Concat(kinds.Select(kind => " " + Advice(kind, kinds.Count == 1 ? null : Names(kind.Select(gap => nameOf[gap.Misfit.FileId])))));
        }

        // A straight line between two used anchors, and beyond the outermost ones the shift at that
        // anchor. The files of one warning can differ in that.
        private static string WhatTheCorrectionFollows(IReadOnlyList<Gap> gaps, Func<IEnumerable<Gap>, string> names) {
            var beforeFirst = gaps.Where(gap => gap.Before is null).ToList();
            var afterLast = gaps.Where(gap => gap.After is null).ToList();
            if (beforeFirst.Count == 0 && afterLast.Count == 0) {
                var isOnePair = !gaps.Any(gap => gap.HoldsAnchor) && gaps.Select(gap => (gap.Before!.AnchorId, gap.After!.AnchorId)).Distinct().Count() == 1;
                return $"Between {(isOnePair ? $"the anchors {Label(gaps[0].Before!)} and {Label(gaps[0].After!)}" : "two anchors")} the shift is drawn as a straight line, which these peaks do not follow.";
            }
            if (beforeFirst.Count == gaps.Count && afterLast.Count == 0) {
                return $"The stretch {(gaps.Any(gap => gap.HoldsAnchor) ? "begins" : "lies")} before the first used anchor, where the shift is taken to be the same as at that anchor.";
            }
            if (afterLast.Count == gaps.Count && beforeFirst.Count == 0) {
                return $"The stretch {(gaps.Any(gap => gap.HoldsAnchor) ? "ends" : "lies")} after the last used anchor, where the shift is taken to be the same as at that anchor.";
            }
            var ends = new[] {
                beforeFirst.Count > 0 ? "begins before the first used anchor in " + names(beforeFirst) : null,
                afterLast.Count > 0 ? "ends after the last used anchor in " + names(afterLast) : null,
            };
            return "Between two used anchors the shift is drawn as a straight line; before the first and after the last it stays as it is at that anchor. These peaks do not follow that. "
                + $"The stretch {string.Join(", and ", ends.Where(end => end is not null))}.";
        }

        // What helps depends on why no anchor holds the correction there. More anchors are chosen
        // from the peaks most files share, so they help where the file simply has none yet; where the
        // file's own anchors were rejected or are missing, another one mostly meets the same fate.
        // Before the first anchor and after the last they rarely help either: those two stay about
        // where they are.
        private string Advice(IReadOnlyList<Gap> gaps, string? files) {
            var kind = gaps[0].Kind;
            string In(string sentence) => files is null ? sentence : $"In {files}: {char.ToLowerInvariant(sentence[0])}{sentence.Substring(1)}";
            string Name(string compound) => _readsLibrary ? $"add to your anchor library {compound}" : $"use the anchor mode Hybrid with an anchor library that names {compound}";
            if (kind == GapKind.NoAnchor) {
                if (_result.AnchorMode == AutomaticRtCorrectionAnchorMode.UserOnly) {
                    return In($"It can help to {Name("a compound that elutes there")}, or to use the anchor mode Hybrid, which adds automatic anchors where yours leave a gap.");
                }
                var isBetween = 2 * gaps.Count(gap => gap.Before is null || gap.After is null) <= gaps.Count;
                var reachesMaximum = _anchors.Count(group => group.Any(anchor => anchor.Used)) >= _parameter.MaximumAnchorCount;
                return In("It can help to " + (reachesMaximum && isBetween ? $"raise \"Maximum anchors\" (now {Number(_parameter.MaximumAnchorCount)}), so that one more can be chosen there, or to " : string.Empty) + Name("a compound that elutes there") + ".");
            }
            var why = string.Join(" ", WhyUnused(gaps));
            if (kind == GapKind.Rejected) {
                // Not where it may be another peak, not of one the person named that was left out, and not
                // where the RT order decided, which can leave out a named one too.
                var wouldBeUsed = gaps.Any(gap => gap.Unused.Any(anchor => anchor.Source == AutomaticRtCorrectionAnchorSource.Automatic
                    && WhyNotUsed(anchor) is UnusedReason.UnlikeOtherAnchors or UnusedReason.UnlikeCompoundsButClosest));
                return In($"{why} It can help to {Name("a compound that elutes there")}.{(wouldBeUsed ? " A compound you name is used even when its shift differs." : string.Empty)}");
            }
            return In($"{why} It can help to {Name($"a compound that elutes there and is present in {(gaps.Count == 1 ? "this file" : "these files")}")}.");
        }

        // An anchor that is missing or refused in one file can be in use in the next, and one that lies
        // in the stretch of one file after that of the next, so each is named with the files this is
        // true of.
        private IEnumerable<string> WhyUnused(IReadOnlyList<Gap> gaps) {
            var nameOf = _files.ToDictionary(file => file.FileId, file => file.FileName);
            string Place(List<(AutomaticRtCorrectionAnchorAudit Anchor, GapPlace Place)> items) {
                var places = items.GroupBy(item => item.Place).OrderBy(place => place.Key).ToList();
                return places.Count == 1 && items.Count == gaps.Count
                    ? Where(places[0].Key) + (gaps.Count == 1 ? " the stretch" : " each file's stretch")
                    : string.Join(", and ", places.Select((place, index) => $"{Where(place.Key)} {(index == 0 ? "the stretch" : "that")} of {Names(place.Select(item => nameOf[item.Anchor.FileId]))}"));
            }
            var sentences = gaps
                .SelectMany(gap => gap.Unused.Select(anchor => (Anchor: anchor, Place: gap.PlaceOf(anchor))))
                .GroupBy(item => (item.Anchor.AnchorId, Reason: WhyNotUsed(item.Anchor)))
                .Select(group => (group.Key.Reason, InFiles: group.Select(item => item.Anchor).ToList(), Place: Place(group.ToList())))
                .GroupBy(item => (item.Reason, item.Place, FileIds: string.Join(",", item.InFiles.Select(anchor => anchor.FileId))))
                .OrderBy(group => group.Key.Reason)
                .ThenBy(group => group.Min(item => item.InFiles[0].ReferenceRt))
                .ToList();
            foreach (var sentence in sentences) {
                var anchors = sentence.Select(item => item.InFiles).OrderBy(inFiles => inFiles[0].ReferenceRt).ToList();
                var one = anchors.Count == 1;
                var oneFile = anchors[0].Count == 1;
                var files = oneFile ? "this file" : "these files";
                var subject = $"{(anchors.All(inFiles => inFiles[0].Source == AutomaticRtCorrectionAnchorSource.User) ? "Your anchor" : "The anchor")}{(one ? string.Empty : "s")} {Names(anchors.Select(LabelMeasured))}, which {(one ? "lies" : "lie")} {sentence.Key.Place}, {(one ? "was" : "were")}";
                yield return sentence.Key.Reason switch {
                    UnusedReason.UnlikeOtherAnchors => $"{subject} found in {files} but not used, because {(one ? "its shift differs from that" : "their shifts differ from those")} at the {(oneFile ? "file's" : "files'")} other anchors.",
                    UnusedReason.OutOfOrder => $"{subject} found in {files} but not used, because with {(one ? "it" : "them")} the anchors would no longer be in the RT order of the reference file.",
                    UnusedReason.UnlikeCompoundsButClosest => $"{subject} found in {files} but not used, because the compounds around {(one ? "it do not share its shift, although the clear peaks closest to it do" : "them do not share their shifts, although the clear peaks closest to them do")}.",
                    UnusedReason.UnlikeCompoundsAround => $"{subject} found in {files} but not used, because the compounds around {(one ? "it do not have its shift. It may be another peak" : "them do not have their shifts. They may be other peaks")}.",
                    UnusedReason.Unclear => $"{subject} not used in {files}, because more than one peak fits.",
                    _ => $"{subject} not found in {files}.",
                };
            }
        }

        // The stretch is in the RT of the file, the label of an automatic anchor in that of the reference.
        private static string LabelMeasured(IReadOnlyList<AutomaticRtCorrectionAnchorAudit> inFiles) {
            var rts = inFiles.Where(anchor => anchor.OriginalRt is not null).OrderBy(anchor => anchor.OriginalRt).Select(anchor => Invariant($"{anchor.OriginalRt:0.00}")).ToList();
            var isTheLabels = rts.All(rt => rt == Invariant($"{inFiles[0].ReferenceRt:0.00}"));
            return Label(inFiles[0]) + (isTheLabels ? string.Empty : $" (measured at {rts[0]}{(rts[0] == rts[rts.Count - 1] ? string.Empty : " to " + rts[rts.Count - 1])} min)");
        }

        // Peaks that take no part in the correction can lie nearer to a refused anchor than the compounds
        // that refused it. Where they have its shift, it is hardly another peak. The page then says both,
        // since its table of the file's anchors gives the compounds that refused it as the reason.
        private UnusedReason? WhyNotUsed(AutomaticRtCorrectionAnchorAudit anchor) => ReasonOf(anchor) is var reason && reason == UnusedReason.UnlikeCompoundsAround && AgreesWithPeaks(anchor) == true
            ? UnusedReason.UnlikeCompoundsButClosest
            : reason;

        private static string Where(GapPlace place) => place switch {
            GapPlace.Before => "before",
            GapPlace.After => "after",
            _ => "in",
        };

        private enum UnusedReason {
            /// <summary>Found, but its shift does not fit the file's other anchors.</summary>
            UnlikeOtherAnchors,
            /// <summary>Found, but another used anchor would then come in the wrong order.</summary>
            OutOfOrder,
            /// <summary>Found, but the compounds around it do not have its shift, although the clear peaks closest to it do.</summary>
            UnlikeCompoundsButClosest,
            /// <summary>Found, but the compounds around it in the file do not have its shift, and no clear peaks confirm it.</summary>
            UnlikeCompoundsAround,
            NotFound,
            /// <summary>More than one peak fits.</summary>
            Unclear,
        }

        // Null when it is used, or left out for a reason that says nothing about the file's RTs.
        private static UnusedReason? ReasonOf(AutomaticRtCorrectionAnchorAudit anchor) => anchor.Status switch {
            "MadOutlier" => UnusedReason.UnlikeOtherAnchors,
            "NonMonotonic" => UnusedReason.OutOfOrder,
            "LocalOutlier" or "OffBothSides" => UnusedReason.UnlikeCompoundsAround,
            "Missing" => UnusedReason.NotFound,
            "Ambiguous" => UnusedReason.Unclear,
            _ => null,
        };

        /// <summary>Where an anchor lies that a gap has no use of: in the stretch, or between it and the next used anchor.</summary>
        private enum GapPlace {
            InStretch,
            Before,
            After,
        }

        private enum GapKind {
            /// <summary>An anchor there was found in the file, and its shift was refused.</summary>
            Rejected,
            /// <summary>An anchor there was not found in the file, or it was not clear which peak it is.</summary>
            NotFound,
            /// <summary>No anchor was chosen there.</summary>
            NoAnchor,
        }

        /// <summary>The place of a stretch among its file's anchors, and why none of them lies in it.</summary>
        private sealed class Gap {
            public Gap(AutomaticRtCorrectionMisfit misfit, IEnumerable<AutomaticRtCorrectionAnchorAudit> anchors, IReadOnlyList<AutomaticRtCorrectionAnchorAudit> used) {
                Misfit = misfit;
                Before = used.LastOrDefault(anchor => anchor.OriginalRt < misfit.Start);
                After = used.FirstOrDefault(anchor => anchor.OriginalRt > misfit.End);
                HoldsAnchor = used.Any(anchor => misfit.Start <= anchor.OriginalRt && anchor.OriginalRt <= misfit.End);
                var unused = anchors
                    .Where(anchor => !anchor.Used && KindOf(anchor) != GapKind.NoAnchor && Lies(anchor, Before?.OriginalRt, After?.OriginalRt, Before?.ReferenceRt, After?.ReferenceRt))
                    .ToList();
                // Those in the stretch itself say more than those between it and the next used anchor.
                var inStretch = unused.Where(anchor => PlaceOf(anchor) == GapPlace.InStretch).ToList();
                var nearest = inStretch.Count > 0 ? inStretch : unused;
                Kind = nearest.Select(KindOf).DefaultIfEmpty(GapKind.NoAnchor).Min();
                Unused = nearest.Where(anchor => KindOf(anchor) == Kind).ToList();
            }

            public AutomaticRtCorrectionMisfit Misfit { get; }
            /// <summary>The used anchor before the stretch; null when there is none.</summary>
            public AutomaticRtCorrectionAnchorAudit? Before { get; }
            /// <summary>The used anchor after the stretch; null when there is none.</summary>
            public AutomaticRtCorrectionAnchorAudit? After { get; }
            /// <summary>Whether a used anchor lies in the stretch itself.</summary>
            public bool HoldsAnchor { get; }
            public GapKind Kind { get; }
            /// <summary>The anchors there that were not used, of the kind that decides.</summary>
            public IReadOnlyList<AutomaticRtCorrectionAnchorAudit> Unused { get; }

            // A stretch begins and ends at a peak, which can be the anchor's own or one that elutes with
            // it, so what the page gives as the same RT is the same here.
            public GapPlace PlaceOf(AutomaticRtCorrectionAnchorAudit anchor) {
                const double sameRt = 0.005d;
                var rt = anchor.OriginalRt ?? anchor.ReferenceRt - Misfit.Uncorrected;
                return rt < Misfit.Start - sameRt ? GapPlace.Before : rt > Misfit.End + sameRt ? GapPlace.After : GapPlace.InStretch;
            }

            private static GapKind KindOf(AutomaticRtCorrectionAnchorAudit anchor) => ReasonOf(anchor) switch {
                UnusedReason.UnlikeOtherAnchors or UnusedReason.OutOfOrder or UnusedReason.UnlikeCompoundsAround => GapKind.Rejected,
                UnusedReason.NotFound or UnusedReason.Unclear => GapKind.NotFound,
                _ => GapKind.NoAnchor,
            };

            // A found anchor lies at its RT in the file, one that was not found at its RT in the reference.
            private static bool Lies(AutomaticRtCorrectionAnchorAudit anchor, double? from, double? to, double? referenceFrom, double? referenceTo) => anchor.OriginalRt is { } rt
                ? !(rt <= from) && !(rt >= to)
                : !double.IsNaN(anchor.ReferenceRt) && !(anchor.ReferenceRt <= referenceFrom) && !(anchor.ReferenceRt >= referenceTo);
        }

        private static string InNumbers(AutomaticRtCorrectionMisfit misfit) => Invariant($"{Rt(Math.Abs(misfit.Off))} min off after it, {Rt(Math.Abs(misfit.Uncorrected))} before, from {misfit.Start:0.00} to {misfit.End:0.00} min");

        private string FalseRow => _readsLibrary ? "a False row for it in your anchor library" : "an anchor library with a False row for it, in the Hybrid mode,";

        // An automatic anchor that lies among other compounds was judged by them. One that does not was
        // judged only against the file's few other anchors, which lets a wrong peak a few MS1 cycles
        // off pass, and in every file at once when it is wrong in the reference file. What such an
        // anchor leaves behind is a shift that jumps to the next anchor and back. The correction uses
        // it all the same; this only asks the person to look. Where the clear peaks near the anchor
        // were shifted as it is, the jump is real and there is nothing to look at.
        private void AddSuddenChanges(List<(bool Warning, string Text)> items) {
            var steps = _files
                .Where(file => !_blanks.Contains(file.FileId) && file.FileId != _reference?.FileId)
                .SelectMany(file => Steps(_anchorsOfFile[file.FileId].Where(anchor => anchor.Used && anchor.OriginalRt is not null).OrderBy(anchor => anchor.OriginalRt).ToList()))
                .ToList();
            bool IsSuddenStep(AutomaticRtCorrectionAnchorAudit from, AutomaticRtCorrectionAnchorAudit to) =>
                IsSudden(Shift(to) - Shift(from), Math.Max(from.Ms1CycleTime ?? 0d, to.Ms1CycleTime ?? 0d), UsualChange(steps, from.AnchorId, to.AnchorId));
            // An anchor that was shifted as the one on its one side is not what makes the shift jump on
            // the other, where the peaks confirm the next one.
            bool IsSuspect(AutomaticRtCorrectionAnchorAudit? before, AutomaticRtCorrectionAnchorAudit anchor, AutomaticRtCorrectionAnchorAudit? after) => IsUnconfirmed(anchor)
                && (before is null || after is null
                    || !(AgreesWithPeaks(after) == true && !IsSuddenStep(before, anchor) || AgreesWithPeaks(before) == true && !IsSuddenStep(anchor, after)));
            // Compounds near one of two anchors farther apart than this cannot lie near the other.
            var near = 2d * _parameter.LocalSupportRtWindow;
            var jumps = steps
                .Where(step => step.Minutes <= near && IsSuddenStep(step.From, step.To))
                .Select(step => new Jump(
                    step.To,
                    new[] { (Anchor: step.From, IsSuspect: IsSuspect(step.Previous, step.From, step.To)), (Anchor: step.To, IsSuspect: IsSuspect(step.From, step.To, step.Next)) }.Where(item => item.IsSuspect).Select(item => item.Anchor).ToArray(),
                    step.Change,
                    Invariant($"{Signed(step.Change)} min from {step.From.ReferenceRt:0.00} to {step.To.ReferenceRt:0.00} min")))
                .Where(jump => jump.Unconfirmed.Length > 0)
                .ToList();
            var jumpsAt = new HashSet<AutomaticRtCorrectionAnchorAudit>(jumps.SelectMany(jump => jump.Unconfirmed));
            // Farther from its neighbours, an anchor is held against the line between them.
            jumps.AddRange(steps
                .Where(step => step.Next is not null && IsSuspect(step.From, step.To, step.Next) && !jumpsAt.Contains(step.To))
                .Select(step => (Anchor: step.To, Off: OffTheLine(step.From, step.To, step.Next!)))
                .Where(item => IsSudden(item.Off, item.Anchor.Ms1CycleTime ?? 0d, UsualChange(steps, item.Anchor.AnchorId, item.Anchor.AnchorId)))
                .Select(item => new Jump(item.Anchor, new[] { item.Anchor }, item.Off, $"{Signed(item.Off)} min off the line between the anchors next to it")));

            // One item per anchor, the one with the most files first; a jump there and back is one jump.
            while (jumps.Count > 0) {
                var at = jumps
                    .SelectMany(jump => jump.Unconfirmed.Select(anchor => (anchor.AnchorId, anchor.ReferenceRt, jump.Anchor.FileId)))
                    .GroupBy(item => (item.AnchorId, item.ReferenceRt))
                    .OrderByDescending(group => group.Select(item => item.FileId).Distinct().Count())
                    // Of two anchors with one jump between them, the one the shift comes back from.
                    .ThenByDescending(group => group.Count())
                    .ThenBy(group => group.Key.ReferenceRt)
                    .First().Key.AnchorId;
                var ofAnchor = jumps.Where(jump => jump.Unconfirmed.Any(anchor => anchor.AnchorId == at)).ToList();
                jumps.RemoveAll(ofAnchor.Contains);
                var ofFiles = ofAnchor.GroupBy(jump => jump.Anchor.FileId).Select(group => group.OrderByDescending(jump => Math.Abs(jump.Change)).First()).ToList();
                // Jumps on one side only, always to the same other anchor that nothing confirms
                // either, do not say which of the two is the wrong one.
                var unconfirmed = ofAnchor.SelectMany(jump => jump.Unconfirmed).GroupBy(anchor => anchor.AnchorId).Select(group => group.First()).OrderBy(anchor => anchor.ReferenceRt).ToList();
                var isPair = unconfirmed.Count == 2 && ofAnchor.All(jump => jump.Unconfirmed.Length == 2);
                items.Add((true, (isPair
                        ? $"The shift jumps between the automatic anchors {Label(unconfirmed[0])} and {Label(unconfirmed[1])}"
                        : $"The shift jumps at the automatic anchor {Label(unconfirmed.First(anchor => anchor.AnchorId == at))}")
                    + $" in {Files(ofFiles.Count)}: {Names(ofFiles.Select(jump => $"{jump.Anchor.FileName} ({jump.Text})"))}. "
                    + (ofAnchor.Any(jump => jump.Unconfirmed.Any(anchor => AgreesWithPeaks(anchor) == false))
                        ? $"Other peaks near {(isPair ? "them" : "it")} suggest another shift. "
                        : $"Too few other compounds lie near {(isPair ? "them" : "it")} to say whether this is right. ")
                    + $"Look at {(isPair ? "their peaks" : "its peak")} in {(ofFiles.Count == 1 ? "this file" : "these files")}; if {(isPair ? "one" : "it")} is wrong, {FalseRow} keeps it out."));
            }
        }

        private sealed class Jump {
            public Jump(AutomaticRtCorrectionAnchorAudit anchor, AutomaticRtCorrectionAnchorAudit[] unconfirmed, double change, string text) {
                Anchor = anchor;
                Unconfirmed = unconfirmed;
                Change = change;
                Text = text;
            }
            public AutomaticRtCorrectionAnchorAudit Anchor { get; }
            /// <summary>The automatic anchors of the jump that too few compounds near them could confirm: one or two.</summary>
            public AutomaticRtCorrectionAnchorAudit[] Unconfirmed { get; }
            public double Change { get; }
            public string Text { get; }
        }

        private sealed class Step {
            public Step(AutomaticRtCorrectionAnchorAudit? previous, AutomaticRtCorrectionAnchorAudit from, AutomaticRtCorrectionAnchorAudit to, AutomaticRtCorrectionAnchorAudit? next) {
                Previous = previous;
                From = from;
                To = to;
                Next = next;
            }
            /// <summary>The anchor before <see cref="From"/>; null when that is the file's first.</summary>
            public AutomaticRtCorrectionAnchorAudit? Previous { get; }
            public AutomaticRtCorrectionAnchorAudit From { get; }
            public AutomaticRtCorrectionAnchorAudit To { get; }
            /// <summary>The anchor after <see cref="To"/>; null when that is the file's last.</summary>
            public AutomaticRtCorrectionAnchorAudit? Next { get; }
            public double Change => Shift(To) - Shift(From);
            public double Minutes => To.OriginalRt!.Value - From.OriginalRt!.Value;
        }

        // A file's used anchors, in RT order, as the steps between them.
        private static IEnumerable<Step> Steps(IReadOnlyList<AutomaticRtCorrectionAnchorAudit> anchors) => Enumerable.Range(1, Math.Max(0, anchors.Count - 1))
            .Select(index => new Step(index > 1 ? anchors[index - 2] : null, anchors[index - 1], anchors[index], index + 1 < anchors.Count ? anchors[index + 1] : null));

        // A user anchor is the person's own; an automatic one that enough compounds near it agree with
        // is confirmed. One in a stretch the correction does not fit is said there.
        private bool IsUnconfirmed(AutomaticRtCorrectionAnchorAudit anchor) => anchor.Source == AutomaticRtCorrectionAnchorSource.Automatic
            && anchor.OutlierTest != "Local"
            && AgreesWithPeaks(anchor) != true
            && !_misfitsOfFile[anchor.FileId].Any(misfit => misfit.Start <= anchor.OriginalRt && anchor.OriginalRt <= misfit.End);

        private bool? AgreesWithPeaks(AutomaticRtCorrectionAnchorAudit anchor) => _fit.Agrees(anchor.FileId, anchor.OriginalRt!.Value, Shift(anchor));

        // An unknown MS1 cycle (0) says nothing about how much of a change is rounding.
        private bool IsSudden(double change, double cycle, double usualChange) => cycle > 0d
            && Math.Abs(change) > Math.Max(_fit.SmallestThatMatters, Math.Max(MinimumCyclesOfSuddenChange * cycle, SuddenAgainstUsualChange * usualChange));

        // The median change between two neighbouring anchors over all files, without the steps to or
        // from the judged anchors: these would hide themselves when they are wrong in most files.
        private static double UsualChange(IEnumerable<Step> steps, int anchorId, int otherAnchorId) {
            var changes = steps
                .Where(step => step.From.AnchorId != anchorId && step.From.AnchorId != otherAnchorId && step.To.AnchorId != anchorId && step.To.AnchorId != otherAnchorId)
                .Select(step => Math.Abs(step.Change))
                .OrderBy(change => change)
                .ToList();
            return changes.Count == 0 ? 0d : (changes[(changes.Count - 1) / 2] + changes[changes.Count / 2]) / 2d;
        }

        private static double OffTheLine(AutomaticRtCorrectionAnchorAudit before, AutomaticRtCorrectionAnchorAudit anchor, AutomaticRtCorrectionAnchorAudit after) {
            var share = (anchor.OriginalRt!.Value - before.OriginalRt!.Value) / (after.OriginalRt!.Value - before.OriginalRt!.Value);
            return Shift(anchor) - (Shift(before) + share * (Shift(after) - Shift(before)));
        }

        private static double Shift(AutomaticRtCorrectionAnchorAudit anchor) => anchor.ReferenceRt - anchor.OriginalRt!.Value;

        private List<double> ShiftsInOtherFiles(IEnumerable<AutomaticRtCorrectionAnchorAudit> anchors) => anchors
            .Where(anchor => !_blanks.Contains(anchor.FileId) && anchor.OriginalRt is not null && !double.IsNaN(anchor.ReferenceRt))
            .Select(Shift)
            .ToList();

        // With the two or three anchors a person usually names, the correction's outlier test has too
        // little to judge a Blank's peak by. The other files' shifts at the same anchor say more: a
        // Blank beyond them by more than they differ among themselves may hold another peak. The
        // correction uses the peak all the same; this only asks the person to look.
        private IEnumerable<AutomaticRtCorrectionAnchorAudit> FarOutside(IEnumerable<AutomaticRtCorrectionAnchorAudit> group) {
            var anchors = group.ToList();
            var others = ShiftsInOtherFiles(anchors);
            if (others.Count < 2) {
                yield break;
            }
            double low = others.Min(), high = others.Max();
            foreach (var anchor in anchors.Where(anchor => _blanks.Contains(anchor.FileId) && anchor.Used && !anchor.OutlierFlagged && anchor.OriginalRt is not null)) {
                var beyond = Math.Max(low - Shift(anchor), Shift(anchor) - high);
                if (beyond > Math.Max(high - low, MinimumCyclesFarOutside * (anchor.Ms1CycleTime ?? 0d))) {
                    yield return anchor;
                }
            }
        }

        private void ReferenceFile() {
            _html.Append("<section>\n<h2>Reference file</h2>\n");
            if (_reference is null) {
                _html.Append("</section>\n");
                return;
            }
            _html.Append("<p><strong>").Append(Encode(_reference.FileName)).Append("</strong> (file ID ").Append(Number(_reference.FileId)).Append("). ").Append(Encode(WhyReference(_reference))).Append("</p>\n");
            Paragraph("", "The alignment uses the same file as its reference, whichever file the alignment settings name.");
            _html.Append("</section>\n");
        }

        private string WhyReference(AutomaticRtCorrectionFileAudit reference) {
            var others = _files.Where(file => file.FileType != AnalysisFileType.Blank && file.FileId != reference.FileId).ToList();
            switch (_result.ReferenceSelection) {
                case AutomaticAlignmentRetentionTimeCorrectionResult.ReferenceSelectionRequested:
                    return "It is the file named as the reference in the settings of the automatic RT correction.";
                case AutomaticAlignmentRetentionTimeCorrectionResult.ReferenceSelectionByLibraryRt:
                    var why = Invariant($"It was chosen automatically, among the files that are not Blanks, as the one with the most of your anchors found ({reference.UserAnchorsDetected})");
                    var equals = others
                        .Where(file => file.UserAnchorsDetected == reference.UserAnchorsDetected && file.LibraryRtDeviation is not null)
                        .OrderBy(file => file.LibraryRtDeviation)
                        .ToList();
                    if (equals.Count == 0 || reference.LibraryRtDeviation is null) {
                        return why + ".";
                    }
                    return why + Invariant($" and, of the {equals.Count + 1} files with that many, the one whose anchors lie closest to the RTs in your anchor library: {Percent(reference.LibraryRtDeviation)} of the RT tolerance away (median). Next closest: {equals[0].FileName}, {Percent(equals[0].LibraryRtDeviation)}.");
                case AutomaticAlignmentRetentionTimeCorrectionResult.ReferenceSelectionAutomatic:
                    var next = others.OrderByDescending(file => file.ReferenceScore).FirstOrDefault();
                    return Invariant($"It was chosen automatically, among the files that are not Blanks, as the one whose good peaks cover the run best and whose RTs lie most in the middle of all files (score {reference.ReferenceScore:0.000} of 1")
                        + (next is null ? ")." : Invariant($"; next best: {next.FileName}, {next.ReferenceScore:0.000})."));
                default:
                    return string.Empty;
            }
        }

        private static string Percent(double? share) => share is { } value ? (value * 100d).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "?";

        private void Anchors() {
            if (_anchors.Count == 0) {
                return;
            }
            var blanks = _blanks;
            var failed = _header.Failure is not null;
            _html.Append("<section>\n<h2>Anchors</h2>\n");
            Paragraph("", _result.AnchorMode switch {
                AutomaticRtCorrectionAnchorMode.UserOnly => "Only the anchors you named in the anchor library were used.",
                AutomaticRtCorrectionAnchorMode.Hybrid => "The anchors you named in the anchor library were used, and MS-DIAL added automatic ones, peaks found in most files, in the parts of the run your anchors leave empty.",
                _ => "MS-DIAL chose the anchors itself: good peaks found in most files, spread over the run.",
            });
            _html.Append("<div class=\"scroll\"><table>\n<thead><tr><th>Anchor</th><th>Source</th><th class=\"n\">m/z</th>")
                .Append(failed ? "<th class=\"n\">Library RT (min)</th>" : "<th class=\"n\">RT in the reference (min)</th>")
                .Append("<th class=\"n\">Found in</th>").Append(blanks.Count > 0 ? "<th class=\"n\">Blanks found in</th>" : string.Empty)
                .Append(failed ? string.Empty : "<th class=\"n\">Used in</th>")
                .Append("<th class=\"n\">Measured RT, lowest to highest (min)</th></tr></thead>\n<tbody>\n");
            foreach (var group in _anchors) {
                var anchor = group.First();
                var found = group.Where(item => item.OriginalRt is not null).ToList();
                var nonBlankCount = _files.Count - blanks.Count;
                _html.Append("<tr><td>").Append(Encode(Label(anchor))).Append("</td><td class=\"k\">").Append(anchor.Source == AutomaticRtCorrectionAnchorSource.User ? "Your library" : "Automatic")
                    .Append("</td><td class=\"n\">").Append(anchor.Mass.ToString("0.0000", CultureInfo.InvariantCulture))
                    .Append("</td><td class=\"n\">").Append(failed ? anchor.LibraryRt is { } library ? Rt(library) : string.Empty : double.IsNaN(anchor.ReferenceRt) ? "not found" : Rt(anchor.ReferenceRt))
                    .Append("</td><td class=\"n\">").Append(Number(found.Count(item => !blanks.Contains(item.FileId)))).Append(" of ").Append(Number(nonBlankCount));
                if (blanks.Count > 0) {
                    _html.Append("</td><td class=\"n\">").Append(Number(found.Count(item => blanks.Contains(item.FileId)))).Append(" of ").Append(Number(blanks.Count));
                }
                if (!failed) {
                    _html.Append("</td><td class=\"n\">").Append(Number(group.Count(item => item.Used))).Append(" of ").Append(Number(_files.Count));
                }
                _html.Append("</td><td class=\"n\">").Append(found.Count == 0 ? "" : Rt(found.Min(item => item.OriginalRt!.Value)) + " to " + Rt(found.Max(item => item.OriginalRt!.Value))).Append("</td></tr>\n");
            }
            _html.Append("</tbody></table></div>\n</section>\n");
        }

        // An automatic anchor has no name; its m/z and RT say which it is.
        private static string Label(AutomaticRtCorrectionAnchorAudit anchor) => anchor.Source == AutomaticRtCorrectionAnchorSource.User
            ? anchor.AnchorName
            : Invariant($"m/z {anchor.Mass:0.000} at {anchor.ReferenceRt:0.00} min");

        private void Shifts() {
            var curves = _files.ToDictionary(file => file.FileId, Curve);
            var runStart = Math.Min(0d, _files.Select(file => file.FirstScanRt ?? 0d).DefaultIfEmpty(0d).Min());
            var lastAnchor = _result.Anchors.Where(anchor => anchor.OriginalRt is not null).Select(anchor => anchor.OriginalRt!.Value).DefaultIfEmpty(1d).Max();
            var runEnd = Math.Max(lastAnchor * 1.02d, _files.Select(file => file.LastScanRt ?? 0d).DefaultIfEmpty(0d).Max());
            var largest = curves.Values.SelectMany(curve => curve).Select(point => Math.Abs(point.Shift)).DefaultIfEmpty(0d).Max();
            var x = Axis.Between(runStart, runEnd, 6);
            var y = Axis.Around(Math.Max(largest * 1.15d, 0.005d));

            _html.Append("<section>\n<h2>How far each file was moved</h2>\n");
            var used = _result.Anchors.Where(anchor => anchor.Used).ToList();
            var range = used.Count == 0 ? string.Empty : Invariant($" The anchors lie between {used.Min(anchor => anchor.ReferenceRt):0.0} and {used.Max(anchor => anchor.ReferenceRt):0.0} min; before the first and after the last, the shift stays as it is at that anchor, because nothing is known there.");
            Paragraph("", "Each line is one file's correction: above 0, its peaks were moved to a later RT; below 0, to an earlier one. Point at a line to see which file it is." + range);
            _html.Append("<div class=\"legend\"><span><i class=\"key s\"></i>Samples, QCs and standards</span>");
            if (_files.Any(file => file.FileType == AnalysisFileType.Blank)) {
                _html.Append("<span><i class=\"key b\"></i>Blanks</span>");
            }
            _html.Append("<span><i class=\"key r\"></i>Reference file (not moved)</span></div>\n");
            var plot = new Plot(_html, 760, 260, 62, 40, x, y);
            plot.Open("RT shift against RT, all files", "Measured RT (min)", "Shift (min)");
            foreach (var file in _files.OrderBy(file => file.ModelSource == AutomaticRtCorrectionModelSource.Reference ? 2 : file.FileType == AnalysisFileType.Blank ? 1 : 0)) {
                if (_result.Correction.TryGetModel(file.FileId, out _)) {
                    plot.Line(ClassOf(file), Extended(curves[file.FileId], x), file.FileName);
                }
            }
            plot.Close();

            _html.Append("<details").Append(_files.Count <= FilesShownOpen ? " open" : string.Empty).Append("><summary>One plot per file</summary>\n");
            _html.Append("<div class=\"legend\"><span><i class=\"dot user\"></i>Your anchor, used</span>")
                .Append(_result.Anchors.Any(anchor => anchor.Source == AutomaticRtCorrectionAnchorSource.Automatic) ? "<span><i class=\"dot auto\"></i>Automatic anchor, used</span>" : string.Empty)
                .Append("<span><i class=\"dot open\"></i>Found, not used</span>")
                .Append(_fit.Misfits.Count > 0 ? "<span><i class=\"dot peak\"></i>Other clear peaks, in the files where the correction moves some away</span>" : string.Empty)
                .Append("</div>\n<div class=\"grid\">\n");
            foreach (var file in _files) {
                FilePlot(file, curves[file.FileId], x, y);
            }
            _html.Append("</div>\n</details>\n</section>\n");
        }

        private void FilePlot(AutomaticRtCorrectionFileAudit file, List<(double Rt, double Shift)> curve, Axis x, Axis y) {
            _html.Append("<figure><figcaption><strong title=\"").Append(Encode(file.FileName)).Append("\">").Append(Encode(file.FileName)).Append("</strong><span>")
                .Append(Encode(ShortOutcome(file))).Append("</span></figcaption>\n");
            var plot = new Plot(_html, 236, 130, 44, 20, x.Thinned(3), y.Thinned(3));
            plot.Open("RT shift against RT, " + file.FileName, "", "");
            if (_misfitsOfFile[file.FileId].Any()) {
                plot.Points(_fit.ShiftsOf(file.FileId).Select(peak => (peak.OriginalRt, peak.Shift)));
            }
            if (curve.Count > 0) {
                plot.Line(ClassOf(file), Extended(curve, x), file.FileName);
            }
            foreach (var anchor in _anchorsOfFile[file.FileId].Where(anchor => anchor.OriginalRt is not null && !double.IsNaN(anchor.ReferenceRt)).OrderBy(anchor => anchor.Used)) {
                var shift = anchor.ReferenceRt - anchor.OriginalRt!.Value;
                plot.Marker(
                    !anchor.Used ? "open" : anchor.Source == AutomaticRtCorrectionAnchorSource.User ? "user" : "auto",
                    anchor.OriginalRt.Value, shift,
                    Invariant($"{Label(anchor)}: {Signed(shift)} min. {Explain(anchor)}"));
            }
            plot.Close();
            _html.Append("</figure>\n");
        }

        private string ShortOutcome(AutomaticRtCorrectionFileAudit file) => file.ModelSource switch {
            AutomaticRtCorrectionModelSource.Reference => "Reference file",
            AutomaticRtCorrectionModelSource.DetectedAnchors => Invariant($"{TypeOf(file)}, {file.UsedAnchorCount} anchors used"),
            AutomaticRtCorrectionModelSource.InterpolatedBlank or AutomaticRtCorrectionModelSource.NearestBlank => "Blank, moved as its neighbours",
            _ => TypeOf(file) + ", not corrected",
        };

        private static string TypeOf(AutomaticRtCorrectionFileAudit file) => file.FileType == AnalysisFileType.QC ? "QC" : file.FileType.ToString();
        private static string ClassOf(AutomaticRtCorrectionFileAudit file) => file.ModelSource == AutomaticRtCorrectionModelSource.Reference ? "r" : file.FileType == AnalysisFileType.Blank ? "b" : "s";

        // A map is linear between the anchors it was drawn through; a Blank's between two others' is
        // linear between the anchors of both.
        private List<(double Rt, double Shift)> Curve(AutomaticRtCorrectionFileAudit file) {
            return _result.Correction.TryGetModel(file.FileId, out var model)
                ? Knots(model).Distinct().OrderBy(rt => rt).Select(rt => (rt, model.Correct(rt) - rt)).ToList()
                : new List<(double, double)>();
        }

        private static IEnumerable<double> Knots(IAlignmentRetentionTimeCorrectionModel model) => model is BlendedAlignmentRetentionTimeCorrectionModel blended
            ? Knots(blended.Left).Concat(Knots(blended.Right))
            : model.ControlPoints.Select(point => point.OriginalRt);

        private static List<(double X, double Y)> Extended(List<(double Rt, double Shift)> curve, Axis x) {
            var points = curve.Select(point => (X: point.Rt, Y: point.Shift)).ToList();
            points.Insert(0, (Math.Min(x.Minimum, points[0].X), points[0].Y));
            points.Add((Math.Max(x.Maximum, points[points.Count - 1].X), points[points.Count - 1].Y));
            return points;
        }

        private void Chromatograms() {
            var drawn = _anchors.Where(group => group.Any(anchor => anchor.Chromatogram is { Rts.Count: > 1 })).ToList();
            if (drawn.Count == 0) {
                return;
            }
            var failed = _header.Failure is not null;
            _html.Append("<section>\n<h2>Chromatograms of your anchors</h2>\n");
            Paragraph("", "The extracted ion chromatogram of each anchor you named, all files on top of one another. Each is drawn relative to the height of its own anchor peak, or, where the anchor was not found or is lower than a tenth of the anchor's median height, to that median, so that noise stays low."
                + (failed ? string.Empty : " An anchor that was used always lines up after the correction, because the correction is drawn through it. That is no independent proof: to judge the correction, look at other known compounds in the alignment result."));
            _html.Append("<div class=\"legend\"><span><i class=\"key s\"></i>Samples, QCs and standards</span>");
            if (_files.Any(file => file.FileType == AnalysisFileType.Blank)) {
                _html.Append("<span><i class=\"key b\"></i>Blanks</span>");
            }
            _html.Append(failed ? "</div>\n" : "<span><i class=\"key r\"></i>Reference file</span></div>\n");
            foreach (var group in drawn) {
                Chromatogram(group.ToList());
            }
            _html.Append("</section>\n");
        }

        private void Chromatogram(List<AutomaticRtCorrectionAnchorAudit> anchors) {
            var anchor = anchors[0];
            var fileOf = _files.ToDictionary(file => file.FileId);
            var recorded = anchors.Where(item => item.Chromatogram is { Rts.Count: > 1 }).ToList();
            // The reference and the files something was wrong with first, then the others in the analytical order.
            var order = _files.Select((file, index) => (file.FileId, index)).ToDictionary(pair => pair.FileId, pair => pair.index);
            var shown = recorded
                .OrderBy(item => item.FileId == _reference?.FileId ? 0 : !item.Used || item.OutlierFlagged || _farOutside.Contains(item) ? 1 : 2)
                .ThenBy(item => order[item.FileId])
                .Take(MaximumFilesPerChromatogram)
                .ToList();
            var found = recorded.Where(item => item.OriginalRt is not null).ToList();
            // The highest raw point of each file's anchor peak: the peak height of the audit is read
            // on the smoothed chromatogram and lies below it.
            var heights = found.ToDictionary(item => item.FileId, item => PeakOf(item).Height);
            var medianHeight = MedianOf(heights.Values);
            if (medianHeight <= 0d) {
                medianHeight = Math.Max(1d, recorded.Max(item => item.Chromatogram!.Intensities.Max()));
            }
            double Corrected(AutomaticRtCorrectionAnchorAudit item, double rt) => _result.Correction.Correct(item.FileId, rt);

            double low, high;
            if (found.Count > 0) {
                var tops = found.SelectMany(item => new[] { item.OriginalRt!.Value, Corrected(item, item.OriginalRt!.Value) }).ToList();
                var margin = Math.Max(0.1d, 1.5d * MedianOf(found.Select(item => PeakOf(item).Width)));
                low = tops.Min() - margin;
                high = tops.Max() + margin;
            }
            else {
                low = recorded.Min(item => item.Chromatogram!.Rts[0]);
                high = recorded.Max(item => item.Chromatogram!.Rts[item.Chromatogram!.Rts.Count - 1]);
            }
            var x = Axis.Between(low, high, 4, snap: false);
            // Room above the peaks for the reference line's label.
            var y = new Axis(0d, 1.2d, new[] { 0d, 0.5d, 1d });

            _html.Append("<h3>").Append(Encode(Label(anchor))).Append("</h3>\n<p class=\"sub\">m/z ").Append(anchor.Mass.ToString("0.0000", CultureInfo.InvariantCulture))
                .Append(". Found in ").Append(Number(found.Count)).Append(" of ").Append(Number(anchors.Count)).Append(" files.");
            if (found.Count > 0) {
                _html.Append(" RT difference between the files: ").Append(Spread(found.Select(item => item.OriginalRt!.Value))).Append(" min measured");
                _html.Append(_header.Failure is null ? ", " + Spread(found.Select(item => Corrected(item, item.OriginalRt!.Value))) + " min corrected." : ".");
            }
            else {
                _html.Append(" The files are drawn relative to the highest point of them all.");
            }
            if (shown.Count < recorded.Count) {
                _html.Append(" The plots show ").Append(Number(shown.Count)).Append(" of ").Append(Number(recorded.Count)).Append(" files: the reference, those where the anchor was not used, then the analytical order.");
            }
            _html.Append("</p>\n<div class=\"pair\">\n");
            foreach (var corrected in _header.Failure is null ? new[] { false, true } : new[] { false }) {
                _html.Append("<figure><figcaption><strong>").Append(corrected ? "After the correction" : "As measured").Append("</strong></figcaption>\n");
                var plot = new Plot(_html, 372, 210, 40, 40, x, y);
                plot.Open((corrected ? "Corrected" : "Measured") + " chromatograms of " + Label(anchor), corrected ? "Corrected RT (min)" : "Measured RT (min)", "");
                if (!double.IsNaN(anchor.ReferenceRt)) {
                    plot.Guide(anchor.ReferenceRt, Invariant($"Reference {Rt(anchor.ReferenceRt)}"));
                }
                foreach (var item in shown.OrderBy(item => item.FileId == _reference?.FileId ? 2 : fileOf[item.FileId].FileType == AnalysisFileType.Blank ? 1 : 0).ThenBy(item => order[item.FileId])) {
                    // A peak this much lower than the others' is noise or carry-over: drawn at its
                    // own height it would look like the anchor.
                    var scale = heights.TryGetValue(item.FileId, out var height) && height >= 0.1d * medianHeight ? height : medianHeight;
                    plot.Line(ClassOf(fileOf[item.FileId]), Trace(item.Chromatogram!, rt => corrected ? Corrected(item, rt) : rt, scale, low, high),
                        item.OriginalRt is { } rt
                            ? Invariant($"{item.FileName}: {Rt(rt)} min measured{(_header.Failure is null ? $", {Rt(Corrected(item, rt))} min corrected" : string.Empty)}, height {item.PeakHeight:0}")
                            : item.FileName + ": not found");
                }
                plot.Close();
                _html.Append("</figure>\n");
            }
            _html.Append("</div>\n");
        }

        private static string Spread(IEnumerable<double> values) {
            var list = values.ToList();
            return Rt(list.Max() - list.Min());
        }

        // The points between low and high, and the one outside each end; the highest of each group of
        // points when there are more than can be told apart.
        private static List<(double X, double Y)> Trace(AutomaticRtCorrectionAnchorChromatogram chromatogram, Func<double, double> toX, double scale, double low, double high) {
            var points = Enumerable.Range(0, chromatogram.Rts.Count)
                .Select(index => (X: toX(chromatogram.Rts[index]), Y: chromatogram.Intensities[index] / scale))
                .ToList();
            var first = Math.Max(0, points.FindIndex(point => point.X >= low) - 1);
            var last = points.FindLastIndex(point => point.X <= high);
            last = last < 0 ? points.Count - 1 : Math.Min(points.Count - 1, last + 1);
            points = first <= last ? points.GetRange(first, last - first + 1) : points;
            var step = (points.Count + MaximumPointsPerChromatogram - 1) / MaximumPointsPerChromatogram;
            return step <= 1 ? points : points
                .Select((point, index) => (point, index))
                .GroupBy(pair => pair.index / step)
                .Select(group => group.OrderByDescending(pair => pair.point.Y).First().point)
                .ToList();
        }

        // The width of the anchor's peak at a tenth of its height, and its highest raw point.
        private static (double Width, double Height) PeakOf(AutomaticRtCorrectionAnchorAudit anchor) {
            var rts = anchor.Chromatogram!.Rts;
            var intensities = anchor.Chromatogram.Intensities;
            var top = 0;
            for (var index = 1; index < rts.Count; index++) {
                if (Math.Abs(rts[index] - anchor.OriginalRt!.Value) < Math.Abs(rts[top] - anchor.OriginalRt.Value)) {
                    top = index;
                }
            }
            var limit = intensities[top] * 0.1f;
            int left = top, right = top;
            while (left > 0 && intensities[left] > limit) left--;
            while (right < rts.Count - 1 && intensities[right] > limit) right++;
            return (rts[right] - rts[left], Enumerable.Range(left, right - left + 1).Max(index => intensities[index]));
        }

        private static double MedianOf(IEnumerable<double> values) {
            var ordered = values.OrderBy(value => value).ToList();
            return ordered.Count == 0 ? 0d : (ordered[(ordered.Count - 1) / 2] + ordered[ordered.Count / 2]) / 2d;
        }

        private void Details() {
            _html.Append("<section>\n<h2>Every file and anchor</h2>\n");
            Paragraph("", "In the analytical order given for the files. Open a file to see each anchor, whether it was found and used, and why.");
            foreach (var file in _files) {
                var anchors = _anchorsOfFile[file.FileId].ToList();
                // After a failure no file is corrected, and none stands out.
                var problem = _header.Failure is null && (_misfitsOfFile[file.FileId].Any() || file.ModelSource == AutomaticRtCorrectionModelSource.Uncorrected || anchors.Any(anchor => anchor.OutlierFlagged || _farOutside.Contains(anchor)));
                _html.Append("<details").Append(_files.Count <= FilesShownOpen && problem ? " open" : string.Empty).Append("><summary><strong>").Append(Encode(file.FileName)).Append("</strong> <span class=\"sub\">")
                    .Append(Encode(Invariant($"file ID {file.FileId}, batch {file.AnalysisBatch}, order {file.AnalyticalOrder}. {(_header.Failure is null ? ShortOutcome(file) : TypeOf(file))}"))).Append("</span></summary>\n");
                Paragraph("", LongOutcome(file));
                foreach (var misfit in _misfitsOfFile[file.FileId]) {
                    Paragraph("", Invariant($"The correction moves its peaks away from the reference file's in one stretch: {InNumbers(misfit)}."));
                }
                if (anchors.Count > 0) {
                    _html.Append("<div class=\"scroll\"><table>\n<thead><tr><th>Anchor</th><th>Found</th><th class=\"n\">Measured RT (min)</th><th class=\"n\">Peak height</th><th class=\"n\">Shift (min)</th><th>Used</th><th>Why</th></tr></thead>\n<tbody>\n");
                    foreach (var anchor in anchors) {
                        var shift = anchor.OriginalRt is { } rt && !double.IsNaN(anchor.ReferenceRt) ? Signed(anchor.ReferenceRt - rt) : string.Empty;
                        _html.Append("<tr><td>").Append(Encode(Label(anchor))).Append("</td><td>").Append(anchor.OriginalRt is null ? "No" : "Yes")
                            .Append("</td><td class=\"n\">").Append(anchor.OriginalRt is { } original ? Rt(original) : string.Empty)
                            .Append("</td><td class=\"n\">").Append(anchor.PeakHeight is { } height ? height.ToString("#,0", CultureInfo.InvariantCulture) : string.Empty)
                            .Append("</td><td class=\"n\">").Append(shift)
                            .Append("</td><td>").Append(anchor.Used ? "Yes" : "No").Append("</td><td>").Append(Encode(Explain(anchor)))
                            .Append(_farOutside.Contains(anchor) ? " Its shift lies far outside those of the other files." : string.Empty).Append("</td></tr>\n");
                    }
                    _html.Append("</tbody></table></div>\n");
                }
                _html.Append("</details>\n");
            }
            _html.Append("</section>\n");
        }

        private static string LongOutcome(AutomaticRtCorrectionFileAudit file) => file.ModelSource switch {
            AutomaticRtCorrectionModelSource.Reference => "The reference file. Its RTs are not changed.",
            AutomaticRtCorrectionModelSource.DetectedAnchors => Invariant($"Corrected with {file.UsedAnchorCount} of its own anchors. Shift at the anchors: median {Rt(file.MedianAbsoluteOffset)}, largest {Rt(file.MaximumAbsoluteOffset)} min. {file.Note}").TrimEnd(),
            AutomaticRtCorrectionModelSource.Uncorrected when file.Note.StartsWith("Not corrected", StringComparison.Ordinal) => file.Note,
            AutomaticRtCorrectionModelSource.Uncorrected => "Not corrected. " + file.Note,
            _ => $"Moved as the files next to it in the analytical order. {file.Note} That order is the one given for the files, not one read from the raw data: if the files were injected in another order, correct it in the file properties and align again.",
        };

        private void Settings() {
            _html.Append("<section>\n<h2>Settings and files</h2>\n<div class=\"scroll\"><table>\n<tbody>\n");
            void Row(string name, string value) => _html.Append("<tr><th scope=\"row\">").Append(Encode(name)).Append("</th><td>").Append(Encode(value)).Append("</td></tr>\n");
            Row("Anchor mode", _result.AnchorMode switch {
                AutomaticRtCorrectionAnchorMode.UserOnly => "User only",
                AutomaticRtCorrectionAnchorMode.Hybrid => "Hybrid (yours and automatic)",
                _ => "Automatic",
            });
            if (_readsLibrary) {
                Row("Anchor library", _header.AnchorLibrary);
                Row("Anchor library SHA-256", _header.AnchorLibrarySha256);
                Row("Peak taken when an anchor's window holds several", _parameter.AnchorPeakSelectionMode switch {
                    RetentionTimeCorrectionPeakSelectionMode.ClosestToReferenceRt => "The one closest to the library RT",
                    RetentionTimeCorrectionPeakSelectionMode.Weighted => Invariant($"The best of height and RT together (RT weight {_parameter.AnchorPeakSelectionRtWeight})"),
                    _ => "The highest",
                });
            }
            Row("Reference file", _parameter.ReferenceFileId >= 0 ? "Named in the settings" : "Chosen automatically");
            Row("Anchors the reference file needs", Number(_parameter.MinimumAnchorCount));
            Row("Anchors at most", Number(_parameter.MaximumAnchorCount));
            Row("Outlier test", _parameter.OutlierMadThreshold > 0f
                ? Invariant($"On (threshold {_parameter.OutlierMadThreshold}, compared within {_parameter.LocalSupportRtWindow} min)")
                : "Off");
            Row("Blanks without usable anchors of their own", _parameter.InterpolateBlankByAnalyticalOrder ? "Moved as the files next to them in the analytical order given for the files" : "Not corrected");
            Row("The same numbers as tables", $"{AutomaticAlignmentRetentionTimeCorrectionResult.SummaryFileName}, {AutomaticAlignmentRetentionTimeCorrectionResult.AnchorsFileName}"
                + (_result.Exclusions.Count > 0 ? $", {AutomaticAlignmentRetentionTimeCorrectionResult.ExclusionsFileName}" : string.Empty));
            _html.Append("</tbody></table></div>\n</section>\n");
        }

        private void Paragraph(string cssClass, string text) {
            _html.Append(cssClass.Length == 0 ? "<p>" : $"<p class=\"{cssClass}\">").Append(Encode(text)).Append("</p>\n");
        }

        private static string Names(IEnumerable<string> names) {
            var all = names.ToList();
            return string.Join(", ", all.Take(MaximumNamesInSentence)) + (all.Count > MaximumNamesInSentence ? $" and {Number(all.Count - MaximumNamesInSentence)} more" : string.Empty);
        }
    }

    private sealed class Axis {
        public Axis(double minimum, double maximum, IReadOnlyList<double> ticks) {
            Minimum = minimum;
            Maximum = maximum;
            Ticks = ticks;
        }

        public double Minimum { get; }
        public double Maximum { get; }
        public IReadOnlyList<double> Ticks { get; }

        /// <summary>Round ticks, about <paramref name="count"/> of them; the axis ends at them when <paramref name="snap"/> is true.</summary>
        public static Axis Between(double minimum, double maximum, int count, bool snap = true) {
            if (!(maximum > minimum)) {
                maximum = minimum + 1d;
            }
            var step = NiceStep((maximum - minimum) / count);
            var first = (long)Math.Ceiling(minimum / step - 1e-9);
            var last = (long)Math.Floor(maximum / step + 1e-9);
            if (snap) {
                first = (long)Math.Floor(minimum / step + 1e-9);
            }
            var ticks = new List<double>();
            for (var index = first; index <= last; index++) {
                ticks.Add(index * step);
            }
            return new Axis(snap ? first * step : minimum, maximum, ticks);
        }

        /// <summary>From -<paramref name="extent"/> to <paramref name="extent"/>, with a tick at 0.</summary>
        public static Axis Around(double extent) {
            var step = NiceStep(extent / 2d);
            var count = (int)Math.Floor(extent / step + 1e-9);
            return new Axis(-extent, extent, Enumerable.Range(-count, 2 * count + 1).Select(index => index * step).ToList());
        }

        public Axis Thinned(int count) {
            if (Ticks.Count <= count) {
                return this;
            }
            // Keeps 0 on an axis around it: the middle tick and those an equal number of steps away.
            if (Minimum == -Maximum) {
                return new Axis(Minimum, Maximum, new[] { Ticks[0], 0d, Ticks[Ticks.Count - 1] });
            }
            var every = (Ticks.Count + count - 3) / (count - 1);
            return new Axis(Minimum, Maximum, Ticks.Where((_, index) => index % every == 0).ToList());
        }

        public string Label(double tick) {
            var step = Ticks.Count > 1 ? Ticks[1] - Ticks[0] : Math.Abs(tick);
            var decimals = step <= 0d ? 0 : Math.Max(0, (int)Math.Ceiling(-Math.Log10(step) - 1e-9));
            return (Math.Abs(tick) < step * 1e-6 ? 0d : tick).ToString("F" + Math.Min(6, decimals).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        private static double NiceStep(double raw) {
            var power = Math.Pow(10d, Math.Floor(Math.Log10(raw)));
            var fraction = raw / power;
            return (fraction <= 1d ? 1d : fraction <= 2d ? 2d : fraction <= 5d ? 5d : 10d) * power;
        }
    }

    private sealed class Plot {
        private const int Top = 10;
        private const int Right = 10;
        private readonly StringBuilder _html;
        private readonly int _width;
        private readonly int _height;
        private readonly int _left;
        private readonly int _bottom;
        private readonly Axis _x;
        private readonly Axis _y;

        public Plot(StringBuilder html, int width, int height, int left, int bottom, Axis x, Axis y) {
            _html = html;
            _width = width;
            _height = height;
            _left = left;
            _bottom = bottom;
            _x = x;
            _y = y;
        }

        private double PlotRight => _width - Right;
        private double PlotBottom => _height - _bottom;
        private double X(double value) => _left + (value - _x.Minimum) / (_x.Maximum - _x.Minimum) * (PlotRight - _left);
        private double Y(double value) => PlotBottom - (value - _y.Minimum) / (_y.Maximum - _y.Minimum) * (PlotBottom - Top);

        public void Open(string description, string xTitle, string yTitle) {
            _html.Append(Invariant($"<svg width=\"{_width}\" height=\"{_height}\" viewBox=\"0 0 {_width} {_height}\" role=\"img\" aria-label=\"{Encode(description)}\">\n"));
            foreach (var tick in _y.Ticks) {
                var y = Coordinate(Y(tick));
                _html.Append($"<line class=\"{(tick == 0d ? "axis" : "tick")}\" x1=\"{_left}\" x2=\"{Coordinate(PlotRight)}\" y1=\"{y}\" y2=\"{y}\"/>")
                    .Append($"<text class=\"y\" x=\"{_left - 6}\" y=\"{Coordinate(Y(tick) + 4)}\">{_y.Label(tick)}</text>\n");
            }
            foreach (var tick in _x.Ticks) {
                _html.Append($"<text class=\"x\" x=\"{Coordinate(X(tick))}\" y=\"{Coordinate(PlotBottom + 15)}\">{_x.Label(tick)}</text>\n");
            }
            if (xTitle.Length > 0) {
                _html.Append($"<text class=\"x\" x=\"{Coordinate((_left + PlotRight) / 2)}\" y=\"{_height - 6}\">{Encode(xTitle)}</text>\n");
            }
            if (yTitle.Length > 0) {
                _html.Append($"<text class=\"x\" transform=\"translate(12 {Coordinate((Top + PlotBottom) / 2)}) rotate(-90)\">{Encode(yTitle)}</text>\n");
            }
            // An inner drawing area of its own cuts off what lies outside the axes.
            _html.Append($"<svg x=\"{_left}\" y=\"{Top}\" width=\"{Coordinate(PlotRight - _left)}\" height=\"{Coordinate(PlotBottom - Top)}\" viewBox=\"{_left} {Top} {Coordinate(PlotRight - _left)} {Coordinate(PlotBottom - Top)}\">\n");
        }

        public void Line(string cssClass, IReadOnlyList<(double X, double Y)> points, string title) {
            _html.Append($"<polyline class=\"{cssClass}\" points=\"");
            for (var index = 0; index < points.Count; index++) {
                _html.Append(index == 0 ? string.Empty : " ").Append(Coordinate(X(points[index].X))).Append(',').Append(Coordinate(Y(points[index].Y)));
            }
            _html.Append("\"><title>").Append(Encode(title)).Append("</title></polyline>\n");
        }

        // Many small dots as one path: a line of no length with round ends each.
        public void Points(IEnumerable<(double X, double Y)> points) {
            _html.Append("<path class=\"peaks\" d=\"");
            foreach (var (x, y) in points) {
                _html.Append('M').Append(Coordinate(X(x))).Append(' ').Append(Coordinate(Y(y))).Append("h0");
            }
            _html.Append("\"/>\n");
        }

        public void Guide(double x, string label) {
            var position = X(x);
            var atRight = position > (_left + PlotRight) / 2;
            _html.Append($"<line class=\"guide\" x1=\"{Coordinate(position)}\" x2=\"{Coordinate(position)}\" y1=\"{Top}\" y2=\"{Coordinate(PlotBottom)}\"/>")
                .Append($"<text class=\"{(atRight ? "y" : "g")}\" x=\"{Coordinate(position + (atRight ? -5 : 5))}\" y=\"{Top + 10}\">{Encode(label)}</text>\n");
        }

        // An anchor whose shift lies beyond the axis is drawn at its edge; the title says the number.
        public void Marker(string cssClass, double x, double y, string title) {
            var cx = Coordinate(X(x));
            var cy = Coordinate(Math.Max(Top + 5d, Math.Min(PlotBottom - 5d, Y(y))));
            _html.Append($"<g class=\"dot {cssClass}\"><title>").Append(Encode(title)).Append($"</title><circle class=\"hit\" cx=\"{cx}\" cy=\"{cy}\" r=\"12\"/><circle cx=\"{cx}\" cy=\"{cy}\" r=\"4\"/></g>\n");
        }

        public void Close() => _html.Append("</svg>\n</svg>\n");
    }

    // The reference palette of the lab's report pages: blue and orange are told apart by readers with
    // colour vision deficiency, in the light and in the dark scheme.
    private const string Style = @"
:root{color-scheme:light dark;--page:#f9f9f9;--surface:#fff;--ink:#191919;--ink2:#666;--grid:#e7e7e7;--axis:#c2c2c2;--border:rgba(11,11,11,.1);--one:#257de0;--two:#f47230;--good:#0aac23;--warn:#fbb315}
@media (prefers-color-scheme:dark){:root{--page:#0b0b0b;--surface:#191919;--ink:#efefef;--ink2:#9c9c9c;--grid:#303030;--axis:#474747;--border:rgba(255,255,255,.1);--one:#338ced;--two:#e76624}}
*{box-sizing:border-box}
body{margin:0;background:var(--page);color:var(--ink);font:14px/1.5 system-ui,-apple-system,""Segoe UI"",sans-serif}
main{max-width:860px;margin:0 auto;padding:28px 20px 60px}
h1{font-size:24px;margin:0;line-height:1.25}
h2{font-size:17px;margin:0 0 8px}
h3{font-size:15px;margin:20px 0 0}
p{margin:0 0 10px;max-width:100ch;overflow-wrap:anywhere}
.lead{font-size:17px;margin:14px 0 10px}
.sub{color:var(--ink2);overflow-wrap:anywhere}
section{background:var(--surface);border:1px solid var(--border);border-radius:8px;padding:16px 18px;margin:16px 0}
.checks{list-style:none;margin:0;padding:0}
.checks li{display:flex;gap:10px;align-items:baseline;padding:8px 0;border-top:1px solid var(--grid)}
.checks li:first-child{border-top:0;padding-top:0}
.checks li>span:last-child{overflow-wrap:anywhere;min-width:0}
.badge{flex:none;font-size:12px;font-weight:600;border-radius:4px;padding:1px 7px;color:var(--ink);border:1px solid var(--axis)}
.badge.warn{background:var(--warn);color:#0b0b0b;border-color:transparent}
.badge.good{background:var(--good);color:#fff;border-color:transparent;margin-right:8px}
.scroll{overflow-x:auto}
table{border-collapse:collapse;width:100%;font-size:13px}
th,td{text-align:left;vertical-align:top;padding:5px 10px 5px 0;border-bottom:1px solid var(--grid);overflow-wrap:break-word}
th{color:var(--ink2);font-weight:600}
td.n,th.n{text-align:right;font-variant-numeric:tabular-nums}
td.n,td.k{white-space:nowrap}
td:first-child{min-width:130px;max-width:220px}
td:last-child:not(.n){min-width:240px}
details{border-top:1px solid var(--grid);padding:8px 0}
summary{cursor:pointer;overflow-wrap:anywhere}
details[open]>summary{margin-bottom:8px}
.legend{display:flex;flex-wrap:wrap;gap:4px 18px;color:var(--ink2);font-size:13px;margin:0 0 8px}
.legend span{display:inline-flex;align-items:center;gap:6px}
.key{width:18px;height:0;border-top:2px solid var(--one)}
.key.b{border-color:var(--two)}
.key.r{border-color:var(--ink)}
i.dot{width:9px;height:9px;border-radius:50%;background:var(--one)}
i.dot.auto{background:var(--two)}
i.dot.open{background:none;border:2px solid var(--ink2)}
i.dot.peak{width:5px;height:5px;background:var(--ink2)}
.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(236px,1fr));gap:14px 18px}
.pair{display:flex;flex-wrap:wrap;gap:8px 24px}
figure{margin:0;min-width:0}
figcaption{display:flex;flex-direction:column;font-size:13px;line-height:1.35}
figcaption strong{overflow:hidden;text-overflow:ellipsis;white-space:nowrap;max-width:236px}
figcaption span{color:var(--ink2)}
svg{display:block;max-width:100%}
svg text{fill:var(--ink2);font-size:11px;font-variant-numeric:tabular-nums}
text.x{text-anchor:middle}
text.y{text-anchor:end}
line.tick{stroke:var(--grid)}
line.axis{stroke:var(--axis)}
line.guide{stroke:var(--ink2);stroke-width:1.5;stroke-dasharray:6 4}
polyline{fill:none;stroke:var(--one);stroke-width:2;stroke-linejoin:round;stroke-linecap:round;opacity:.7}
polyline.b{stroke:var(--two)}
polyline.r{stroke:var(--ink);opacity:1}
path.peaks{fill:none;stroke:var(--ink2);stroke-width:3;stroke-linecap:round;opacity:.45}
polyline:hover{stroke-width:4;opacity:1}
g.dot circle{fill:var(--one);stroke:var(--surface);stroke-width:2;paint-order:stroke}
g.dot.auto circle{fill:var(--two)}
g.dot.open circle{fill:var(--surface);stroke:var(--ink2)}
g.dot circle.hit{fill:transparent;stroke:none}
";
}
