using CompMs.Common.Components;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.MsdialConsole.Process;

/// <summary>Reads one library file, as <see cref="LibraryHandler.ReadMsLibrary(string, ParameterBase, out string)"/> does.</summary>
/// <remarks>Unannotated like that method, whose list is null for a file it cannot read.</remarks>
#nullable disable annotations
internal delegate List<MoleculeMsReference> LibraryFileReader(string path, ParameterBase param, out string error);
#nullable restore annotations

/// <summary>
/// The library files of one Console run, read one after another on the calling thread, or all at once, each on its
/// own thread, and handed back in the order the caller asks for them.
/// </summary>
/// <remarks>
/// <para>
/// Read at once, the run waits for its largest library rather than for the sum of them. What the run sees is the same
/// either way, because a read of one file shares nothing it writes with a read of another:
/// </para>
/// <list type="bullet">
/// <item>Each read makes its own records and numbers them itself (the MSP, LBM2 and text readers each count from 0).</item>
/// <item>What the readers share is read only: the IUPAC tables, the lipid queries and the parameter.</item>
/// <item>
/// The one exception is the adduct cache. Every reader takes adducts from it, and an LBM2 read (MessagePack) also
/// writes the M1 and M2 intensities and the inclusion flag that the file stores for each adduct into the shared adduct
/// (<c>AdductIon.AdductIonFormatter</c>). The other readers never read those fields, so only two LBM2 reads could
/// disagree, and the LBM2 files are read one after another in today's order (<see cref="Start"/>): the values the
/// adducts keep are the last file's, as today.
/// </item>
/// <item>
/// A reader can write a line to the console (the isotope calculation of a formula it cannot use). Whatever a read
/// writes there is kept with that read and written out when the caller takes the read, so the lines come in today's
/// order.
/// </item>
/// </list>
/// <para>
/// A read that throws hands its exception to the caller when the caller takes it, as the original exception (never an
/// <see cref="AggregateException"/>), after what the read wrote before it threw. Reads never fault their tasks, so no
/// exception goes unobserved, and <see cref="Dispose"/> waits for every read, so none is still running when the
/// exception leaves the caller.
/// </para>
/// </remarks>
internal sealed class LibraryFileReads : IDisposable
{
    /// <summary>Set to 1, the Console reads the library files of a run one after another, as before.</summary>
    internal const string SequentialEnvironmentVariable = "MSDIAL_LIBRARY_LOAD_SEQUENTIAL";

    private static readonly object ConsoleSyncRoot = new object();

    private readonly IReadOnlyList<string> _paths;
    private readonly ParameterBase _param;
    private readonly LibraryFileReader _read;
    private readonly Task<FileRead>[]? _tasks;
    private readonly ReadConsole? _console;
    private readonly TextWriter? _originalOut;
    private bool _disposed;

