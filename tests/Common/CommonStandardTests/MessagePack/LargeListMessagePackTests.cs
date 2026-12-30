using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;

namespace CompMs.Common.MessagePack.Tests
{
    [TestClass()]
    public class LargeListMessagePackTests
    {
        [TestMethod()]
        [DataRow(100)]
        // [DataRow(13421775)] // 1073741823 / 80 = 13421772.8
        // [DataRow(20000000)]
        // [DataRow(1073741823)]
        // [DataRow(1073741825)]
        public void SaveAndLoadLargeSampleTest(int size) {
            var datas = new LargeSample[size];
            for (int i = 0; i < datas.Length; i++) {
                datas[i] = new LargeSample();
            }
            var memory = new MemoryStream();
            LargeListMessagePack.Serialize(memory, datas);
            memory.Seek(0, SeekOrigin.Begin);
            var actual = LargeListMessagePack.Deserialize<LargeSample>(memory);
            Assert.AreEqual(datas.Length, actual.Count);
        }

        [TestMethod()]
        [DataRow(100)]
        //[DataRow(13421775)] // 1073741823 / 80 = 13421772.8
        //[DataRow(20000000)]
        // [DataRow(1073741823)]
        // [DataRow(1073741825)]
        public void SaveAndLoadSmallSampleTest(int size) {
            var datas = new SmallSample[size];
            for (int i = 0; i < datas.Length; i++) {
                datas[i] = new SmallSample();
            }
            var memory = new MemoryStream();
            LargeListMessagePack.Serialize(memory, datas);
            memory.Seek(0, SeekOrigin.Begin);
            var actual = LargeListMessagePack.Deserialize<SmallSample>(memory);
            Assert.AreEqual(datas.Length, actual.Count);
        }

        [TestMethod()]
        public void SerializeAndDeserializeSmallSampleBytesTest() {
            var datas = new SmallSample[] {
                new SmallSample(),
                new SmallSample(),
            };
            var memory = new MemoryStream();
            LargeListMessagePack.Serialize(memory, datas);
            var bytes = memory.ToArray();

            memory.Position = 0;
            var actual = LargeListMessagePack.Deserialize<SmallSample>(memory);
            var roundTrip = new MemoryStream();
            LargeListMessagePack.Serialize(roundTrip, actual);

            CollectionAssert.AreEqual(bytes, roundTrip.ToArray());
            Assert.AreEqual(datas.Length, actual.Count);
        }

        [TestMethod()]
        public void DeserializeSerializedLargeSampleLegacyBytesTest() {
            var bytes = HexToBytes("C90000002463D20000001DF00E9200000000919A0102030405060708090A919A0B0C0D0E0F1011121314");
            var actual = LargeListMessagePack.Deserialize<LargeSample>(new MemoryStream(bytes));

            Assert.AreEqual(2, actual.Count);
            CollectionAssert.AreEqual(new long[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, actual[0].Xs);
            CollectionAssert.AreEqual(new long[] { 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 }, actual[1].Xs);
        }

        [TestMethod()]
        public void DeserializeSerializedFixedSampleBytesTest() {
            var bytes = HexToBytes("C90000002663D20000001FF010920000000092C40401020304C4040506070892C404090A0B0CC4040D0E0F10");
            var actual = LargeListMessagePack.Deserialize<FixedSample>(new MemoryStream(bytes));

            Assert.AreEqual(2, actual.Count);
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, actual[0].Xs);
            CollectionAssert.AreEqual(new byte[] { 5, 6, 7, 8 }, actual[0].Ys);
            CollectionAssert.AreEqual(new byte[] { 9, 10, 11, 12 }, actual[1].Xs);
            CollectionAssert.AreEqual(new byte[] { 13, 14, 15, 16 }, actual[1].Ys);
        }

        [TestMethod()]
        public void DeserializeSerializedSmallSampleBytesTest() {
            var bytes = HexToBytes("C90000000D63D2000000077092000000009090");
            var actual = LargeListMessagePack.Deserialize<SmallSample>(new MemoryStream(bytes));

            Assert.AreEqual(2, actual.Count);
        }

