using CompMs.Common;
using CompMs.MsdialCore.DataObj;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace CompMs.MsdialCore.Algorithm.Alignment;

/// <summary>
/// Records which build of MS-DIAL made an alignment result, so that a methods section can name it afterwards.
/// </summary>
/// <remarks>
/// WHY. The project file says which build saved it last (<see cref="Parameter.ProjectBaseParameter.MsdialVersionNumber"/>),
/// and that value is overwritten on every save. A project aligned with one build and opened, curated and saved with a
/// newer one no longer says which build aligned it, which is the version a paper has to report.
///
/// THREE PLACES, each answering when the others are gone:
/// - the alignment result itself (<see cref="AlignmentResultContainer.MsdialVersion"/>), which travels with the .arf
///   (version only: a time there would make two identical runs write different bytes);
/// - the project's entry for that result (<see cref="AlignmentFileBean.MsdialVersion"/>), shown in the GUI navigator;
/// - a line appended to <see cref="FileName"/> beside the result, a tab-separated text file that any editor or Excel
///   opens without MS-DIAL. It is only ever appended to, so it keeps the history of every alignment run in the folder,
///   including results deleted or overwritten since.
///
/// The version is <see cref="MsdialBuildIdentity.FullIdentity"/> (main version, build date and short commit), and the
/// log also carries the whole commit id, so that a locally built MS-DIAL can be traced to its exact source.
/// </remarks>
public static class AlignmentVersionLog
{
    /// <summary>The log file written beside the alignment results.</summary>
    public const string FileName = "MSDIAL_alignment_history.tsv";

    internal static readonly string[] Header =
    {
        "Aligned at",
        "Alignment result",
        "MS-DIAL version",
        "Commit",
        "Build date",
        "Mode",
        "Analysis files",
    };

    /// <summary>
    /// Marks <paramref name="container"/> and <paramref name="alignmentFile"/> as made by this build, and the entry as
    /// made at <paramref name="alignedAt"/>.
    /// </summary>
    /// <remarks>
    /// The result gets the version but not the time, so that aligning the same data twice with one build still writes
    /// the same bytes.
    /// </remarks>
    public static void Stamp(AlignmentResultContainer container, AlignmentFileBean? alignmentFile, DateTime alignedAt) {
        container.MsdialVersion = MsdialBuildIdentity.FullIdentity;
        if (alignmentFile is not null) {
            alignmentFile.MsdialVersion = MsdialBuildIdentity.FullIdentity;
            alignmentFile.AlignedAt = alignedAt;
        }
    }

    /// <summary>
    /// Appends a line for this alignment to the log beside <paramref name="alignmentFile"/>. Returns the log's path, or
    /// null when the result has no folder or the log could not be written.
    /// </summary>
    /// <remarks>
    /// A log that cannot be written does not fail the alignment: the version is still stamped into the result and the
    /// project, and losing an hour of processing over a provenance line would be the wrong trade.
    /// </remarks>
    public static string? Append(AlignmentFileBean? alignmentFile, string mode, int analysisFileCount, DateTime alignedAt) {
        var resultPath = alignmentFile?.FilePath;
        if (string.IsNullOrEmpty(resultPath)) {
            return null;
        }
        var folder = Path.GetDirectoryName(resultPath);
        if (string.IsNullOrEmpty(folder)) {
            return null;
        }
        var path = Path.Combine(folder, FileName);
        try {
            Directory.CreateDirectory(folder);
            var isNew = !File.Exists(path) || new FileInfo(path).Length == 0;
            // UTF-8 with a byte order mark so that Excel reads non-ASCII folder names; the mark is written only into an
            // empty file, so appending never puts one in the middle.
            using var writer = new StreamWriter(path, append: true, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            if (isNew) {
                writer.WriteLine(string.Join("\t", Header));
            }
            writer.WriteLine(FormatLine(alignmentFile!, mode, analysisFileCount, alignedAt));
            return path;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
            Debug.WriteLine($"Could not write {path}: {ex.Message}");
            return null;
        }
    }

    internal static string FormatLine(AlignmentFileBean alignmentFile, string mode, int analysisFileCount, DateTime alignedAt) {
        return string.Join("\t", new[]
        {
            alignedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            Clean(alignmentFile.FileName),
            MsdialBuildIdentity.FullIdentity,
            MsdialBuildIdentity.FullCommitId,
            MsdialBuildIdentity.BuildDate,
            Clean(mode),
            analysisFileCount.ToString(CultureInfo.InvariantCulture),
        });
    }

    /// <summary>
    /// How a navigator tooltip describes which build made a result, for example
    /// "Aligned with MS-DIAL 5.5.261226+04d5d529 on 2026-12-26 14:03".
    /// </summary>
    public static string Describe(string? msdialVersion, DateTime alignedAt) {
        if (string.IsNullOrWhiteSpace(msdialVersion)) {
            return "MS-DIAL version not recorded (aligned before MS-DIAL recorded it)";
        }
        if (alignedAt == default) {
            return $"Aligned with MS-DIAL {msdialVersion}";
        }
        // A saved project gives the time back in UTC (MessagePack stores a DateTime as UTC), and the person reads local
        // time, as the log beside the result writes it.
        var local = alignedAt.Kind == DateTimeKind.Utc ? alignedAt.ToLocalTime() : alignedAt;
        return $"Aligned with MS-DIAL {msdialVersion} on {local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// The line under a result in the navigator, for example "MS-DIAL 5.5.261226+04d5d529".
    /// </summary>
    public static string ShortDescription(string? msdialVersion) {
        return string.IsNullOrWhiteSpace(msdialVersion) ? "MS-DIAL version not recorded" : $"MS-DIAL {msdialVersion}";
    }

    /// <summary>
    /// The version as a methods section names it, for example "MS-DIAL ver. 5.5.261226 (commit 04d5d529)". Null when
    /// the result does not record its version.
    /// </summary>
    /// <remarks>
    /// The commit is kept because a locally built MS-DIAL shares its version number with every build made the same day;
    /// the commit is what lets a reader find the source.
    /// </remarks>
    public static string? CitationText(string? msdialVersion) {
        if (string.IsNullOrWhiteSpace(msdialVersion)) {
            return null;
        }
        var version = msdialVersion!.Trim();
        var separator = version.LastIndexOf('+');
        if (separator <= 0 || separator == version.Length - 1) {
            return $"MS-DIAL ver. {version}";
        }
        return $"MS-DIAL ver. {version.Substring(0, separator)} (commit {version.Substring(separator + 1)})";
    }

    /// <summary>The log beside <paramref name="alignmentFile"/>, or null when there is none.</summary>
    public static string? PathOf(AlignmentFileBean? alignmentFile) {
        var folder = string.IsNullOrEmpty(alignmentFile?.FilePath) ? null : Path.GetDirectoryName(alignmentFile!.FilePath);
        if (string.IsNullOrEmpty(folder)) {
            return null;
        }
        var path = Path.Combine(folder, FileName);
        return File.Exists(path) ? path : null;
    }

    private static string Clean(string? value) {
        return (value ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
}
