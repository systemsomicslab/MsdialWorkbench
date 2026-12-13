using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace CompMs.MsdialCore.Utility;

/// <summary>
/// Opt-in timing of the processing stages, for speed work. It is off unless the environment variable
/// <see cref="EnvironmentVariable"/> names a CSV file, to which each measured stage then appends one row. Off,
/// <see cref="Measure(string?, string)"/> costs a null check and returns a shared object whose Dispose does nothing,
/// and <see cref="Accumulate"/> returns a shared accumulator that reads no clock and writes nothing.
/// </summary>
/// <remarks>
/// <para>
/// Use it as <c>using (StageTiming.Measure(file.AnalysisFileName, "peak spotting")) { ... }</c>. The row is written
/// when the scope is disposed, so a stage that throws writes none. A scope may span an await: it keeps its own start
/// readings, and it does not matter which thread disposes it.
/// </para>
/// <para>
/// A step that runs many times inside a stage, often on several threads at once (once per peak, once per scan), is
/// summed instead: <c>using var step = StageTiming.Accumulate(file, "ms2dec ms1 eic", "ce=20");</c> before the stage,
/// <c>using (step.Measure()) { ... }</c> around each run of the step, and one row when the accumulator is disposed.
/// </para>
/// <para>
/// Columns: file (empty for a stage of the whole run), stage, start_utc (ISO 8601), start_ms (since the process
/// started), elapsed_ms, thread_id and end_thread_id (the managed threads that started and ended the stage), gen0,
/// gen1 and gen2 (garbage collections during the stage), cpu_ms (process CPU time during the stage), pid, count and
/// detail. The collection counts and the CPU time are the whole process's, so files processed at the same time share
/// them.
/// </para>
/// <para>
/// An accumulated row differs in three columns. elapsed_ms is the sum of the measured runs over every thread, so it
/// can exceed the wall time from its start to its end. count is the number of runs summed; it is empty in every other
/// row, and an accumulator with no run writes no row. cpu_ms is empty. Its start, its threads and its collection counts are the accumulator's, from its creation to
/// its disposal. detail, in any row, says which part of the stage the row is (a collision energy, a byte count), or is
/// empty.
/// </para>
/// <para>
/// The file column names an analysis file, or a library by its kind and ordinal (<c>msp#1</c>, <c>lbm#1</c>,
/// <c>text#1</c>; <see cref="LibraryLabel"/>), never by its id or its file name: a library's id can be made from its
/// file name, and the file names of private libraries must not reach a CSV that is shared.
/// </para>
/// <para>
/// Writing never throws into the processing: the first failure is reported once on the standard error and later ones
/// are ignored. Give each process its own file; two processes appending to one file can mix their rows.
/// </para>
/// </remarks>
public static class StageTiming
{
    /// <summary>The environment variable that names the CSV file and so turns the timing on.</summary>
    public const string EnvironmentVariable = "MSDIAL_STAGE_TIMING";

    private static readonly IDisposable _off = new NoTiming();
    // Read once from the environment; replaced only by CaptureForTesting.
    private static StageTimingLog? _log = StageTimingLog.Open(ReadPath(), Console.Error);

    /// <summary>Whether the timing is on in this process.</summary>
    public static bool IsEnabled => _log is not null;

    /// <summary>Starts timing one stage; disposing the result ends it and writes its row.</summary>
    /// <param name="file">The analysis file the stage works on, or null for a stage of the whole run.</param>
    /// <param name="stage">The name of the stage.</param>
    public static IDisposable Measure(string? file, string stage) {
        var log = _log;
        return log is null ? _off : log.Measure(file, stage, null);
    }

    /// <summary>As <see cref="Measure(string?, string)"/>, with the row's detail column.</summary>
    public static IDisposable Measure(string? file, string stage, string? detail) {
        var log = _log;
        return log is null ? _off : log.Measure(file, stage, detail);
    }

    /// <summary>
    /// Starts summing the runs of one step; disposing the result writes one row with their total. With the timing off
    /// it is a shared accumulator whose every member does nothing.
    /// </summary>
    /// <param name="file">The analysis file or the library label, or null for a stage of the whole run.</param>
    /// <param name="stage">The name of the step.</param>
    /// <param name="detail">Which part of the stage the row is, or null.</param>
    public static StageAccumulator Accumulate(string? file, string stage, string? detail = null) {
        var log = _log;
        return log is null ? StageAccumulator.Off : new StageAccumulator(log, file, stage, detail);
    }