        [TestMethod()]
        public void DeserializeSerializedSmallSampleBytesRoundTripTest() {
            var bytes = HexToBytes("C90000000D63D2000000077092000000009090");
            var actual = LargeListMessagePack.Deserialize<SmallSample>(new MemoryStream(bytes));
            var roundTrip = new MemoryStream();
            LargeListMessagePack.Serialize(roundTrip, actual);

            Assert.AreEqual(actual.Count, LargeListMessagePack.Deserialize<SmallSample>(new MemoryStream(roundTrip.ToArray())).Count);
        }

        [TestMethod()]
        public void DeserializeSerializedFixedSampleLegacyBytesTest() {
            var bytes = HexToBytes("C90000000D63D2000000077092000000009090");
            var actual = LargeListMessagePack.Deserialize<FixedSample>(new MemoryStream(bytes));

            Assert.AreEqual(2, actual.Count);
        }

        [TestMethod()]
        public void DeserializeAtSerializedFixedSampleBytesTest() {
            var bytes = HexToBytes("C90000002663D20000001FF010920000000092C40401020304C4040506070892C404090A0B0CC4040D0E0F10");
            var actual = LargeListMessagePack.DeserializeAt<FixedSample>(new MemoryStream(bytes), 1);

            CollectionAssert.AreEqual(new byte[] { 9, 10, 11, 12 }, actual.Xs);
            CollectionAssert.AreEqual(new byte[] { 13, 14, 15, 16 }, actual.Ys);
        }

