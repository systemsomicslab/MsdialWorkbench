using MessagePack;
using System.IO;

namespace CompMs.Common.MessagePack {
    /// <summary>
    /// One piece of what <see cref="LargeListMessagePack"/> writes for a list: an LZ4 chunk (its 11-byte header and its
    /// compressed body), or the nil byte of a null list.
    /// </summary>
    public sealed class LargeListChunk {
        private readonly byte[] _head;
        private readonly byte[] _body;
        private readonly int _bodyOffset;
        private readonly int _bodyLength;

        internal static readonly LargeListChunk Nil = new LargeListChunk(new[] { MessagePackCode.Nil }, null, 0, 0);

        internal LargeListChunk(byte[] head, byte[]? body, int bodyOffset, int bodyLength) {
            _head = head;
            _body = body;
            _bodyOffset = bodyOffset;
            _bodyLength = bodyLength;
        }

        /// <summary>The chunk's bytes before LZ4, from its header; 0 for nil.</summary>
        internal int UncompressedLength => _body is null ? 0 : (_head[7] << 24) | (_head[8] << 16) | (_head[9] << 8) | _head[10];

        /// <summary>The bytes <see cref="WriteTo"/> writes.</summary>
        public long Length => _head.Length + _bodyLength;

        /// <summary>
        /// Writes the chunk with the calls <see cref="LargeListMessagePack"/> makes: the header, then the body, as two
        /// writes; a null list's nil as one byte.
        /// </summary>
        public void WriteTo(Stream stream) {
            if (_body is null) {
                stream.WriteByte(_head[0]);
                return;
            }
            stream.Write(_head, 0, _head.Length);
            stream.Write(_body, _bodyOffset, _bodyLength);
        }
    }
}