    /// <summary>
    /// With the timing on, collects the garbage, waits for it, and returns the managed heap's live size in bytes; the
    /// collection is written as a row whose detail is that size. With the timing off it returns null and collects
    /// nothing.
    /// </summary>
    /// <remarks>
    /// <see cref="GC.GetTotalMemory(bool)"/> with true forces a full blocking collection. It is called only with the
    /// timing on, so a run without the timing never pays for it, and its time is in its row, so a run with the timing
    /// can subtract it.
    /// </remarks>
    public static long? LiveManagedBytes(string? file, string stage) {
        var log = _log;
        return log?.LiveManagedBytes(file, stage);
    }

    /// <summary>
    /// The label of a library in the file column: its kind and its ordinal among the libraries of that kind, as
    /// <c>msp#1</c>. Never the library's id or its file name, which can name a private library.
    /// </summary>
    /// <param name="kind">The kind, in lower case: msp, lbm, text, fasta or generated.</param>
    /// <param name="ordinal">1 for the first library of the kind.</param>
    public static string LibraryLabel(string kind, int ordinal) {
        return kind + "#" + ordinal.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Sends the rows to <paramref name="writer"/>, whatever the environment says, until the result is disposed. For tests.</summary>
    internal static IDisposable CaptureForTesting(TextWriter writer) {
        var previous = _log;
        _log = new StageTimingLog(writer, TextWriter.Null, DateTime.UtcNow);
        return new Restore(previous);
    }

    private static string? ReadPath() {
        try {
            return Environment.GetEnvironmentVariable(EnvironmentVariable);
        }
        catch (Exception) {
            return null;
        }
    }

    private sealed class NoTiming : IDisposable
    {
        public void Dispose() { }
    }

    private sealed class Restore : IDisposable
    {
        private readonly StageTimingLog? _previous;
        private int _disposed;

        public Restore(StageTimingLog? previous) {
            _previous = previous;
        }

        public void Dispose() {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) {
                _log = _previous;
            }
        }
    }
}

/// <summary>
/// The sum of many short runs of one step, written as one row of <see cref="StageTiming"/> when it is disposed. It may
/// be measured from several threads at once. See <see cref="StageTiming.Accumulate"/>.
/// </summary>
public sealed class StageAccumulator : IDisposable
{
    /// <summary>The accumulator of a process without the timing: it reads no clock and writes nothing.</summary>
    public static readonly StageAccumulator Off = new StageAccumulator();

    private readonly StageTimingLog? _log;
    private readonly string? _file;
    private readonly string _stage = string.Empty;
    private string? _detail;
    private readonly int _threadId;
    private readonly int _gen0, _gen1, _gen2;
    private readonly long _start;
    private long _ticks;
    private long _count;
    private int _disposed;

    private StageAccumulator() {
    }

    internal StageAccumulator(StageTimingLog log, string? file, string stage, string? detail) {
        _log = log;
        _file = file;
        _stage = stage;
        _detail = detail;
        _threadId = Environment.CurrentManagedThreadId;
        _gen0 = GC.CollectionCount(0);
        _gen1 = GC.CollectionCount(1);
        _gen2 = GC.CollectionCount(2);
        _start = Stopwatch.GetTimestamp();
    }

    /// <summary>Whether this accumulator records anything, that is, whether the timing was on when it was made.</summary>
    public bool IsEnabled => _log is not null;

    /// <summary>Starts one run of the step; disposing the result adds its time. Off, it reads no clock.</summary>
    public Run Measure() {
        return _log is null ? default : new Run(this, Stopwatch.GetTimestamp());
    }

    /// <summary>Adds time measured elsewhere, in <see cref="Stopwatch"/> ticks, as <paramref name="count"/> runs. Off, it does nothing.</summary>
    public void Add(long stopwatchTicks, long count = 1) {
        if (_log is null) {
            return;
        }
        Interlocked.Add(ref _ticks, stopwatchTicks);
        Interlocked.Add(ref _count, count);
    }

    /// <summary>Replaces the row's detail, for a detail known only once the step has run (a byte count). Off, it does nothing.</summary>
    public void SetDetail(string? detail) {
        if (_log is null) {
            return;
        }
        Volatile.Write(ref _detail, detail);
    }

