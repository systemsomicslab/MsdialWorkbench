using System;
using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;

using CompMs.Common.Components;
using CompMs.MsdialCore.DataObj;

namespace CompMs.MsdialCore.Parser
{
    public class PeakInfoSerializer : ChromatogramSerializer<ChromatogramPeakInfo> {
        /*
         * File format
         * 
         * Peak info chunk
         *   File id: 4 byte
         *   Number of Chromatogram peak: 4 byte
         *   PeakTop horizontal axis value: 4 byte
         *   PeakLeft horizontal axis value: 4 byte
         *   PeakRight horizontal axis value: 4 byte
         *   
         *   Chromatogram chunk
         *     Horizontal value: 4 byte
         *     Intensity: 4 byte
         */

        internal PeakInfoSerializer(ChromXType mainType) {
            ChromXType = mainType;
        }

        public ChromXType ChromXType { get; } = ChromXType.RT;

        public override void Serialize(Stream stream, ChromatogramPeakInfo chromatogram) {
            WritePeakInfo(stream, chromatogram);
        }

        public override ChromatogramPeakInfo Deserialize(Stream stream) {
            return ReadPeakInfo(stream);
        }

        private const int HeaderSize = 20;
        private const int PointSize = 8;

        private ChromatogramPeakInfo ReadPeakInfo(Stream stream) {
            var header = ArrayPool<byte>.Shared.Rent(HeaderSize);
            try {
                Read(stream, header, HeaderSize);
                return new ChromatogramPeakInfo(
                    BitConverter.ToInt32(header, 0),
                    ReadPeaks(stream, BitConverter.ToInt32(header, 4)),
                    ChromXType,
                    ChromXUnit.Min,
                    BitConverter.ToSingle(header, 8),
                    BitConverter.ToSingle(header, 12),
                    BitConverter.ToSingle(header, 16)
                    );
            }
            finally {
                ArrayPool<byte>.Shared.Return(header);
            }
        }

        private static ValuePeak[] ReadPeaks(Stream stream, int length) {
            var buf = ArrayPool<byte>.Shared.Rent(PointSize * length);
            try {
                Read(stream, buf, PointSize * length);

                var peaks = new ValuePeak[length];
                for (int i = 0; i < length; i++) {
                    peaks[i] = new ValuePeak(i, BitConverter.ToSingle(buf, i * PointSize), -1, BitConverter.ToSingle(buf, i * PointSize + 4));
                }
                return peaks;
            }
            finally {
                ArrayPool<byte>.Shared.Return(buf);
            }
        }

        // A rented buffer holds what its last user left in it. What a truncated file does not give is read as zero.
        private static void Read(Stream stream, byte[] buf, int size) {
            var length = 0;
            while (length < size) {
                var read = stream.Read(buf, length, size - length);
                if (read <= 0) {
                    Array.Clear(buf, length, size - length);
                    return;
                }
                length += read;
            }
        }

        private static void WritePeakInfo(Stream stream, ChromatogramPeakInfo info) {
            var points = info.Points;
            var count = points?.Length ?? info.Chromatogram.Count;
            var size = HeaderSize + PointSize * count;
            var buf = ArrayPool<byte>.Shared.Rent(size);
            try {
                var ints = MemoryMarshal.Cast<byte, int>(buf.AsSpan(0, size));
                ints[0] = info.FileID;
                ints[1] = count;

                var floats = MemoryMarshal.Cast<byte, float>(buf.AsSpan(0, size)).Slice(2);
                floats[0] = (float)info.ChromXsTop.Value;
                floats[1] = (float)info.ChromXsLeft.Value;
                floats[2] = (float)info.ChromXsRight.Value;

                floats = floats.Slice(3);
                if (points is not null) {
                    for (int i = 0; i < points.Length; i++) {
                        floats[2 * i] = (float)points[i].Time;
                        floats[2 * i + 1] = (float)points[i].Intensity;
                    }
                }
                else {
                    for (int i = 0; i < count; i++) {
                        var peak = info.Chromatogram[i];
                        floats[2 * i] = (float)peak.ChromXs.Value;
                        floats[2 * i + 1] = (float)peak.Intensity;
                    }
                }
                stream.Write(buf, 0, size);
            }
            finally {
                ArrayPool<byte>.Shared.Return(buf);
            }
        }
    }
}
