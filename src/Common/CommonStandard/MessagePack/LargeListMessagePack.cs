using MessagePack;
using MessagePack.Formatters;
using MessagePack.Resolvers;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.Common.MessagePack {
    /// <summary>
    /// Writes and reads a list as a sequence of LZ4 chunks in the layout MessagePack 1.x wrote,
    /// so files stay readable by earlier releases.
    /// </summary>
    /// <remarks>
    /// Each chunk is: ext32 header (6 bytes, type 99) + int32 uncompressed length (5 bytes) + LZ4 block.
    /// The uncompressed payload starts with the smallest array header for the chunk's item count,
    /// padded with zeros to 5 bytes, followed by the items.
    /// A null list is a bare nil; an empty list writes nothing.
    /// </remarks>
    public static class LargeListMessagePack {
        public static int OffsetCutoff = 1073741824;
        public const sbyte ExtensionTypeCode = 99;
        public const int HeaderSize = 11;
        private const int ArrayHeaderSize = 5;

        private static readonly MessagePackSerializerOptions CompressionOptions =
            MessagePackSerializerOptions.Standard
                .WithResolver(CompositeResolver.Create(new IMessagePackFormatter[] { new RawPayloadFormatter() }, new IFormatterResolver[] { StandardResolver.Instance }))
                .WithCompression(MessagePackCompression.Lz4Block)
                .WithCompressionMinLength(1);

        public static void Serialize<T>(Stream stream, IReadOnlyList<T> value) {
            Serialize(stream, value, StandardResolver.Instance);
        }

        public static void Serialize<T>(Stream stream, IReadOnlyList<T> value, IFormatterResolver resolver) {
            Serialize(stream, value, resolver, times: null);
        }

        /// <summary>
        /// As <see cref="Serialize{T}(Stream, IReadOnlyList{T}, IFormatterResolver)"/>, and, when
        /// <paramref name="times"/> is not null, adds to it how long the items took to serialize, the chunks to
        /// compress and the stream to take them. For speed measurements only: the bytes written are the same either way.
        /// </summary>
        public static void Serialize<T>(Stream stream, IReadOnlyList<T> value, IFormatterResolver resolver, LargeListSerializeTimes times) {
            var start = times is null ? 0L : Stopwatch.GetTimestamp();
            if (value is null) {
                stream.WriteByte(MessagePackCode.Nil);
                times?.AddSerialize(Stopwatch.GetTimestamp() - start);
                return;
            }

            var options = MessagePackSerializerOptions.Standard.WithResolver(resolver);
            var formatter = options.Resolver.GetFormatterWithVerify<T>();
            var buffer = new GrowableBuffer();
            var count = 0;
            var spent = 0L;
            buffer.Reset();
            for (int i = 0; i < value.Count; i++) {
                var writer = new MessagePackWriter(buffer);
                formatter.Serialize(ref writer, value[i], options);
                writer.Flush();
                count++;
                if (buffer.Length > OffsetCutoff) {
                    spent += WriteChunk(stream, buffer, count, times);
                    buffer.Reset();
                    count = 0;
                }
            }
            if (count > 0) {
                spent += WriteChunk(stream, buffer, count, times);
            }
            // Serializing is what the chunks did not spend.
            times?.AddSerialize(Stopwatch.GetTimestamp() - start - spent);
        }

        /// <summary>
        /// Writes the same bytes, with the same calls on <paramref name="stream"/>, as
        /// <see cref="Serialize{T}(Stream, IReadOnlyList{T}, IFormatterResolver)"/>, while a background thread serializes
        /// and compresses the next chunks: see <see cref="LargeListWritePipeline{T}"/>.
        /// </summary>
        /// <param name="queueBytes">The most compressed bytes made ahead and not yet written.</param>
        public static void SerializePipelined<T>(Stream stream, IReadOnlyList<T> value, IFormatterResolver resolver, long queueBytes) {
            using (var pipeline = new LargeListWritePipeline<T>(new[] { value }, resolver, queueBytes)) {
                pipeline.WriteNext(stream);
            }
        }

        /// <returns>The <see cref="Stopwatch"/> ticks spent compressing and writing, when <paramref name="times"/> is not null; otherwise 0.</returns>
        private static long WriteChunk(Stream stream, GrowableBuffer buffer, int count, LargeListSerializeTimes times) {
            var compressStart = times is null ? 0L : Stopwatch.GetTimestamp();
            var chunk = CompressChunk(buffer, count);
            var writeStart = times is null ? 0L : Stopwatch.GetTimestamp();
            chunk.WriteTo(stream);
            if (times is null) {
                return 0L;
            }
            var end = Stopwatch.GetTimestamp();
            times.AddChunk(writeStart - compressStart, end - writeStart, chunk.UncompressedLength, chunk.Length);
            return end - compressStart;
        }

        /// <summary>
        /// Compresses the chunk in <paramref name="buffer"/> into the bytes <see cref="WriteChunk"/> writes. The buffer
        /// may be reused as soon as this returns.
        /// </summary>
        private static LargeListChunk CompressChunk(GrowableBuffer buffer, int count) {
            buffer.WriteArrayHeaderAtStart(count);
            var compressed = MessagePackSerializer.Serialize(new RawPayload(buffer), CompressionOptions);

            // MessagePack 3 writes the smallest ext header; earlier releases read a fixed ext32 + int32 header.
            var reader = new MessagePackReader(compressed);
            var header = reader.ReadExtensionFormatHeader();
            if (header.TypeCode != ExtensionTypeCode) {
                throw new InvalidOperationException($"Unexpected extension type {header.TypeCode} while compressing a large list.");
            }
            var uncompressedLength = reader.ReadInt32();
            var lz4Offset = (int)reader.Consumed;
            var lz4Length = compressed.Length - lz4Offset;

            var head = new byte[HeaderSize];
            head[0] = MessagePackCode.Ext32;
            WriteBigEndian(head, 1, lz4Length + 5);
            head[5] = unchecked((byte)ExtensionTypeCode);
            head[6] = MessagePackCode.Int32;
            WriteBigEndian(head, 7, uncompressedLength);
            return new LargeListChunk(head, compressed, lz4Offset, lz4Length);
        }

        /// <summary>
        /// The chunks <see cref="Serialize{T}(Stream, IReadOnlyList{T}, IFormatterResolver)"/> writes for
        /// <paramref name="value"/>, in order: written one after another with <see cref="LargeListChunk.WriteTo"/>, they
        /// make the same calls on the stream with the same bytes. Each chunk is serialized and compressed when the
        /// sequence reaches it.
        /// </summary>
        /// <param name="buffer">The chunk buffer, reused for every chunk; it may be shared by lists produced one after another.</param>
        /// <param name="offsetCutoff">The value of <see cref="OffsetCutoff"/> to split at, read once by the caller.</param>
        /// <param name="cancellationToken">Checked before each item.</param>
        /// <param name="times">For the stage timing: when not null, the serializing and LZ4 time (not the time spent between chunks, in the caller) is added to it.</param>
        internal static IEnumerable<LargeListChunk> SerializeChunks<T>(IReadOnlyList<T>? value, IFormatterResolver resolver, GrowableBuffer buffer, int offsetCutoff, CancellationToken cancellationToken, LargeListSerializeTimes? times = null) {
            if (value is null) {
                yield return LargeListChunk.Nil;
                yield break;
            }

            var segment = times is null ? 0L : Stopwatch.GetTimestamp();
            var options = MessagePackSerializerOptions.Standard.WithResolver(resolver);
            var formatter = options.Resolver.GetFormatterWithVerify<T>();
            var count = 0;
            buffer.Reset();
            for (int i = 0; i < value.Count; i++) {
                cancellationToken.ThrowIfCancellationRequested();
                SerializeItem(buffer, formatter, value[i], options);
                count++;
                if (buffer.Length > offsetCutoff) {
                    var chunk = CompressTimed(buffer, count, times, segment);
                    buffer.Reset();
                    count = 0;
                    yield return chunk;
                    segment = times is null ? 0L : Stopwatch.GetTimestamp();
                }
            }
            if (count > 0) {
                var chunk = CompressTimed(buffer, count, times, segment);
                buffer.Reset();
                yield return chunk;
            }
            else {
                times?.AddSerialize(Stopwatch.GetTimestamp() - segment);
            }
        }

        // For the stage timing: the serializing since segmentStart, and the LZ4 of the chunk.
        private static LargeListChunk CompressTimed(GrowableBuffer buffer, int count, LargeListSerializeTimes? times, long segmentStart) {
            if (times is null) {
                return CompressChunk(buffer, count);
            }
            var compressStart = Stopwatch.GetTimestamp();
            var chunk = CompressChunk(buffer, count);
            var end = Stopwatch.GetTimestamp();
            times.AddSerialize(compressStart - segmentStart);
            times.AddChunk(end - compressStart, 0L, chunk.UncompressedLength, chunk.Length);
            return chunk;
        }

        // A MessagePackWriter is a ref struct, which an iterator cannot hold.
        private static void SerializeItem<T>(GrowableBuffer buffer, IMessagePackFormatter<T> formatter, T item, MessagePackSerializerOptions options) {
            var writer = new MessagePackWriter(buffer);
            formatter.Serialize(ref writer, item, options);
            writer.Flush();
        }

        private static void WriteBigEndian(byte[] bytes, int offset, int value) {
            bytes[offset] = (byte)(value >> 24);
            bytes[offset + 1] = (byte)(value >> 16);
            bytes[offset + 2] = (byte)(value >> 8);
            bytes[offset + 3] = (byte)value;
        }

        public static List<T> Deserialize<T>(Stream stream) {
            return Deserialize<T>(stream, StandardResolver.Instance);
        }

        public static List<T> Deserialize<T>(Stream stream, IFormatterResolver resolver) {
            var res = new List<T>();
            foreach (var chunk in DeserializeIncremental<T>(stream, resolver)) {
                res.AddRange(chunk);
            }
            return res;
        }

        public static IEnumerable<List<T>> DeserializeIncremental<T>(Stream stream) {
            return DeserializeIncremental<T>(stream, StandardResolver.Instance);
        }

        public static IEnumerable<List<T>> DeserializeIncremental<T>(Stream stream, IFormatterResolver resolver) {
            var options = MessagePackSerializerOptions.Standard
                .WithResolver(CompositeResolver.Create(new IMessagePackFormatter[] { new ChunkFormatter<T>(index: null) }, new IFormatterResolver[] { resolver }))
                .WithCompression(MessagePackCompression.Lz4Block);
            while (TryReadChunk(stream, out var chunk)) {
                yield return chunk is null ? new List<T>() : MessagePackSerializer.Deserialize<Chunk<T>>(chunk, options).Items;
            }
        }

        /// <summary>Decides from the members of a saved item whether it is needed.</summary>
        internal delegate bool ItemFilter(ref SerializedItem item, MessagePackSerializerOptions options);

        /// <summary>
        /// The items that <paramref name="filter"/> keeps, in the order of the list and as <see cref="Deserialize{T}(Stream)"/>
        /// reads them. The others are passed over in the bytes and never made into objects.
        /// </summary>
        /// <param name="afterRead">Called for each item as soon as it is read, on the thread that read it.</param>
        /// <param name="numThreads">How many threads make the objects.</param>
        internal static List<T> DeserializeSelected<T>(Stream stream, ItemFilter filter, Action<T>? afterRead, int numThreads) {
            var options = MessagePackSerializerOptions.Standard
                .WithResolver(CompositeResolver.Create(new IMessagePackFormatter[] { new SelectedChunkFormatter<T>(filter, afterRead, numThreads) }, new IFormatterResolver[] { StandardResolver.Instance }))
                .WithCompression(MessagePackCompression.Lz4Block);
            var res = new List<T>();
            while (TryReadChunk(stream, out var chunk)) {
                if (chunk is not null) {
                    res.AddRange(MessagePackSerializer.Deserialize<Chunk<T>>(chunk, options).Items);
                }
            }
            return res;
        }

        public static T DeserializeAt<T>(Stream stream, int index) {
            while (TryReadChunk(stream, out var chunk)) {
                if (chunk is null) {
                    continue;
                }
                var options = MessagePackSerializerOptions.Standard
                    .WithResolver(CompositeResolver.Create(new IMessagePackFormatter[] { new ChunkFormatter<T>(index) }, new IFormatterResolver[] { StandardResolver.Instance }))
                    .WithCompression(MessagePackCompression.Lz4Block);
                var result = MessagePackSerializer.Deserialize<Chunk<T>>(chunk, options);
                if (result.Items.Count > 0) {
                    return result.Items[0];
                }
                index -= result.Count;
            }
            return default;
        }

        /// <summary>
        /// Reads one chunk (header and LZ4 body) from the stream.
        /// Returns false when the stream ends before a whole chunk; <paramref name="chunk"/> is null when the header is not an LZ4 chunk.
        /// </summary>
        private static bool TryReadChunk(Stream stream, out byte[]? chunk) {
            chunk = null;
            var head = new byte[HeaderSize];
            if (!FillFromStream(stream, head, 0, HeaderSize)) {
                return false;
            }
            // The header is always ext32 (6 bytes) + int32 (5 bytes); the body follows in the stream.
            if (head[0] != MessagePackCode.Ext32 || unchecked((sbyte)head[5]) != ExtensionTypeCode) {
                return true;
            }
            var extLength = (head[1] << 24) | (head[2] << 16) | (head[3] << 8) | head[4];
            var bodyLength = extLength - 5;
            if (bodyLength < 0) {
                return true;
            }
            var bytes = new byte[HeaderSize + bodyLength];
            Buffer.BlockCopy(head, 0, bytes, 0, HeaderSize);
            if (!FillFromStream(stream, bytes, HeaderSize, bodyLength)) {
                return false;
            }
            chunk = bytes;
            return true;
        }

        private static bool FillFromStream(Stream input, byte[] buffer, int offset, int readSize) {
            int length = 0;
            while (length < readSize) {
                var read = input.Read(buffer, offset + length, readSize - length);
                if (read <= 0) {
                    break;
                }
                length += read;
            }
            return length == readSize;
        }

        private sealed class Chunk<T> {
            public Chunk(List<T> items, int count) {
                Items = items;
                Count = count;
            }

            public List<T> Items { get; }
            public int Count { get; }
        }

#pragma warning disable MsgPack009, MsgPack010
        private sealed class ChunkFormatter<T> : IMessagePackFormatter<Chunk<T>?> {
            private readonly int? _index;

            public ChunkFormatter(int? index) {
                _index = index;
            }

            public Chunk<T> Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options) {
                var peek = reader.CreatePeekReader();
                var count = peek.ReadArrayHeader();
                reader.ReadRaw(ArrayHeaderSize);

                var formatter = options.Resolver.GetFormatterWithVerify<T>();
                if (_index is int index) {
                    if (index >= count) {
                        return new Chunk<T>(new List<T>(0), count);
                    }
                    for (int i = 0; i < index; i++) {
                        reader.Skip();
                    }
                    return new Chunk<T>(new List<T> { formatter.Deserialize(ref reader, options) }, count);
                }

                var items = new List<T>(count);
                for (int i = 0; i < count; i++) {
                    items.Add(formatter.Deserialize(ref reader, options));
                }
                return new Chunk<T>(items, count);
            }

            public void Serialize(ref MessagePackWriter writer, Chunk<T>? value, MessagePackSerializerOptions options) {
                throw new NotSupportedException();
            }
        }

        private sealed class SelectedChunkFormatter<T> : IMessagePackFormatter<Chunk<T>?> {
            private const int ItemsAtOnce = 2048;

            private readonly ItemFilter _filter;
            private readonly Action<T>? _afterRead;
            private readonly int _numThreads;

            public SelectedChunkFormatter(ItemFilter filter, Action<T>? afterRead, int numThreads) {
                _filter = filter;
                _afterRead = afterRead;
                _numThreads = numThreads;
            }

            public Chunk<T> Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options) {
                var peek = reader.CreatePeekReader();
                var count = peek.ReadArrayHeader();
                reader.ReadRaw(ArrayHeaderSize);

                var rest = reader.ReadRaw(reader.Sequence.Length - reader.Consumed);
                if (!rest.IsSingleSegment || !MemoryMarshal.TryGetArray(rest.First, out var data)) {
                    data = new ArraySegment<byte>(rest.ToArray());
                }
                var bytes = data.Array;
                var end = data.Offset + data.Count;

                var places = new List<(int Start, int Length)>();
                var position = data.Offset;
                for (int i = 0; i < count; i++) {
                    var item = new SerializedItem(bytes, position, end);
                    var isSelected = _filter(ref item, options);
                    var next = item.GetEnd();
                    if (isSelected) {
                        places.Add((position, next - position));
                    }
                    position = next;
                }

                var formatter = options.Resolver.GetFormatterWithVerify<T>();
                var items = new T[places.Count];
                void Read(int from, int to) {
                    for (int i = from; i < to; i++) {
                        var itemReader = new MessagePackReader(new ReadOnlyMemory<byte>(bytes, places[i].Start, places[i].Length));
                        items[i] = formatter.Deserialize(ref itemReader, options);
                        _afterRead?.Invoke(items[i]);
                    }
                }
                if (_numThreads <= 1 || items.Length <= ItemsAtOnce) {
                    Read(0, items.Length);
                }
                else {
                    Parallel.ForEach(
                        System.Collections.Concurrent.Partitioner.Create(0, items.Length, ItemsAtOnce),
                        new ParallelOptions { MaxDegreeOfParallelism = _numThreads },
                        range => Read(range.Item1, range.Item2));
                }
                return new Chunk<T>(new List<T>(items), count);
            }

            public void Serialize(ref MessagePackWriter writer, Chunk<T>? value, MessagePackSerializerOptions options) {
                throw new NotSupportedException();
            }
        }

        private readonly struct RawPayload {
            public RawPayload(GrowableBuffer buffer) {
                Buffer = buffer;
            }

            public GrowableBuffer Buffer { get; }
        }

        private sealed class RawPayloadFormatter : IMessagePackFormatter<RawPayload> {
            public RawPayload Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options) {
                throw new NotSupportedException();
            }

            public void Serialize(ref MessagePackWriter writer, RawPayload value, MessagePackSerializerOptions options) {
                // LZ4 needs the chunk in one piece. Given it in pieces, it would make that piece itself, as one more copy.
                var length = value.Buffer.Length;
                value.Buffer.CopyTo(writer.GetSpan(length));
                writer.Advance(length);
            }
        }