    /// <summary>
    /// Writes the row, once, however often it is disposed. An accumulator that measured no run writes none (a step
    /// that never ran, as the chromatogram steps of a data-dependent file's deconvolution). Off, it does nothing.
    /// </summary>
    public void Dispose() {
        if (_log is null || Interlocked.Exchange(ref _disposed, 1) != 0) {
            return;
        }
        if (Interlocked.Read(ref _count) == 0) {
            return;
        }
        _log.Emit(
            _file, _stage, _start, _start + Interlocked.Read(ref _ticks), _threadId, Environment.CurrentManagedThreadId,
            GC.CollectionCount(0) - _gen0, GC.CollectionCount(1) - _gen1, GC.CollectionCount(2) - _gen2,
            null, Interlocked.Read(ref _count), Volatile.Read(ref _detail));
    }

    /// <summary>One run of the step. A value, so that measuring allocates nothing.</summary>
    public readonly struct Run : IDisposable
    {
        private readonly StageAccumulator? _owner;
        private readonly long _start;

        internal Run(StageAccumulator owner, long start) {
            _owner = owner;
            _start = start;
        }

        public void Dispose() {
            _owner?.Add(Stopwatch.GetTimestamp() - _start);
        }
    }
}

/// <summary>The CSV file behind <see cref="StageTiming"/>: one row per stage, written under one lock and flushed at once.</summary>
internal sealed class StageTimingLog
{
    internal const string Header = "file,stage,start_utc,start_ms,elapsed_ms,thread_id,end_thread_id,gen0,gen1,gen2,cpu_ms,pid,count,detail";

    private readonly object _lock = new object();
    private readonly TextWriter _writer;
    private readonly TextWriter _warnings;
    private readonly long _anchorTimestamp;
    private readonly DateTime _anchorUtc;
    private readonly double _anchorMs;
    private readonly string _pid;
    private bool _warned;

    /// <param name="writer">Where the rows go; the header is the caller's.</param>
    /// <param name="warnings">Where the one warning about a failed write goes.</param>
    /// <param name="processStartUtc">The process start, from which start_ms counts.</param>
    internal StageTimingLog(TextWriter writer, TextWriter warnings, DateTime processStartUtc) {
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
        _warnings = warnings;
        // One reading of the wall clock, then the stopwatch from there: start times keep the stopwatch's resolution.
        _anchorTimestamp = Stopwatch.GetTimestamp();
        _anchorUtc = DateTime.UtcNow;
        _anchorMs = (_anchorUtc - processStartUtc).TotalMilliseconds;
        _pid = CurrentProcessId();
    }

    /// <summary>The log on the CSV file at <paramref name="path"/>, or null when no path is given or the file cannot be opened.</summary>
    internal static StageTimingLog? Open(string? path, TextWriter warnings) {
        if (string.IsNullOrWhiteSpace(path)) {
            return null;
        }
        FileStream? stream = null;
        try {
            stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (stream.Length == 0) {
                writer.WriteLine(Header);
                writer.Flush();
            }
            return new StageTimingLog(writer, warnings, ProcessStartUtc());
        }
        catch (Exception ex) {
            stream?.Dispose();
            Warn(warnings, $"Warning: stage timing is off: {path} could not be opened ({ex.Message}).");
            return null;
        }
    }

    internal IDisposable Measure(string? file, string stage, string? detail = null) {
        return new Scope(this, file, stage, detail);
    }

    internal long LiveManagedBytes(string? file, string stage) {
        var threadId = Environment.CurrentManagedThreadId;
        var gen0 = GC.CollectionCount(0);
        var gen1 = GC.CollectionCount(1);
        var gen2 = GC.CollectionCount(2);
        var cpu = ProcessorTime();
        var start = Stopwatch.GetTimestamp();
        var bytes = GC.GetTotalMemory(forceFullCollection: true);
        var end = Stopwatch.GetTimestamp();
        var cpuEnd = ProcessorTime();
        Emit(file, stage, start, end, threadId, Environment.CurrentManagedThreadId,
            GC.CollectionCount(0) - gen0, GC.CollectionCount(1) - gen1, GC.CollectionCount(2) - gen2,
            cpu.HasValue && cpuEnd.HasValue ? cpuEnd.Value - cpu.Value : (TimeSpan?)null,
            null, "bytes=" + bytes.ToString(CultureInfo.InvariantCulture));
        return bytes;
    }

