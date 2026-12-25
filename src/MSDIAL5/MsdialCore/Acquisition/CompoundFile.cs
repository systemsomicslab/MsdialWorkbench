using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.MsdialCore.Acquisition;

/// <summary>
/// Reads the streams of an OLE compound file ([MS-CFB]), the container of Shimadzu .lcd and SCIEX .wiff files.
/// Read-only and only as much of the format as finding and reading a stream by its path needs.
/// </summary>
internal sealed class CompoundFile : IDisposable
{
    private static readonly byte[] Signature = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };
    private const uint EndOfChain = 0xFFFFFFFE;
    private const uint FreeSector = 0xFFFFFFFF;
    private const uint NoStream = 0xFFFFFFFF;

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly int _sectorSize;
    private readonly int _miniSectorSize;
    private readonly uint _miniStreamCutoff;
    private readonly uint[] _fat;
    private readonly uint[] _miniFat;
    private readonly List<DirectoryEntry> _entries;
    private byte[]? _miniStream;

    private CompoundFile(Stream stream, bool leaveOpen) {
        _stream = stream;
        _leaveOpen = leaveOpen;

        var header = ReadAt(0, 512);
        if (!header.Take(8).SequenceEqual(Signature)) {
            throw new InvalidDataException("Not an OLE compound file.");
        }
        int sectorShift = BitConverter.ToUInt16(header, 0x1E);
        int miniSectorShift = BitConverter.ToUInt16(header, 0x20);
        if (sectorShift < 7 || sectorShift > 16 || miniSectorShift < 4 || miniSectorShift > sectorShift) {
            throw new InvalidDataException("Unexpected sector size in compound file header.");
        }
        _sectorSize = 1 << sectorShift;
        _miniSectorSize = 1 << miniSectorShift;
        var fatSectorCount = BitConverter.ToUInt32(header, 0x2C);
        var firstDirectorySector = BitConverter.ToUInt32(header, 0x30);
        _miniStreamCutoff = BitConverter.ToUInt32(header, 0x38);
        var firstMiniFatSector = BitConverter.ToUInt32(header, 0x3C);
        var firstDifatSector = BitConverter.ToUInt32(header, 0x44);

        _fat = ReadFat(header, fatSectorCount, firstDifatSector);
        _entries = ReadDirectory(firstDirectorySector);
        _miniFat = firstMiniFatSector >= EndOfChain ? Array.Empty<uint>() : ToUInt32Array(ReadChain(firstMiniFatSector));
    }

    public static CompoundFile Open(string path) {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try {
            return new CompoundFile(stream, leaveOpen: false);
        }
        catch {
            stream.Dispose();
            throw;
        }
    }

    public static CompoundFile Open(Stream stream, bool leaveOpen = true) {
        return new CompoundFile(stream, leaveOpen);
    }

    public static bool HasSignature(string path) {
        try {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[8];
            return stream.Read(buffer, 0, 8) == 8 && buffer.SequenceEqual(Signature);
        }
        catch (IOException) {
            return false;
        }
        catch (UnauthorizedAccessException) {
            return false;
        }
    }

    /// <summary>Paths of every stream, storages separated by '/'.</summary>
    public IEnumerable<string> StreamPaths() {
        if (_entries.Count == 0) {
            yield break;
        }
        foreach (var path in Walk(_entries[0].Child, string.Empty)) {
            yield return path;
        }
    }

    private IEnumerable<string> Walk(uint id, string prefix) {
        foreach (var entry in Siblings(id)) {
            var path = prefix.Length == 0 ? entry.Name : prefix + "/" + entry.Name;
            if (entry.Type == EntryType.Stream) {
                yield return path;
            }
            else if (entry.Type == EntryType.Storage) {
                foreach (var child in Walk(entry.Child, path)) {
                    yield return child;
                }
            }
        }
    }

    /// <summary>Reads a stream by its path, for example "SampleSubtree/Sample1/Log". Names compare without case.</summary>
    public bool TryReadStream(string path, out byte[] data) {
        data = Array.Empty<byte>();
        if (_entries.Count == 0) {
            return false;
        }
        var current = _entries[0];
        foreach (var name in path.Split('/')) {
            var next = Siblings(current.Child).FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
            if (next is null) {
                return false;
            }
            current = next;
        }
        if (current.Type != EntryType.Stream) {
            return false;
        }
        data = ReadStream(current);
        return true;
    }

    private byte[] ReadStream(DirectoryEntry entry) {
        if (entry.Size == 0) {
            return Array.Empty<byte>();
        }
        if (entry.Size < _miniStreamCutoff) {
            _miniStream ??= ReadChain(_entries[0].StartSector, (long)_entries[0].Size);
            return ReadMiniChain(entry.StartSector, (long)entry.Size);
        }
        return ReadChain(entry.StartSector, (long)entry.Size);
    }

    private IEnumerable<DirectoryEntry> Siblings(uint id) {
        // The children of a storage form a tree through their left and right siblings.
        var pending = new Stack<uint>();
        var seen = new HashSet<uint>();
        pending.Push(id);
        while (pending.Count > 0) {
            var current = pending.Pop();
            if (current == NoStream || current >= _entries.Count || !seen.Add(current)) {
                continue;
            }
            var entry = _entries[(int)current];
            yield return entry;
            pending.Push(entry.Right);
            pending.Push(entry.Left);
        }
    }

    private uint[] ReadFat(byte[] header, uint fatSectorCount, uint firstDifatSector) {
        var fatSectors = new List<uint>();
        for (int i = 0; i < 109 && fatSectors.Count < fatSectorCount; i++) {
            var sector = BitConverter.ToUInt32(header, 0x4C + i * 4);
            if (sector < EndOfChain) {
                fatSectors.Add(sector);
            }
        }
        var difat = firstDifatSector;
        var entriesPerSector = _sectorSize / 4;
        var guard = 0;
        while (difat < EndOfChain && fatSectors.Count < fatSectorCount && guard++ < 1_000_000) {
            var block = ReadSector(difat);
            for (int i = 0; i < entriesPerSector - 1 && fatSectors.Count < fatSectorCount; i++) {
                var sector = BitConverter.ToUInt32(block, i * 4);
                if (sector < EndOfChain) {
                    fatSectors.Add(sector);
                }
            }
            difat = BitConverter.ToUInt32(block, (entriesPerSector - 1) * 4);
        }
        var fat = new uint[fatSectors.Count * entriesPerSector];
        for (int i = 0; i < fatSectors.Count; i++) {
            var block = ReadSector(fatSectors[i]);
            Buffer.BlockCopy(block, 0, fat, i * _sectorSize, _sectorSize);
        }
        return fat;
    }

    private List<DirectoryEntry> ReadDirectory(uint firstSector) {
        var data = ReadChain(firstSector);
        var entries = new List<DirectoryEntry>(data.Length / 128);
        for (int offset = 0; offset + 128 <= data.Length; offset += 128) {
            int nameLength = BitConverter.ToUInt16(data, offset + 0x40);
            var name = nameLength >= 2 ? Encoding.Unicode.GetString(data, offset, Math.Min(nameLength, 64) - 2) : string.Empty;
            entries.Add(new DirectoryEntry(
                name,
                (EntryType)data[offset + 0x42],
                BitConverter.ToUInt32(data, offset + 0x44),
                BitConverter.ToUInt32(data, offset + 0x48),
                BitConverter.ToUInt32(data, offset + 0x4C),
                BitConverter.ToUInt32(data, offset + 0x74),
                _sectorSize == 512 ? BitConverter.ToUInt32(data, offset + 0x78) : BitConverter.ToUInt64(data, offset + 0x78)));
        }
        return entries;
    }

    private byte[] ReadChain(uint start, long size = -1) {
        using var output = new MemoryStream();
        var sector = start;
        var guard = 0;
        while (sector < EndOfChain && sector < _fat.Length && guard++ <= _fat.Length) {
            var block = ReadSector(sector);
            output.Write(block, 0, block.Length);
            if (size >= 0 && output.Length >= size) {
                break;
            }
            sector = _fat[sector];
        }
        var result = output.ToArray();
        if (size >= 0 && result.Length > size) {
            Array.Resize(ref result, (int)size);
        }
        return result;
    }

    private byte[] ReadMiniChain(uint start, long size) {
        var miniStream = _miniStream ?? Array.Empty<byte>();
        var result = new byte[size];
        long written = 0;
        var sector = start;
        var guard = 0;
        while (sector < EndOfChain && sector < _miniFat.Length && written < size && guard++ <= _miniFat.Length) {
            long offset = (long)sector * _miniSectorSize;
            if (offset >= miniStream.Length) {
                break;
            }
            var count = (int)Math.Min(Math.Min(_miniSectorSize, size - written), miniStream.Length - offset);
            Buffer.BlockCopy(miniStream, (int)offset, result, (int)written, count);
            written += count;
            sector = _miniFat[sector];
        }
        if (written < size) {
            Array.Resize(ref result, (int)written);
        }
        return result;
    }

    private byte[] ReadSector(uint sector) {
        return ReadAt((sector + 1L) * _sectorSize, _sectorSize);
    }

    private byte[] ReadAt(long offset, int count) {
        var buffer = new byte[count];
        _stream.Seek(offset, SeekOrigin.Begin);
        int read = 0;
        while (read < count) {
            var n = _stream.Read(buffer, read, count - read);
            if (n <= 0) {
                break;
            }
            read += n;
        }
        return buffer;
    }

    private static uint[] ToUInt32Array(byte[] data) {
        var result = new uint[data.Length / 4];
        Buffer.BlockCopy(data, 0, result, 0, result.Length * 4);
        return result;
    }

    public void Dispose() {
        if (!_leaveOpen) {
            _stream.Dispose();
        }
    }

    private enum EntryType : byte
    {
        Unknown = 0,
        Storage = 1,
        Stream = 2,
        Root = 5,
    }

    private sealed class DirectoryEntry
    {
        public DirectoryEntry(string name, EntryType type, uint left, uint right, uint child, uint startSector, ulong size) {
            Name = name;
            Type = type;
            Left = left;
            Right = right;
            Child = child;
            StartSector = startSector;
            Size = size;
        }

        public string Name { get; }
        public EntryType Type { get; }
        public uint Left { get; }
        public uint Right { get; }
        public uint Child { get; }
        public uint StartSector { get; }
        public ulong Size { get; }
    }
}