        [TestMethod()]
        public void DeserializeAtSerializedLargeSampleBytesTest() {
            var bytes = HexToBytes("C90000002463D20000001DF00E9200000000919A0102030405060708090A919A0B0C0D0E0F1011121314");
            var actual = LargeListMessagePack.DeserializeAt<LargeSample>(new MemoryStream(bytes), 0);

            CollectionAssert.AreEqual(new long[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, actual.Xs);
        }

        // These byte strings are what MessagePack 1.x (MS-DIAL releases up to now) wrote for the same lists.
        [TestMethod()]
        public void SerializeWritesTheBytesEarlierReleasesWrote() {
            var small = LargeListMessagePack.Deserialize<SmallSample>(new MemoryStream(HexToBytes("C90000000D63D2000000077092000000009090")));
            AssertSerializedHex("C90000000D63D2000000077092000000009090", small);

            var large = LargeListMessagePack.Deserialize<LargeSample>(new MemoryStream(HexToBytes("C90000002463D20000001DF00E9200000000919A0102030405060708090A919A0B0C0D0E0F1011121314")));
            AssertSerializedHex("C90000002463D20000001DF00E9200000000919A0102030405060708090A919A0B0C0D0E0F1011121314", large);

            var fixedSamples = LargeListMessagePack.Deserialize<FixedSample>(new MemoryStream(HexToBytes("C90000002663D20000001FF010920000000092C40401020304C4040506070892C404090A0B0CC4040D0E0F10")));
            AssertSerializedHex("C90000002663D20000001FF010920000000092C40401020304C4040506070892C404090A0B0CC4040D0E0F10", fixedSamples);
        }

        [TestMethod()]
        public void SerializeWritesNilForNullAndNothingForEmpty() {
            AssertSerializedHex("C0", (IReadOnlyList<SmallSample>)null);
            AssertSerializedHex("", new SmallSample[0]);
        }

        [TestMethod()]
        public void SerializeSplitsChunksAtTheCutoffAsEarlierReleasesDid() {
            var cutoff = LargeListMessagePack.OffsetCutoff;
            try {
                LargeListMessagePack.OffsetCutoff = 64;
                var datas = new RandomSample[10];
                for (int i = 0; i < datas.Length; i++) {
                    datas[i] = new RandomSample(40);
                }
                var memory = new MemoryStream();
                LargeListMessagePack.Serialize(memory, datas);

                memory.Position = 0;
                var chunks = new List<List<RandomSample>>(LargeListMessagePack.DeserializeIncremental<RandomSample>(memory));
                Assert.AreEqual(5, chunks.Count);
                memory.Position = 0;
                var actual = LargeListMessagePack.Deserialize<RandomSample>(memory);
                Assert.AreEqual(datas.Length, actual.Count);
                for (int i = 0; i < datas.Length; i++) {
                    CollectionAssert.AreEqual(datas[i].Xs, actual[i].Xs);
                }
                memory.Position = 0;
                CollectionAssert.AreEqual(datas[7].Xs, LargeListMessagePack.DeserializeAt<RandomSample>(memory, 7).Xs);
            }
            finally {
                LargeListMessagePack.OffsetCutoff = cutoff;
            }
        }

        [TestMethod()]
        public void TheBufferGivesBackWhatWasWrittenAcrossItsSegments() {
            var random = new Random(1);
            var buffer = new LargeListMessagePack.GrowableBuffer();
            // Asked for more than it writes, as MessagePackWriter does; larger than the next segment; larger than any segment.
            var requests = new (int Hint, int Written)[] { (9, 9), (65000, 60000), (70000, 1), (300000, 300000), (0, 17), (20000000, 20000000), (5, 5), (40000000, 3), (100, 100) };
            foreach (var isLarge in new[] { true, false, true }) {
                buffer.Reset();
                var expected = new MemoryStream();
                expected.Write(new byte[] { 0x92, 0, 0, 0, 0 }, 0, 5);
                foreach (var (hint, written) in isLarge ? requests : new[] { (9, 9), (2, 2) }) {
                    var bytes = new byte[written];
                    random.NextBytes(bytes);
                    expected.Write(bytes, 0, written);
                    var span = buffer.GetSpan(hint);
                    Assert.IsTrue(span.Length >= Math.Max(hint, 1));
                    bytes.CopyTo(span);
                    buffer.Advance(written);
                }
                buffer.WriteArrayHeaderAtStart(2);

                Assert.AreEqual((int)expected.Length, buffer.Length);
                var actual = new byte[buffer.Length];
                buffer.CopyTo(actual);
                Assert.IsTrue(expected.ToArray().AsSpan().SequenceEqual(actual));
            }
        }

        [TestMethod()]
        public void ChunksOfSeveralSegmentsAreWrittenAsTheirItemsAre() {
            var cutoff = LargeListMessagePack.OffsetCutoff;
            try {
                LargeListMessagePack.OffsetCutoff = 500000;
                var datas = new RandomSample[40];
                for (int i = 0; i < datas.Length; i++) {
                    datas[i] = new RandomSample(i % 7 == 3 ? 200000 : 1000 * i + 1);
                }
                var memory = new MemoryStream();
                LargeListMessagePack.Serialize(memory, datas);

                memory.Position = 0;
                var chunks = new List<List<RandomSample>>(LargeListMessagePack.DeserializeIncremental<RandomSample>(memory));
                Assert.IsTrue(chunks.Count > 2);
                // Each chunk is the one that a list of its items alone gives, so nothing of an earlier chunk is left in it.
                var alone = new MemoryStream();
                foreach (var chunk in chunks) {
                    LargeListMessagePack.Serialize(alone, chunk);
                }
                Assert.IsTrue(memory.ToArray().AsSpan().SequenceEqual(alone.ToArray()));
                memory.Position = 0;
                var actual = LargeListMessagePack.Deserialize<RandomSample>(memory);
                Assert.AreEqual(datas.Length, actual.Count);
                for (int i = 0; i < datas.Length; i++) {
                    Assert.IsTrue(datas[i].Xs.AsSpan().SequenceEqual(actual[i].Xs));
                }
            }
            finally {
                LargeListMessagePack.OffsetCutoff = cutoff;
            }
        }

        [TestMethod()]
        public void SerializeWithTimesWritesTheSameBytesAndCountsTheChunks() {
            var cutoff = LargeListMessagePack.OffsetCutoff;
            try {
                LargeListMessagePack.OffsetCutoff = 64;
                var datas = new RandomSample[10];
                for (int i = 0; i < datas.Length; i++) {
                    datas[i] = new RandomSample(40);
                }
                var plain = new MemoryStream();
                LargeListMessagePack.Serialize(plain, datas, global::MessagePack.Resolvers.StandardResolver.Instance);
                var timed = new MemoryStream();
                var times = new LargeListSerializeTimes();
                LargeListMessagePack.Serialize(timed, datas, global::MessagePack.Resolvers.StandardResolver.Instance, times);

                CollectionAssert.AreEqual(plain.ToArray(), timed.ToArray(), "The timing must not change a byte.");
                Assert.AreEqual(5, times.Chunks);
                Assert.AreEqual(timed.Length, times.CompressedBytes, "Every byte written is a chunk's.");
                Assert.IsTrue(times.UncompressedBytes > 0);
                Assert.IsTrue(times.SerializeTicks >= 0 && times.CompressTicks > 0 && times.WriteTicks >= 0);

                var nullTimes = new LargeListSerializeTimes();
                var nil = new MemoryStream();
                LargeListMessagePack.Serialize(nil, (IReadOnlyList<RandomSample>)null, global::MessagePack.Resolvers.StandardResolver.Instance, nullTimes);
                Assert.AreEqual("C0", BitConverter.ToString(nil.ToArray()));
                Assert.AreEqual(0, nullTimes.Chunks);
            }
            finally {
                LargeListMessagePack.OffsetCutoff = cutoff;
            }
        }

        private static void AssertSerializedHex<T>(string expected, IReadOnlyList<T> value) {
            var memory = new MemoryStream();
            LargeListMessagePack.Serialize(memory, value);
            Assert.AreEqual(expected, BitConverter.ToString(memory.ToArray()).Replace("-", string.Empty));
        }

        private static byte[] HexToBytes(string hex) {
            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++) {
                bytes[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber);
            }
            return bytes;
        }