    internal string FormatRow(string? file, string stage, long startTimestamp, long endTimestamp, int threadId, int endThreadId, int gen0, int gen1, int gen2, TimeSpan? cpu, long? count = null, string? detail = null) {
        var sinceAnchor = startTimestamp - _anchorTimestamp;
        var startUtc = _anchorUtc.AddTicks((long)(sinceAnchor * ((double)TimeSpan.TicksPerSecond / Stopwatch.Frequency)));
        var culture = CultureInfo.InvariantCulture;
        return string.Join(",",
            Quote(file ?? string.Empty),
            Quote(stage),
            startUtc.ToString("o", culture),
            (_anchorMs + ToMilliseconds(sinceAnchor)).ToString("F3", culture),
            ToMilliseconds(endTimestamp - startTimestamp).ToString("F3", culture),
            threadId.ToString(culture),
            endThreadId.ToString(culture),
            gen0.ToString(culture),
            gen1.ToString(culture),
            gen2.ToString(culture),
            cpu.HasValue ? cpu.Value.TotalMilliseconds.ToString("F1", culture) : string.Empty,
            _pid,
            count.HasValue ? count.Value.ToString(culture) : string.Empty,
            Quote(detail ?? string.Empty));
    }

    /// <summary>Formats and writes one row. Never throws.</summary>
    internal void Emit(string? file, string stage, long startTimestamp, long endTimestamp, int threadId, int endThreadId, int gen0, int gen1, int gen2, TimeSpan? cpu, long? count, string? detail) {
        try {
            Write(FormatRow(file, stage, startTimestamp, endTimestamp, threadId, endThreadId, gen0, gen1, gen2, cpu, count, detail));
        }
        catch (Exception ex) {
            Failed(ex);
        }
    }

    private void Write(string row) {
        lock (_lock) {
            try {
                _writer.WriteLine(row);
                _writer.Flush();
            }
            catch (Exception ex) {
                Failed(ex);
            }
        }
    }

    private void Failed(Exception ex) {
        lock (_lock) {
            if (_warned) {
                return;
            }
            _warned = true;
        }
        Warn(_warnings, $"Warning: stage timing could not write a row ({ex.Message}); further failures are not reported.");
    }

    private static void Warn(TextWriter warnings, string message) {
        try {
            warnings?.WriteLine(message);
        }
        catch (Exception) {
        }
    }

    private static double ToMilliseconds(long timestampTicks) {
        return timestampTicks * 1000d / Stopwatch.Frequency;
    }

    private static string Quote(string value) {
        if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) {
            return value;
        }
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static TimeSpan? ProcessorTime() {
        try {
            using (var process = Process.GetCurrentProcess()) {
                return process.TotalProcessorTime;
            }
        }
        catch (Exception) {
            return null;
        }
    }

    private static DateTime ProcessStartUtc() {
        try {
            using (var process = Process.GetCurrentProcess()) {
                return process.StartTime.ToUniversalTime();
            }
        }
        catch (Exception) {
            return DateTime.UtcNow;
        }
    }

    private static string CurrentProcessId() {
        try {
            using (var process = Process.GetCurrentProcess()) {
                return process.Id.ToString(CultureInfo.InvariantCulture);
            }
        }
        catch (Exception) {
            return string.Empty;
        }
    }

    private sealed class Scope : IDisposable
    {
        private readonly StageTimingLog _log;
        private readonly string? _file;
        private readonly string _stage;
        private readonly string? _detail;
        private readonly int _threadId;
        private readonly int _gen0, _gen1, _gen2;
        private readonly TimeSpan? _cpu;
        private readonly long _start;
        private int _disposed;

        public Scope(StageTimingLog log, string? file, string stage, string? detail) {
            _log = log;
            _file = file;
            _stage = stage;
            _detail = detail;
            _threadId = Environment.CurrentManagedThreadId;
            _gen0 = GC.CollectionCount(0);
            _gen1 = GC.CollectionCount(1);
            _gen2 = GC.CollectionCount(2);
            _cpu = ProcessorTime();
            _start = Stopwatch.GetTimestamp();
        }

        public void Dispose() {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) {
                return;
            }
            var end = Stopwatch.GetTimestamp();
            var cpu = ProcessorTime();
            _log.Emit(
                _file, _stage, _start, end, _threadId, Environment.CurrentManagedThreadId,
                GC.CollectionCount(0) - _gen0, GC.CollectionCount(1) - _gen1, GC.CollectionCount(2) - _gen2,
                cpu.HasValue && _cpu.HasValue ? cpu.Value - _cpu.Value : (TimeSpan?)null,
                null, _detail);
        }
    }
}
