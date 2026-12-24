using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment;

/// <summary>
/// Opt-in list of the rows that <see cref="DividedRowJoiner"/> joins, to judge every join against the raw data. It is off
/// unless the environment variable <see cref="EnvironmentVariable"/> names a file. The rows before a join exist in the
/// memory of the running alignment only: later steps drop a part of them, so the exported tables show a part of the joins.
/// </summary>
/// <remarks>
/// <para>
/// The file is tab-separated, one line for each join in the order in which they were made, and an alignment writes it anew.
/// The columns: the number of the join; the row that stays and the row that gives its peaks (their places in the list
/// before the first join; a row that stays keeps its number, so that a later join names it again); for both the number of
/// files with a detected peak, then the files with a peak in both; the median m/z of both and their distance in ppm; the
/// distance of the outermost parts in ppm; the median distance of the peaks from the m/z of their row, for both rows and
/// for the data, and the limit that follows, all in ppm; the mean retention time of both, the distance of their nearest
/// parts, and the median peak width of both, in min; the sample classes that show the shift, as
/// <c>class/type:files of the one row only+files of the other row only</c>, parted by semicolons; and the detected peaks
/// of both as <c>file:peak</c>, with the IDs of the peak lists.
/// </para>
/// <para>Writing never throws into the alignment: a failure is reported once on the standard error, and the list ends there.</para>
/// </remarks>
internal sealed class DividedRowJoinLog : IDisposable
{
    /// <summary>The environment variable that names the file and so turns the list on.</summary>
    public const string EnvironmentVariable = "MSDIAL_DIVIDED_ROW_JOINS";

    public const string Header = "join\tkept_row\tgiven_row\tkept_files\tgiven_files\tshared_files"
        + "\tkept_mz\tgiven_mz\tmz_difference_ppm\tmz_span_ppm\tkept_mz_distance_ppm\tgiven_mz_distance_ppm\tdata_mz_distance_ppm\tmz_limit_ppm"
        + "\tkept_rt\tgiven_rt\tnearest_rt_distance\tkept_width\tgiven_width\tclasses\tkept_peaks\tgiven_peaks";

    private readonly TextWriter _warnings;
    private TextWriter? _writer;

    public DividedRowJoinLog(TextWriter writer, TextWriter warnings) {
        _writer = writer;
        _warnings = warnings;
        WriteLine(Header);
    }

    /// <summary>The list in the file at <paramref name="path"/>, or null when no path is given or the file cannot be written.</summary>
    public static DividedRowJoinLog? Open(string? path, TextWriter warnings) {
        if (string.IsNullOrWhiteSpace(path)) {
            return null;
        }
        try {
            return new DividedRowJoinLog(new StreamWriter(path!, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)), warnings);
        }
        catch (Exception ex) {
            warnings.WriteLine($"Warning: the list of joined rows is off: {path} could not be opened ({ex.Message}).");
            return null;
        }
    }

    public void Write(object[] values) => WriteLine(string.Join("\t", values.Select(value =>
        value is double number ? number.ToString("R", CultureInfo.InvariantCulture)
        : Convert.ToString(value, CultureInfo.InvariantCulture)!.Replace('\t', ' '))));

    public void Dispose() => Try(writer => writer.Dispose());

    private void WriteLine(string line) => Try(writer => writer.WriteLine(line));

    private void Try(Action<TextWriter> action) {
        if (_writer is null) {
            return;
        }
        try {
            action(_writer);
        }
        catch (Exception ex) {
            _writer = null;
            _warnings.WriteLine($"Warning: the list of joined rows could not be written ({ex.Message}).");
        }
    }
}
