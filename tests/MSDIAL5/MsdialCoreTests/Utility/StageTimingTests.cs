using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Utility.Tests;

[TestClass()]
public class StageTimingTests
{
    [TestMethod()]
    public void OffMeasureReturnsTheSharedScopeTest() {
        if (StageTiming.IsEnabled) {
            Assert.Inconclusive($"{StageTiming.EnvironmentVariable} is set in this test process.");
        }
        var first = StageTiming.Measure("file", "stage");
        var second = StageTiming.Measure(null, "other stage");
        Assert.AreSame(first, second);
        first.Dispose();
        first.Dispose();
    }

    [TestMethod()]
    public void RowTest() {
        var writer = new StringWriter();
        var log = new StageTimingLog(writer, TextWriter.Null, DateTime.UtcNow.AddSeconds(-1));
        var culture = CultureInfo.CurrentCulture;
        try {
            // Decimal comma: the row must not follow the culture.
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var scope = log.Measure("a,\"b\"", "peak spotting");
            Thread.Sleep(5);
            scope.Dispose();
            scope.Dispose();
        }
        finally {
            CultureInfo.CurrentCulture = culture;
        }

        var lines = Lines(writer);
        Assert.AreEqual(1, lines.Length, "One row, however often the scope is disposed.");
        Assert.IsTrue(lines[0].StartsWith("\"a,\"\"b\"\"\",peak spotting,"), lines[0]);
        var fields = lines[0].Substring(lines[0].IndexOf(",peak spotting,") + 1).Split(',');
        Assert.AreEqual(StageTimingLog.Header.Split(',').Length - 1, fields.Length);
        var startUtc = DateTime.Parse(fields[1], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        Assert.AreEqual(DateTimeKind.Utc, startUtc.Kind);
        Assert.IsTrue(double.Parse(fields[2], CultureInfo.InvariantCulture) >= 1000d, "start_ms counts from the process start.");
        Assert.IsTrue(double.Parse(fields[3], CultureInfo.InvariantCulture) >= 4d);
        Assert.AreEqual(Environment.CurrentManagedThreadId, int.Parse(fields[4], CultureInfo.InvariantCulture));
    }

    [TestMethod()]
    public void ConcurrentScopesTest() {
        var writer = new StringWriter();
        var log = new StageTimingLog(writer, TextWriter.Null, DateTime.UtcNow);
        Parallel.For(0, 200, i => {
            using (log.Measure($"file {i}", "stage")) {
            }
        });

        var lines = Lines(writer);
        Assert.AreEqual(200, lines.Length);
        Assert.AreEqual(200, lines.Select(line => line.Split(',')[0]).Distinct().Count());
        Assert.IsTrue(lines.All(line => line.Split(',').Length == StageTimingLog.Header.Split(',').Length));
    }

    [TestMethod()]
    public void FailedWriteDoesNotThrowTest() {
        var warnings = new StringWriter();
        var log = new StageTimingLog(new FailingWriter(), warnings, DateTime.UtcNow);
        log.Measure("file", "stage").Dispose();
        log.Measure("file", "stage").Dispose();

        Assert.AreEqual(1, Lines(warnings).Length, "One warning for any number of failures.");
    }

    [TestMethod()]
    public void OpenTest() {
        var folder = Path.Combine(Path.GetTempPath(), $"msdial-stagetiming-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try {
            var path = Path.Combine(folder, "timing.csv");
            var first = StageTimingLog.Open(path, TextWriter.Null);
            Assert.IsNotNull(first);
            first.Measure("file", "stage").Dispose();
            var second = StageTimingLog.Open(path, TextWriter.Null);
            Assert.IsNotNull(second);
            second.Measure("file", "stage").Dispose();

            string text;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream)) {
                text = reader.ReadToEnd();
            }
            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual(3, lines.Length, "The header once, then a row from each log.");
            Assert.AreEqual(StageTimingLog.Header, lines[0]);

            Assert.IsNull(StageTimingLog.Open(null, TextWriter.Null));
            Assert.IsNull(StageTimingLog.Open(" ", TextWriter.Null));
            var warnings = new StringWriter();
            Assert.IsNull(StageTimingLog.Open(Path.Combine(folder, "missing", "timing.csv"), warnings));
            Assert.AreEqual(1, Lines(warnings).Length);
        }
        finally {
            try {
                // The logs keep their file open, shared for deletion.
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException) {
            }
        }
    }

    [TestMethod()]
    public void OffAccumulateReturnsTheSharedAccumulatorTest() {
        if (StageTiming.IsEnabled) {
            Assert.Inconclusive($"{StageTiming.EnvironmentVariable} is set in this test process.");
        }
        var first = StageTiming.Accumulate("file", "stage", "ce=20");
        var second = StageTiming.Accumulate(null, "other stage");
        Assert.AreSame(StageAccumulator.Off, first);
        Assert.AreSame(first, second);
        Assert.IsFalse(first.IsEnabled);
        using (first.Measure()) {
        }
        first.Add(1000);
        first.SetDetail("bytes=1");
        first.Dispose();
        Assert.IsNull(StageTiming.LiveManagedBytes(null, "live heap"), "Off, no collection and no size.");
    }

    [TestMethod()]
    public void AccumulatedRowTest() {
        var writer = new StringWriter();
        var log = new StageTimingLog(writer, TextWriter.Null, DateTime.UtcNow.AddSeconds(-1));
        var accumulator = new StageAccumulator(log, "a.mzML", "ms2dec ms1 eic", "ce=20");
        Parallel.For(0, 8, i => {
            using (accumulator.Measure()) {
                Thread.Sleep(5);
            }
        });
        accumulator.Add(0, count: 2);
        Assert.AreEqual(0, Lines(writer).Length, "Nothing is written before the accumulator is disposed.");
        accumulator.Dispose();
        accumulator.Dispose();

        var lines = Lines(writer);
        Assert.AreEqual(1, lines.Length, "One row, however often the accumulator is disposed.");
        var fields = lines[0].Split(',');
        var header = StageTimingLog.Header.Split(',');
        Assert.AreEqual(header.Length, fields.Length);
        string Field(string name) => fields[Array.IndexOf(header, name)];
        Assert.AreEqual("a.mzML", Field("file"));
        Assert.AreEqual("ms2dec ms1 eic", Field("stage"));
        Assert.IsTrue(double.Parse(Field("elapsed_ms"), CultureInfo.InvariantCulture) >= 8 * 4d, "The runs are summed over the threads.");
        Assert.AreEqual("10", Field("count"));
        Assert.AreEqual("ce=20", Field("detail"));
        Assert.AreEqual(string.Empty, Field("cpu_ms"));
    }

    [TestMethod()]
    public void AccumulatorWithoutARunWritesNoRowTest() {
        var writer = new StringWriter();
        var log = new StageTimingLog(writer, TextWriter.Null, DateTime.UtcNow);
        new StageAccumulator(log, "a.mzML", "ms2dec msdec", null).Dispose();
        Assert.AreEqual(0, Lines(writer).Length);
    }

    [TestMethod()]
    public void AccumulatorDetailSetLaterTest() {
        var writer = new StringWriter();
        var log = new StageTimingLog(writer, TextWriter.Null, DateTime.UtcNow);
        using (var accumulator = new StageAccumulator(log, "msp#1", "dbs entry lz4", null)) {
            accumulator.Add(Stopwatch.Frequency / 1000, count: 3);
            accumulator.SetDetail("bytes_in=10 bytes_out=4");
        }
        var fields = Lines(writer).Single().Split(',');
        var header = StageTimingLog.Header.Split(',');
        Assert.AreEqual("bytes_in=10 bytes_out=4", fields[Array.IndexOf(header, "detail")]);
        Assert.AreEqual("3", fields[Array.IndexOf(header, "count")]);
        Assert.AreEqual(1d, double.Parse(fields[Array.IndexOf(header, "elapsed_ms")], CultureInfo.InvariantCulture), 0.01);
    }

    [TestMethod()]
    public void LiveManagedBytesRowTest() {
        var writer = new StringWriter();
        var log = new StageTimingLog(writer, TextWriter.Null, DateTime.UtcNow);
        var bytes = log.LiveManagedBytes(null, "console library live heap");
        Assert.IsTrue(bytes > 0);
        var fields = Lines(writer).Single().Split(',');
        var header = StageTimingLog.Header.Split(',');
        Assert.AreEqual("console library live heap", fields[Array.IndexOf(header, "stage")]);
        Assert.AreEqual("bytes=" + bytes.ToString(CultureInfo.InvariantCulture), fields[Array.IndexOf(header, "detail")]);
        Assert.IsTrue(int.Parse(fields[Array.IndexOf(header, "gen2")], CultureInfo.InvariantCulture) >= 1, "The size is taken after a full collection.");
    }

    [TestMethod()]
    public void CaptureForTestingTest() {
        var wasEnabled = StageTiming.IsEnabled;
        var writer = new StringWriter();
        using (StageTiming.CaptureForTesting(writer)) {
            Assert.IsTrue(StageTiming.IsEnabled);
            StageTiming.Measure("msp#1", "library parse").Dispose();
            using (var step = StageTiming.Accumulate("msp#1", "library compact")) {
                step.Add(1);
            }
            Assert.IsNotNull(StageTiming.LiveManagedBytes(null, "live heap"));
        }
        Assert.AreEqual(wasEnabled, StageTiming.IsEnabled, "Restored when the capture ends.");
        var stages = Lines(writer).Select(line => line.Split(',')[1]).ToArray();
        CollectionAssert.AreEqual(new[] { "library parse", "library compact", "live heap" }, stages);
    }

    [TestMethod()]
    public void LibraryLabelTest() {
        Assert.AreEqual("msp#1", StageTiming.LibraryLabel("msp", 1));
        Assert.AreEqual("text#12", StageTiming.LibraryLabel("text", 12));
    }

    private static string[] Lines(StringWriter writer) {
        return writer.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
    }

    private sealed class FailingWriter : TextWriter
    {
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void WriteLine(string? value) {
            throw new IOException("disk full");
        }
    }
}
