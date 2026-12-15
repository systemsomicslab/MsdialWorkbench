using MessagePack;
using MessagePack.Formatters;
using MessagePack.Resolvers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.Common.MessagePack.Tests
{
    /// <summary>
    /// The pipelined writer must leave exactly what <see cref="LargeListMessagePack.Serialize{T}(Stream, IReadOnlyList{T}, IFormatterResolver)"/>
    /// leaves: the same bytes from the same calls on the stream, also when the serialization or the stream fails.
    /// </summary>
    [TestClass]
    [DoNotParallelize] // OffsetCutoff is a static the tests set
    public class LargeListWritePipelineTests
    {
        private int _cutoff;

        [TestInitialize]
        public void Initialize() {
            _cutoff = LargeListMessagePack.OffsetCutoff;
        }

        [TestCleanup]
        public void Cleanup() {
            LargeListMessagePack.OffsetCutoff = _cutoff;
        }

        [DataTestMethod]
        [DataRow(0, 1L << 30)]   // an empty list: nothing written
        [DataRow(1, 1L << 30)]   // one chunk
        [DataRow(25, 1L << 30)]  // several chunks, the queue never full
        [DataRow(25, 1L)]        // several chunks, one at a time
        [DataRow(25, 2000L)]     // several chunks, a few at a time
        public void PipelinedWritesTheSerialBytesWithTheSerialCalls(int count, long queueBytes) {
            LargeListMessagePack.OffsetCutoff = 256;
            var items = Samples(count, seed: count);

            var serial = new RecordingStream();
            LargeListMessagePack.Serialize(serial, items, StandardResolver.Instance);
            var pipelined = new RecordingStream();
            LargeListMessagePack.SerializePipelined(pipelined, items, StandardResolver.Instance, queueBytes);

            CollectionAssert.AreEqual(serial.ToArray(), pipelined.ToArray());
            CollectionAssert.AreEqual(serial.Calls, pipelined.Calls);
            if (count == 25) {
                Assert.IsTrue(serial.Calls.Count > 4, "several chunks expected");
            }

            pipelined.Position = 0;
            var actual = LargeListMessagePack.Deserialize<Sample>(pipelined);
            Assert.AreEqual(items.Length, actual.Count);
            for (var i = 0; i < items.Length; i++) {
                CollectionAssert.AreEqual(items[i].Xs, actual[i].Xs);
            }
        }

        [TestMethod]
        public void PipelinedWritesNilForANullList() {
            var serial = new RecordingStream();
            LargeListMessagePack.Serialize(serial, (IReadOnlyList<Sample>)null, StandardResolver.Instance);
            var pipelined = new RecordingStream();
            LargeListMessagePack.SerializePipelined(pipelined, (IReadOnlyList<Sample>)null, StandardResolver.Instance, 1024);

            CollectionAssert.AreEqual(new byte[] { MessagePackCode.Nil }, pipelined.ToArray());
            CollectionAssert.AreEqual(serial.Calls, pipelined.Calls);
        }

        [TestMethod]
        public void OnePipelineWritesEachListAsTheSerialMethodWould() {
            LargeListMessagePack.OffsetCutoff = 300;
            var lists = new IReadOnlyList<Sample>[] { Samples(17, 1), null, Samples(0, 2), Samples(1, 3), Samples(40, 4) };

            using (var pipeline = new LargeListWritePipeline<Sample>(lists, StandardResolver.Instance, 700)) {
                Assert.AreEqual(lists.Length, pipeline.Count);
                foreach (var list in lists) {
                    var serial = new RecordingStream();
                    LargeListMessagePack.Serialize(serial, list, StandardResolver.Instance);
                    var pipelined = new RecordingStream();
                    pipeline.WriteNext(pipelined);
                    CollectionAssert.AreEqual(serial.ToArray(), pipelined.ToArray());
                    CollectionAssert.AreEqual(serial.Calls, pipelined.Calls);
                }
                Assert.ThrowsException<InvalidOperationException>(() => pipeline.WriteNext(new MemoryStream()));
            }
        }

        [TestMethod]
        public void TheCutoffIsReadWhenThePipelineIsMade() {
            LargeListMessagePack.OffsetCutoff = 256;
            var items = Samples(25, 5);
            var serial = new MemoryStream();
            LargeListMessagePack.Serialize(serial, items, StandardResolver.Instance);

            var pipelined = new MemoryStream();
            using (var pipeline = new LargeListWritePipeline<Sample>(new[] { items }, StandardResolver.Instance, 1)) {
                LargeListMessagePack.OffsetCutoff = _cutoff;
                pipeline.WriteNext(pipelined);
            }
            CollectionAssert.AreEqual(serial.ToArray(), pipelined.ToArray());
        }

        [DataTestMethod]
        [DataRow(0)]   // in the first chunk
        [DataRow(11)]  // in a later chunk
        [DataRow(24)]  // the last item
        public void ASerializationErrorSurfacesWithItsTypeAfterTheChunksBeforeIt(int failAt) {
            LargeListMessagePack.OffsetCutoff = 256;
            var items = Probes(25, failAt);
            var resolver = ProbeResolver(new ProbeCounter());

            var serial = new RecordingStream();
            var serialError = Assert.ThrowsException<InvalidDataException>(() => LargeListMessagePack.Serialize(serial, items, resolver));
            var pipelined = new RecordingStream();
            var pipelinedError = Assert.ThrowsException<InvalidDataException>(() => LargeListMessagePack.SerializePipelined(pipelined, items, resolver, 1));

            Assert.AreEqual(serialError.Message, pipelinedError.Message);
            // The original exception, thrown on the serializing thread: its stack names the formatter.
            StringAssert.Contains(pipelinedError.StackTrace, nameof(ProbeFormatter));
            CollectionAssert.AreEqual(serial.ToArray(), pipelined.ToArray());
            CollectionAssert.AreEqual(serial.Calls, pipelined.Calls);
            if (failAt == 11) {
                Assert.IsTrue(pipelined.Length > 0, "the chunks before the failing one are written");
            }
        }

        [TestMethod]
        public void AnErrorInTheNextListSurfacesWhenThatListIsWritten() {
            LargeListMessagePack.OffsetCutoff = 256;
            var first = Probes(30, failAt: -1);
            var second = Probes(30, failAt: 20);
            var resolver = ProbeResolver(new ProbeCounter());

            using (var pipeline = new LargeListWritePipeline<Probe>(new[] { first, second }, resolver, 1L << 20)) {
                var a = new MemoryStream();
                pipeline.WriteNext(a);
                var expected = new MemoryStream();
                LargeListMessagePack.Serialize(expected, first, resolver);
                CollectionAssert.AreEqual(expected.ToArray(), a.ToArray());

                var b = new RecordingStream();
                Assert.ThrowsException<InvalidDataException>(() => pipeline.WriteNext(b));
                var serial = new RecordingStream();
                Assert.ThrowsException<InvalidDataException>(() => LargeListMessagePack.Serialize(serial, second, resolver));
                CollectionAssert.AreEqual(serial.ToArray(), b.ToArray());
            }
        }

        [TestMethod]
        public void AFailingStreamStopsTheSerializingThread() {
            LargeListMessagePack.OffsetCutoff = 256;
            var counter = new ProbeCounter();
            var items = Probes(2000, failAt: -1);
            var unobserved = 0;
            EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) => Interlocked.Increment(ref unobserved);
            TaskScheduler.UnobservedTaskException += handler;
            try {
                var stream = new RecordingStream { FailOnWrite = 3 };
                var error = Assert.ThrowsException<IOException>(() => LargeListMessagePack.SerializePipelined(stream, items, ProbeResolver(counter), 1));
                Assert.AreEqual("Simulated write failure.", error.Message);

                // The serializing thread ended before the call returned: nothing is serialized afterwards, and far
                // from all the items were (the queue holds one chunk).
                var serializedAtReturn = counter.Serialized;
                Thread.Sleep(200);
                Assert.AreEqual(serializedAtReturn, counter.Serialized);
                Assert.IsTrue(serializedAtReturn < items.Length, $"{serializedAtReturn} of {items.Length} serialized");

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                Assert.AreEqual(0, unobserved);
            }
            finally {
                TaskScheduler.UnobservedTaskException -= handler;
            }
        }

        [TestMethod]
        public void DisposingBeforeEveryListIsWrittenStopsTheSerializingThread() {
            LargeListMessagePack.OffsetCutoff = 256;
            var counter = new ProbeCounter();
            var lists = Enumerable.Range(0, 5).Select(_ => Probes(500, failAt: -1)).ToArray();
            var pipeline = new LargeListWritePipeline<Probe>(lists, ProbeResolver(counter), 1);
            pipeline.WriteNext(new MemoryStream());
            pipeline.Dispose();

            var serializedAtReturn = counter.Serialized;
            Thread.Sleep(200);
            Assert.AreEqual(serializedAtReturn, counter.Serialized);
            Assert.IsTrue(serializedAtReturn < 2500);
            Assert.ThrowsException<ObjectDisposedException>(() => pipeline.WriteNext(new MemoryStream()));
            pipeline.Dispose();
        }

        [TestMethod]
        public void TheQueueMustHoldAByte() {
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new LargeListWritePipeline<Sample>(new IReadOnlyList<Sample>[0], StandardResolver.Instance, 0));
        }

        private static Sample[] Samples(int count, int seed) {
            var random = new Random(seed);
            var items = new Sample[count];
            for (var i = 0; i < count; i++) {
                // Half random, half repeated: chunks that compress, as library records do.
                var xs = new byte[40 + random.Next(40)];
                random.NextBytes(xs);
                for (var j = xs.Length / 2; j < xs.Length; j++) {
                    xs[j] = (byte)(j % 7);
                }
                items[i] = new Sample { Xs = xs };
            }
            return items;
        }

        private static Probe[] Probes(int count, int failAt) {
            var random = new Random(count * 31 + failAt);
            return Enumerable.Range(0, count).Select(i => {
                var xs = new byte[40];
                random.NextBytes(xs);
                return new Probe { Index = i, Fail = i == failAt, Xs = xs };
            }).ToArray();
        }

        private static IFormatterResolver ProbeResolver(ProbeCounter counter) {
            return CompositeResolver.Create(new IMessagePackFormatter[] { new ProbeFormatter(counter) }, new IFormatterResolver[] { StandardResolver.Instance });
        }

        [MessagePackObject]
        public class Sample
        {
            [Key(0)]
            public byte[] Xs { get; set; }
        }

        public class Probe
        {
            public int Index { get; set; }
            public bool Fail { get; set; }
            public byte[] Xs { get; set; }
        }

        public sealed class ProbeCounter
        {
            private int _serialized;
            public int Serialized => Volatile.Read(ref _serialized);
            public void Add() => Interlocked.Increment(ref _serialized);
        }

        public sealed class ProbeFormatter : IMessagePackFormatter<Probe>
        {
            private readonly ProbeCounter _counter;

            public ProbeFormatter(ProbeCounter counter) {
                _counter = counter;
            }

            public void Serialize(ref MessagePackWriter writer, Probe value, MessagePackSerializerOptions options) {
                if (value.Fail) {
                    throw new InvalidDataException($"Probe {value.Index} cannot be serialized.");
                }
                writer.WriteArrayHeader(2);
                writer.Write(value.Index);
                writer.Write(value.Xs);
                _counter.Add();
            }

            public Probe Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options) {
                throw new NotSupportedException();
            }
        }

        /// <summary>A memory stream that records each write call (kind, length and bytes), and can fail on its n-th write.</summary>
        private sealed class RecordingStream : MemoryStream
        {
            public List<string> Calls { get; } = new List<string>();
            public int FailOnWrite { get; set; }

            public override void Write(byte[] buffer, int offset, int count) {
                Record($"Write {count} {Convert.ToBase64String(buffer, offset, count)}");
                base.Write(buffer, offset, count);
            }

            public override void WriteByte(byte value) {
                Record($"WriteByte {value}");
                base.WriteByte(value);
            }

            private void Record(string call) {
                Calls.Add(call);
                if (FailOnWrite > 0 && Calls.Count == FailOnWrite) {
                    throw new IOException("Simulated write failure.");
                }
            }
        }
    }
}
