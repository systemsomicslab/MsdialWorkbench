using MessagePack;
using System;

namespace CompMs.Common.MessagePack;

/// <summary>
/// An object in the bytes it was saved as: an array with one member for each key. Its members can be looked at, and its end
/// found, without making the object.
/// </summary>
/// <remarks>
/// <see cref="MessagePackReader.Skip"/> does the same for one value, but it takes several times longer on .NET Framework for
/// an object of a hundred small values such as a library record.
/// </remarks>
internal struct SerializedItem
{
    private readonly byte[] _bytes;
    private readonly int _end;
    private int _position;
    private int _key;

    /// <param name="bytes">The bytes that hold the object.</param>
    /// <param name="start">The place of its first byte.</param>
    /// <param name="end">The end of the saved data in <paramref name="bytes"/>.</param>
    public SerializedItem(byte[] bytes, int start, int end) {
        _bytes = bytes;
        _end = end;
        _key = 0;
        if (start >= end) {
            throw new MessagePackSerializationException("The data ends before the object.");
        }
        var code = bytes[start];
        if (code == MessagePackCode.Nil) {
            Count = 0;
            _position = start + 1;
        }
        else if (code >= MessagePackCode.MinFixArray && code <= MessagePackCode.MaxFixArray) {
            Count = code & 0x0f;
            _position = start + 1;
        }
        else if (code == MessagePackCode.Array16) {
            Count = ReadUInt16(bytes, start + 1);
            _position = start + 3;
        }
        else if (code == MessagePackCode.Array32) {
            Count = ReadLength(bytes, start + 1);
            _position = start + 5;
        }
        else {
            throw new MessagePackSerializationException($"An array of members was expected, but the object starts with the code {code}.");
        }
    }

    /// <summary>The number of members; 0 for null.</summary>
    public int Count { get; }

    /// <summary>A reader that stands at the member with this key. Ask for the members in the order of their keys.</summary>
    public MessagePackReader GetMember(int key) {
        if (key < _key || key >= Count) {
            throw new ArgumentOutOfRangeException(nameof(key));
        }
        MoveTo(key);
        return new MessagePackReader(new ReadOnlyMemory<byte>(_bytes, _position, _end - _position));
    }

    /// <summary>The place after the object. No member can be asked for afterwards.</summary>
    public int GetEnd() {
        MoveTo(Count);
        return _position;
    }

    private void MoveTo(int key) {
        _position = Skip(_bytes, _position, key - _key, _end);
        _key = key;
    }

    /// <summary>The place after the next <paramref name="count"/> values.</summary>
    internal static int Skip(byte[] bytes, int position, int count, int end) {
        // An array or a map adds its entries to the values that are left.
        var left = (long)count;
        while (left > 0) {
            if (position >= end) {
                break;
            }
            left--;
            var code = bytes[position++];
            if (code <= MessagePackCode.MaxFixInt || code >= MessagePackCode.MinNegativeFixInt) {
                continue;
            }
            if (code <= MessagePackCode.MaxFixMap) {
                left += 2 * (code & 0x0f);
            }
            else if (code <= MessagePackCode.MaxFixArray) {
                left += code & 0x0f;
            }
            else if (code <= MessagePackCode.MaxFixStr) {
                position += code & 0x1f;
            }
            else {
                switch (code) {
                    case MessagePackCode.Nil:
                    case MessagePackCode.False:
                    case MessagePackCode.True:
                        break;
                    case MessagePackCode.UInt8:
                    case MessagePackCode.Int8:
                        position += 1;
                        break;
                    case MessagePackCode.UInt16:
                    case MessagePackCode.Int16:
                    case MessagePackCode.FixExt1:
                        position += 2;
                        break;
                    case MessagePackCode.FixExt2:
                        position += 3;
                        break;
                    case MessagePackCode.UInt32:
                    case MessagePackCode.Int32:
                    case MessagePackCode.Float32:
                        position += 4;
                        break;
                    case MessagePackCode.FixExt4:
                        position += 5;
                        break;
                    case MessagePackCode.UInt64:
                    case MessagePackCode.Int64:
                    case MessagePackCode.Float64:
                        position += 8;
                        break;
                    case MessagePackCode.FixExt8:
                        position += 9;
                        break;
                    case MessagePackCode.FixExt16:
                        position += 17;
                        break;
                    case MessagePackCode.Str8:
                    case MessagePackCode.Bin8:
                        position += 1 + bytes[position];
                        break;
                    case MessagePackCode.Str16:
                    case MessagePackCode.Bin16:
                        position += 2 + ReadUInt16(bytes, position);
                        break;
                    case MessagePackCode.Str32:
                    case MessagePackCode.Bin32:
                        position = checked(position + 4 + ReadLength(bytes, position));
                        break;
                    case MessagePackCode.Ext8:
                        position += 2 + bytes[position];
                        break;
                    case MessagePackCode.Ext16:
                        position += 3 + ReadUInt16(bytes, position);
                        break;
                    case MessagePackCode.Ext32:
                        position = checked(position + 5 + ReadLength(bytes, position));
                        break;
                    case MessagePackCode.Array16:
                        left += ReadUInt16(bytes, position);
                        position += 2;
                        break;
                    case MessagePackCode.Array32:
                        left += ReadLength(bytes, position);
                        position += 4;
                        break;
                    case MessagePackCode.Map16:
                        left += 2 * ReadUInt16(bytes, position);
                        position += 2;
                        break;
                    case MessagePackCode.Map32:
                        left += 2L * ReadLength(bytes, position);
                        position += 4;
                        break;
                    default:
                        throw new MessagePackSerializationException($"The code {code} is not used in MessagePack data.");
                }
            }
        }
        if (left > 0 || position > end) {
            throw new MessagePackSerializationException("The data ends within an object.");
        }
        return position;
    }

    private static int ReadUInt16(byte[] bytes, int position) => (bytes[position] << 8) | bytes[position + 1];

    // Lengths are unsigned; one above int.MaxValue cannot be in an array of bytes.
    private static int ReadLength(byte[] bytes, int position) {
        return checked((int)(((uint)bytes[position] << 24) | ((uint)bytes[position + 1] << 16) | ((uint)bytes[position + 2] << 8) | bytes[position + 3]));
    }
}