    private LibraryFileReads(IReadOnlyList<string> paths, ParameterBase param, LibraryFileReader read, bool atOnce) {
        _paths = paths;
        _param = param;
        _read = read;
        if (!atOnce) {
            return;
        }

        Monitor.Enter(ConsoleSyncRoot);
        try {
            _originalOut = Console.Out;
            _console = new ReadConsole(_originalOut);
            Console.SetOut(_console);
            _tasks = new Task<FileRead>[paths.Count];
            var culture = CultureInfo.CurrentCulture;
            var uiCulture = CultureInfo.CurrentUICulture;
            Task<FileRead>? previousLbm2 = null;
            for (var i = 0; i < paths.Count; i++) {
                var path = paths[i];
                if (IsLbm2(path)) {
                    // LBM2 reads write into the shared adducts (see the remarks): one after another, in today's order.
                    _tasks[i] = previousLbm2 is null
                        ? Task.Factory.StartNew(() => ReadCapturingConsole(path, culture, uiCulture), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
                        : previousLbm2.ContinueWith(_ => ReadCapturingConsole(path, culture, uiCulture), CancellationToken.None, TaskContinuationOptions.LongRunning, TaskScheduler.Default);
                    previousLbm2 = _tasks[i];
                }
                else {
                    _tasks[i] = Task.Factory.StartNew(() => ReadCapturingConsole(path, culture, uiCulture), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                }
            }
        }
        catch {
            // A read that did start is waited for before the console is given back.
            if (_tasks is not null) {
                foreach (var task in _tasks) {
                    task?.Wait();
                }
            }
            Restore();
            throw;
        }
    }

    /// <summary>
    /// Starts reading <paramref name="paths"/>, in that order: all at once when <paramref name="atOnce"/> is true and
    /// there are at least two, otherwise one at a time, each when <see cref="Take"/> asks for it.
    /// </summary>
    internal static LibraryFileReads Start(IReadOnlyList<string> paths, ParameterBase param, LibraryFileReader read, bool atOnce) {
        return new LibraryFileReads(paths, param, read, atOnce && paths.Count >= 2);
    }

    /// <summary>Whether the reads of this run go one after another (<see cref="SequentialEnvironmentVariable"/> is 1).</summary>
    internal static bool SequentialRequested() {
        return Environment.GetEnvironmentVariable(SequentialEnvironmentVariable) == "1";
    }

    /// <summary>Whether this run reads its files at once.</summary>
    internal bool AtOnce => _tasks is not null;

    /// <summary>
    /// The records and the error message read from the file at <paramref name="index"/>. Read at once, it first writes
    /// to the console what the read wrote there, then throws the read's exception if it threw.
    /// </summary>
#nullable disable annotations
    internal List<MoleculeMsReference> Take(int index, out string error) {
#nullable restore annotations
        if (_tasks is null) {
            return _read(_paths[index], _param, out error);
        }
        var result = _tasks[index].GetAwaiter().GetResult();
        if (result.ConsoleText.Length > 0) {
            Console.Write(result.ConsoleText);
        }
        result.Failure?.Throw();
        error = result.Error;
        return result.Records;
    }

    /// <summary>Waits for every read that was started; then the console is as it was before.</summary>
    public void Dispose() {
        if (_disposed) {
            return;
        }
        _disposed = true;
        if (_tasks is null) {
            return;
        }
        try {
            // The reads never fault their tasks (ReadCapturingConsole keeps the exception), so this does not throw.
            Task.WaitAll(_tasks);
        }
        finally {
            Restore();
        }
    }

    private void Restore() {
        try {
            if (_originalOut is not null) {
                Console.SetOut(_originalOut);
            }
        }
        finally {
            Monitor.Exit(ConsoleSyncRoot);
        }
    }

    private FileRead ReadCapturingConsole(string path, CultureInfo culture, CultureInfo uiCulture) {
        var thread = Thread.CurrentThread;
        var previousCulture = thread.CurrentCulture;
        var previousUICulture = thread.CurrentUICulture;
        var text = new StringWriter(CultureInfo.InvariantCulture);
        var previousCapture = ReadConsole.Capture;
        thread.CurrentCulture = culture;
        thread.CurrentUICulture = uiCulture;
        ReadConsole.Capture = text;
        try {
            var records = _read(path, _param, out var error);
            return new FileRead(records, error, null, text.ToString());
        }
        catch (Exception ex) {
            return new FileRead(null, string.Empty, ExceptionDispatchInfo.Capture(ex), text.ToString());
        }
        finally {
            ReadConsole.Capture = previousCapture;
            thread.CurrentCulture = previousCulture;
            thread.CurrentUICulture = previousUICulture;
        }
    }

    private static bool IsLbm2(string path) {
        // The extension test of LibraryHandler.ReadMsLibrary, which sends ".lbm2" to the MessagePack reader.
        return Path.GetExtension(path).ToLower() == ".lbm2";
    }

    private sealed class FileRead
    {
#nullable disable annotations
        public FileRead(List<MoleculeMsReference> records, string error, ExceptionDispatchInfo failure, string consoleText) {
#nullable restore annotations
            Records = records;
            Error = error;
            Failure = failure;
            ConsoleText = consoleText;
        }

#nullable disable annotations
        public List<MoleculeMsReference> Records { get; }
#nullable restore annotations
        public string Error { get; }
        public ExceptionDispatchInfo? Failure { get; }
        public string ConsoleText { get; }
    }

    /// <summary>
    /// The console while the reads run: what a read writes goes to that read's own text, everything else to the
    /// console as before.
    /// </summary>
    private sealed class ReadConsole : TextWriter
    {
        [ThreadStatic]
        private static TextWriter? t_capture;

        private readonly TextWriter _inner;

        public ReadConsole(TextWriter inner) {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            NewLine = inner.NewLine;
        }

        /// <summary>Where this thread's console text goes while it reads a file; null for the console itself.</summary>
        public static TextWriter? Capture {
            get => t_capture;
            set => t_capture = value;
        }

        private TextWriter Target => t_capture ?? _inner;

        public override System.Text.Encoding Encoding => _inner.Encoding;
        public override IFormatProvider FormatProvider => _inner.FormatProvider;

        public override void Flush() => _inner.Flush();
        public override void Write(char value) => Target.Write(value);
        public override void Write(char[] buffer, int index, int count) => Target.Write(buffer, index, count);
        public override void Write(string? value) => Target.Write(value);

        public override void WriteLine() {
            var capture = t_capture;
            if (capture is null) {
                _inner.WriteLine();
            }
            else {
                capture.Write(NewLine);
            }
        }

        public override void WriteLine(string? value) {
            var capture = t_capture;
            if (capture is null) {
                _inner.WriteLine(value);
            }
            else {
                capture.Write(value);
                capture.Write(NewLine);
            }
        }
    }
}