        [TestMethod()]
        [DataRow(100, 100)]
        [DataRow(1000000, 100)]
        //[DataRow(10000000, 100)]
        //[DataRow(100, 10500000)]
        // [DataRow(10737420, 100)] // 1073741823 / 100 = 10737418.23
        // [DataRow(20000000, 100)]
        public void SaveAndLoadRandomSampleTest(int size, int dataSize) {
            var datas = new RandomSample[size];
            for (int i = 0; i < datas.Length; i++) {
                datas[i] = new RandomSample(dataSize);
            }
            var memory = new MemoryStream();
            LargeListMessagePack.Serialize(memory, datas);
            memory.Seek(0, SeekOrigin.Begin);
            var actual = LargeListMessagePack.Deserialize<RandomSample>(memory);
            Assert.AreEqual(datas.Length, actual.Count);
        }

        [TestMethod()]
        public void SaveAndLoadLargeAndLessSampleTest() {
            var datas = new FixedSample[]
            {
                new FixedSample(500000000L, 500000000L),
                new FixedSample(500000000L, 630000000L),
            };
            var memory = new MemoryStream();
            LargeListMessagePack.Serialize(memory, datas);
            memory.Seek(0, SeekOrigin.Begin);
            var actual = LargeListMessagePack.Deserialize<FixedSample>(memory);
            Assert.AreEqual(datas.Length, actual.Count);
        }

