using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using CompMs.Common.Components;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parser;

namespace MsdialCoreTests.Parser
{
    [TestClass]
    public class ChromatogramPeakInfoSerializeTest
    {
        [TestMethod]
        public void SerializeAndDeserialize()
        {
            var peakInfo = ChromatogramSerializerTestHelper.CreateChromatogramPeakInfo(2, 1000);
            var serializer = ChromatogramSerializerFactory.CreatePeakSerializer("CPS1");

            ChromatogramPeakInfo result = null;
            using (var stream = new MemoryStream(100000)) {
                serializer.Serialize(stream, peakInfo);
                stream.Seek(0, SeekOrigin.Begin);
                result = serializer.Deserialize(stream);
            }

            ChromatogramSerializerTestHelper.AreEqual(peakInfo, result);
        }

        [TestMethod]
        public void SerializeAllAndDeserializeAll() {
            var peaks = new List<ChromatogramPeakInfo>(10);
            for (int i = 0; i < 10; i++) {
                peaks.Add(ChromatogramSerializerTestHelper.CreateChromatogramPeakInfo(i, i * i * 20 + 100));
            }

            var serializer = ChromatogramSerializerFactory.CreatePeakSerializer("CPS1");

            IEnumerable<ChromatogramPeakInfo> result = null;
            using (var stream = new MemoryStream(300000)) {
                serializer.SerializeAll(stream, peaks);
                stream.Seek(0, SeekOrigin.Begin);
                result = serializer.DeserializeAll(stream);

                foreach ((var peak, var res) in peaks.Zip(result, (e, a) => (e, a)))
                    ChromatogramSerializerTestHelper.AreEqual(peak, res);
            }
        }

        [TestMethod]
        public void SerializeAllAndDeserializeN() {
            var peaks = new List<ChromatogramPeakInfo>(10);
            for (int i = 0; i < 10; i++) {
                peaks.Add(ChromatogramSerializerTestHelper.CreateChromatogramPeakInfo(i, i * i * 20 + 100));
            }

            var serializer = ChromatogramSerializerFactory.CreatePeakSerializer("CPS1");

            IEnumerable<ChromatogramPeakInfo> result = null;
            using (var stream = new MemoryStream(300000)) {
                serializer.SerializeAll(stream, peaks);
                stream.Seek(0, SeekOrigin.Begin);
                result = serializer.DeserializeN(stream, 5);

                foreach ((var peak, var res) in peaks.Zip(result, (e, a) => (e, a)))
                    ChromatogramSerializerTestHelper.AreEqual(peak, res);
            }
        }

        [TestMethod]
        public void SerializeAllAndDeserializeAt() {
            var peaks = new List<ChromatogramPeakInfo>(10);
            for (int i = 0; i < 10; i++) {
                peaks.Add(ChromatogramSerializerTestHelper.CreateChromatogramPeakInfo(i, i * i * 20 + 100));
            }

            var serializer = ChromatogramSerializerFactory.CreatePeakSerializer("CPS1");

            ChromatogramPeakInfo result = null;
            using (var stream = new MemoryStream(300000)) {
                serializer.SerializeAll(stream, peaks);
                stream.Seek(0, SeekOrigin.Begin);
                result = serializer.DeserializeAt(stream, 7);
            }

            ChromatogramSerializerTestHelper.AreEqual(peaks[7], result);
        }

        [TestMethod]
        public void SerializeAndDeserializeSpecificType()
        {
            var peakInfo = ChromatogramSerializerTestHelper.CreateChromatogramPeakInfo(2, 1000, CompMs.Common.Components.ChromXType.Mz);
            var serializer = ChromatogramSerializerFactory.CreatePeakSerializer("CPS1");

            ChromatogramPeakInfo result = null;
            using (var stream = new MemoryStream(100000)) {
                serializer.Serialize(stream, peakInfo);
                stream.Seek(0, SeekOrigin.Begin);
                result = serializer.Deserialize(stream);
            }

            ChromatogramSerializerTestHelper.AreEqual(peakInfo, result);
        }

        [TestMethod]
        public void SerializeAndDeserializeVersionCheck()
        {
            var version = "CPS1";
            var peakInfo = ChromatogramSerializerTestHelper.CreateChromatogramPeakInfo(2, 1000, CompMs.Common.Components.ChromXType.Mz);
            var serializer = (ChromatogramVersionDecorator<ChromatogramPeakInfo>)ChromatogramSerializerFactory.CreatePeakSerializer(version);

            using (var stream = new MemoryStream(100000)) {
                serializer.Serialize(stream, peakInfo);
                stream.Seek(0, SeekOrigin.Begin);
                var result = serializer.GetVersion(stream);
                Assert.AreEqual(version, result);
            }
        }

