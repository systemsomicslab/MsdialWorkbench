using System.Threading;

namespace CompMs.Common.MessagePack {
    /// <summary>
    /// Where <see cref="LargeListMessagePack"/> says how long a list took to write, split into serializing the items,
    /// compressing the chunks (LZ4) and handing them to the stream. For speed measurements only.
    /// </summary>
    /// <remarks>
    /// Times are <see cref="System.Diagnostics.Stopwatch"/> ticks. The stream's share is whatever the stream does with
    /// the bytes: into a zip entry that is the Deflate compression and the write of its output. Several lists may be
    /// added to one instance, also from several threads.
    /// </remarks>
    public sealed class LargeListSerializeTimes {
        private long _serializeTicks;
        private long _compressTicks;
        private long _writeTicks;
        private long _waitTicks;
        private int _chunks;
        private long _uncompressedBytes;
        private long _compressedBytes;

        /// <summary>Serializing the items into the chunk buffer.</summary>
        public long SerializeTicks => Interlocked.Read(ref _serializeTicks);

        /// <summary>Compressing the chunks with LZ4.</summary>
        public long CompressTicks => Interlocked.Read(ref _compressTicks);

        /// <summary>Writing the compressed chunks to the stream.</summary>
        public long WriteTicks => Interlocked.Read(ref _writeTicks);

        /// <summary>The writing thread's wait for the pipeline's chunks.</summary>
        public long WaitTicks => Interlocked.Read(ref _waitTicks);

        /// <summary>The chunks written.</summary>
        public int Chunks => Volatile.Read(ref _chunks);

        /// <summary>The chunks' bytes before LZ4.</summary>
        public long UncompressedBytes => Interlocked.Read(ref _uncompressedBytes);

        /// <summary>The bytes handed to the stream, chunk headers included.</summary>
        public long CompressedBytes => Interlocked.Read(ref _compressedBytes);

        internal void AddSerialize(long ticks) {
            Interlocked.Add(ref _serializeTicks, ticks);
        }

        internal void AddWait(long ticks) {
            Interlocked.Add(ref _waitTicks, ticks);
        }

        internal void AddWrite(long ticks) {
            Interlocked.Add(ref _writeTicks, ticks);
        }

        internal void AddChunk(long compressTicks, long writeTicks, long uncompressedBytes, long compressedBytes) {
            Interlocked.Add(ref _compressTicks, compressTicks);
            Interlocked.Add(ref _writeTicks, writeTicks);
            Interlocked.Increment(ref _chunks);
            Interlocked.Add(ref _uncompressedBytes, uncompressedBytes);
            Interlocked.Add(ref _compressedBytes, compressedBytes);
        }
    }
}