#pragma warning restore MsgPack009, MsgPack010

        /// <summary>
        /// Holds one chunk's uncompressed payload, with 5 bytes reserved at the start for the array header.
        /// </summary>
        /// <remarks>
        /// The payload is a row of segments. A single array would have to double, with a copy, up to the 2 GB of a chunk
        /// that is a little over <see cref="OffsetCutoff"/>, and every array it left behind would stay in memory until
        /// the garbage collector looks at the large object heap. The segments are kept and filled again after
        /// <see cref="Reset"/>.
        /// </remarks>
        internal sealed class GrowableBuffer : IBufferWriter<byte> {
            private const int FirstSegmentSize = 1 << 16;
            private const int LargestSegmentSize = 1 << 24;

            private readonly List<byte[]> _segments = new List<byte[]> { new byte[FirstSegmentSize] };
            private readonly List<int> _lengths = new List<int> { 0 };
            private int _current;

            public int Length { get; private set; }

            public void Reset() {
                for (int i = 0; i <= _current; i++) {
                    _lengths[i] = 0;
                }
                _current = 0;
                Length = 0;
                Advance(ArrayHeaderSize);
            }

            public void CopyTo(Span<byte> destination) {
                for (int i = 0; i <= _current; i++) {
                    new ReadOnlySpan<byte>(_segments[i], 0, _lengths[i]).CopyTo(destination);
                    destination = destination.Slice(_lengths[i]);
                }
            }

            public void WriteArrayHeaderAtStart(int count) {
                var header = new ArrayBufferWriterLite(ArrayHeaderSize);
                var writer = new MessagePackWriter(header);
                writer.WriteArrayHeader(count);
                writer.Flush();
                Array.Clear(_segments[0], 0, ArrayHeaderSize);
                Buffer.BlockCopy(header.Array, 0, _segments[0], 0, header.Length);
            }

            public void Advance(int count) {
                _lengths[_current] += count;
                Length = checked(Length + count);
            }

            public Memory<byte> GetMemory(int sizeHint = 0) {
                Ensure(sizeHint);
                return _segments[_current].AsMemory(_lengths[_current]);
            }

            public Span<byte> GetSpan(int sizeHint = 0) {
                Ensure(sizeHint);
                return _segments[_current].AsSpan(_lengths[_current]);
            }

            /// <summary>Goes on to the next segment when the current one has no room for <paramref name="sizeHint"/> bytes.</summary>
            private void Ensure(int sizeHint) {
                if (sizeHint < 1) {
                    sizeHint = 1;
                }
                if (_segments[_current].Length - _lengths[_current] >= sizeHint) {
                    return;
                }
                _current++;
                if (_current == _segments.Count || _segments[_current].Length < sizeHint) {
                    var size = Math.Min(_segments[_current - 1].Length * 2L, LargestSegmentSize);
                    _segments.Insert(_current, new byte[Math.Max(size, sizeHint)]);
                    _lengths.Insert(_current, 0);
                }
            }
        }

        private sealed class ArrayBufferWriterLite : IBufferWriter<byte> {
            public ArrayBufferWriterLite(int capacity) {
                Array = new byte[capacity];
            }

            public byte[] Array { get; private set; }
            public int Length { get; private set; }

            public void Advance(int count) => Length += count;

            public Memory<byte> GetMemory(int sizeHint = 0) {
                Ensure(sizeHint);
                return new Memory<byte>(Array, Length, Array.Length - Length);
            }

            public Span<byte> GetSpan(int sizeHint = 0) {
                Ensure(sizeHint);
                return new Span<byte>(Array, Length, Array.Length - Length);
            }

            private void Ensure(int sizeHint) {
                if (Array.Length - Length < Math.Max(sizeHint, 1)) {
                    var array = Array;
                    System.Array.Resize(ref array, Math.Max(Array.Length * 2, Length + Math.Max(sizeHint, 1)));
                    Array = array;
                }
            }
        }
    }
}