        [TestMethod]
        [DataRow("CPS1")]
        [DataRow("CPSTMP")]
        public void ValuesWriteTheSameBytesAsObjects(string version) {
            var objects = new List<ChromatogramPeakInfo>();
            var values = new List<ChromatogramPeakInfo>();
            for (int i = 0; i < 5; i++) {
                using var chromatogram = CreateChromatogram(i * 7, reversed: i == 3);
                objects.Add(new ChromatogramPeakInfo(i, chromatogram.AsPeakArray(), 1.25f, .5f, 2f));
                values.Add(ChromatogramPeakInfo.FromChromatogram(i, chromatogram, 1.25f, .5f, 2f));
            }

            CollectionAssert.AreEqual(Write(version, objects), Write(version, values));
        }

        [TestMethod]
        public void ReadPeaksWriteTheSameBytesAgain() {
            using var chromatogram = CreateChromatogram(20, reversed: false);
            var written = Write("CPS1", [ChromatogramPeakInfo.FromChromatogram(3, chromatogram, 1.25f, .5f, 2f)]);

            var serializer = ChromatogramSerializerFactory.CreatePeakSerializer("CPS1");
            var read = serializer.DeserializeAll(new MemoryStream(written)).ToList();

            CollectionAssert.AreEqual(written, Write("CPS1", read));
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void ValuesGiveTheSameChromatogramAsObjects(bool reversed) {
            using var chromatogram = CreateChromatogram(20, reversed);
            var expected = new ChromatogramPeakInfo(3, chromatogram.AsPeakArray(), 1.25f, .5f, 2f);
            var actual = ChromatogramPeakInfo.FromChromatogram(3, chromatogram, 1.25f, .5f, 2f);
            chromatogram.Dispose();

            Assert.AreEqual(expected.FileID, actual.FileID);
            Assert.AreEqual(expected.ChromXsTop.Value, actual.ChromXsTop.Value);
            Assert.AreEqual(expected.ChromXsLeft.Value, actual.ChromXsLeft.Value);
            Assert.AreEqual(expected.ChromXsRight.Value, actual.ChromXsRight.Value);
            Assert.AreEqual(expected.Chromatogram.Count, actual.Chromatogram.Count);
            foreach (var (e, a) in expected.Chromatogram.Zip(actual.Chromatogram, (e, a) => (e, a))) {
                Assert.AreEqual(e.ID, a.ID);
                Assert.AreEqual(e.Mass, a.Mass);
                Assert.AreEqual(e.Intensity, a.Intensity);
                Assert.AreEqual(e.ChromXs.MainType, a.ChromXs.MainType);
                Assert.AreEqual(e.ChromXs.RT.Value, a.ChromXs.RT.Value);
                Assert.AreEqual(e.ChromXs.RT.Unit, a.ChromXs.RT.Unit);
            }
            Assert.AreSame(actual.Chromatogram, actual.Chromatogram);
        }

        [TestMethod]
        public void TruncatedPointsAreReadAsZero() {
            using var chromatogram = CreateChromatogram(20, reversed: false);
            var written = Write("CPSTMP", [ChromatogramPeakInfo.FromChromatogram(3, chromatogram, 1.25f, .5f, 2f)]);

            var serializer = ChromatogramSerializerFactory.CreatePeakSerializer("CPSTMP");
            var read = serializer.DeserializeAll(new MemoryStream(written, 0, written.Length - 8)).Single();

            Assert.AreEqual(20, read.Chromatogram.Count);
            // The points are sorted by time, so the missing one is the first.
            Assert.AreEqual(0d, read.Chromatogram[0].ChromXs.Value);
            Assert.AreEqual(0d, read.Chromatogram[0].Intensity);
            Assert.AreEqual(chromatogram.Intensity(18), read.Chromatogram[19].Intensity, 1e-3);
        }

        // Two points share a time, so the order of equal times is tested as well.
        private static Chromatogram CreateChromatogram(int size, bool reversed) {
            var points = Enumerable.Range(0, size)
                .Select(i => new ValuePeak(100 + i, (i == 5 ? 4 : i) / 7d + .3, 500d + i / 1000d, i * (size - i) * 12.3 + 1d / 3d));
            return new Chromatogram(reversed ? points.Reverse() : points, ChromXType.RT, ChromXUnit.Min);
        }

        private static byte[] Write(string version, List<ChromatogramPeakInfo> peaks) {
            using var stream = new MemoryStream();
            ChromatogramSerializerFactory.CreatePeakSerializer(version).SerializeAll(stream, peaks);
            return stream.ToArray();
        }
    }
}