        [TestMethod()]
        public void DeserializeSerializedLargeSampleBytesTest() {
            byte[] bytes = {
                0xC9, 0x00, 0x00, 0x00, 
                0x18, 0x63, 0xD2, 0x00, 
                0x00, 0x00, 0x11, 0xF0, 
                0x02, 0x91, 0x00, 0x00, 
                0x00, 0x00, 0x91, 0x9A, 
                0x00, 0x01, 0x02, 0x03, 0x04,
                0x05, 0x06, 0x07, 0x08, 0x09
            };
            using var memory = new MemoryStream(bytes);
            var actual = LargeListMessagePack.Deserialize<LargeSample>(memory);
            Assert.AreEqual(1, actual.Count);
            CollectionAssert.AreEqual(new long[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, actual[0].Xs);
        }

        [DataTestMethod()]
        [DataRow(1, 0)]
        [DataRow(100, 64)]
        //[DataRow(13421775, 8388608)]
        //[DataRow(20000000, 16777216)]
        public void LoadSpecificRandomSampleTest(int size, int index) {
            var datas = new RandomSample[size];
            for (int i = 0; i < datas.Length; i++) {
                datas[i] = new RandomSample(8);
            }
            var memory = new MemoryStream();
            LargeListMessagePack.Serialize(memory, datas);
            memory.Seek(0, SeekOrigin.Begin);
            var actual = LargeListMessagePack.DeserializeAt<RandomSample>(memory, index);
            CollectionAssert.AreEqual(datas[index].Xs, actual.Xs);
        }

        [DataTestMethod()]
        [DataRow(1, 0)]
        [DataRow(100, 64)]
        //[DataRow(13421775, 8388608)]
        //[DataRow(20000000, 16777216)]
        public void LoadSpecificFixedSampleTest(int size, int index) {
            var datas = new FixedSample[size];
            var random = new Random();
            var timer = new Stopwatch();
            for (int i = 0; i < datas.Length; i++) {
                datas[i] = new FixedSample(8, 8);
                random.NextBytes(datas[i].Xs);               
                random.NextBytes(datas[i].Ys);               
            }
            var memory = new MemoryStream();
            timer.Start();
            LargeListMessagePack.Serialize(memory, datas);
            Debug.WriteLine("Serialize: {0} ms", timer.ElapsedMilliseconds);
            memory.Seek(0, SeekOrigin.Begin);
            timer.Restart();
            var actual = LargeListMessagePack.DeserializeAt<FixedSample>(memory, index);
            Debug.WriteLine("Deserialize: {0} ms", timer.ElapsedMilliseconds);
            CollectionAssert.AreEqual(datas[index].Xs, actual.Xs);
            CollectionAssert.AreEqual(datas[index].Ys, actual.Ys);
        }

        [TestMethod()]
        public void LoadWithShortReadsTest() {
            var datas = new RandomSample[1000];
            for (int i = 0; i < datas.Length; i++) {
                datas[i] = new RandomSample(100);
            }

            var memory = new MemoryStream();
            LargeListMessagePack.Serialize(memory, datas);
            var serialized = memory.ToArray();

            using (var stream = new ShortReadStream(serialized, 7)) {
                var actual = LargeListMessagePack.Deserialize<RandomSample>(stream);
                Assert.AreEqual(datas.Length, actual.Count);
            }

            using (var stream = new ShortReadStream(serialized, 7)) {
                var actual = new List<RandomSample>();
                foreach (var chunk in LargeListMessagePack.DeserializeIncremental<RandomSample>(stream)) {
                    actual.AddRange(chunk);
                }
                Assert.AreEqual(datas.Length, actual.Count);
            }

            using (var stream = new ShortReadStream(serialized, 7)) {
                var actual = LargeListMessagePack.DeserializeAt<RandomSample>(stream, 777);
                CollectionAssert.AreEqual(datas[777].Xs, actual.Xs);
            }
        }

        [TestMethod()]
        public void LoadWithTruncatedDataTest() {
            var datas = new RandomSample[1000];
            for (int i = 0; i < datas.Length; i++) {
                datas[i] = new RandomSample(100);
            }

            var memory = new MemoryStream();
            LargeListMessagePack.Serialize(memory, datas);
            var serialized = memory.ToArray();
            Array.Resize(ref serialized, serialized.Length - 1);

            using (var stream = new MemoryStream(serialized)) {
                var actual = LargeListMessagePack.Deserialize<RandomSample>(stream);
                Assert.AreEqual(0, actual.Count);
            }
        }

        [MessagePackObject]
        public class SmallSample {

        }

        [MessagePackObject]
        public class LargeSample {
            // 8 bytes x 10 + header = 80 bytes + header
            [Key(0)]
            public long[] Xs { get; set; } = new long[10];
            // [Key(0)]
            // public long X0 { get; set; }
            // [Key(1)]
            // public long X1 { get; set; }
            // [Key(2)]
            // public long X2 { get; set; }
            // [Key(3)]
            // public long X3 { get; set; }
            // [Key(4)]
            // public long X4 { get; set; }
            // [Key(5)]
            // public long X5 { get; set; }
            // [Key(6)]
            // public long X6 { get; set; }
            // [Key(7)]
            // public long X7 { get; set; }
            // [Key(8)]
            // public long X8 { get; set; }
            // [Key(9)]
            // public long X9 { get; set; }
        }

        [MessagePackObject]
        public class RandomSample {
            private readonly static Random random = new Random();
            public RandomSample(int size) {
                Xs = new byte[size];
                random.NextBytes(Xs);               
            }

            public RandomSample() {

            }

            [Key(0)]
            public byte[] Xs { get; set; }
        }

        [MessagePackObject]
        public class FixedSample {
            public FixedSample(long size1, long size2) {
                Xs = new byte[size1];
                Ys = new byte[size2];
            }

            public FixedSample() {

            }

            [Key(0)]
            public byte[] Xs { get; set; }

            [Key(1)]
            public byte[] Ys { get; set; }
        }

        private sealed class ShortReadStream : MemoryStream {
            private readonly int _maximumReadSize;

            public ShortReadStream(byte[] buffer, int maximumReadSize) : base(buffer, writable: false) {
                _maximumReadSize = maximumReadSize;
            }

            public override int Read(byte[] buffer, int offset, int count) {
                return base.Read(buffer, offset, Math.Min(count, _maximumReadSize));
            }
        }
    }
}