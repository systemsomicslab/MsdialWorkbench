using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.MsdialCore.Acquisition.Tests;

/// <summary>
/// Writes a small version 3 OLE compound file, so the readers can be tested without vendor data.
/// Streams shorter than 4096 bytes go to the mini stream, as real writers put them.
/// </summary>
internal sealed class CompoundFileBuilder
{
    private const int SectorSize = 512;
    private const int MiniSectorSize = 64;
    private const int MiniStreamCutoff = 4096;
    private const uint EndOfChain = 0xFFFFFFFE;
    private const uint FreeSector = 0xFFFFFFFF;
    private const uint FatSectorMark = 0xFFFFFFFD;
    private const uint NoStream = 0xFFFFFFFF;

    private readonly Dictionary<string, byte[]> _streams = new Dictionary<string, byte[]>(StringComparer.Ordinal);

    public CompoundFileBuilder Add(string path, byte[] data) {
        _streams[path] = data;
        return this;
    }

    public CompoundFileBuilder Add(string path, string text, Encoding encoding) {
        return Add(path, encoding.GetBytes(text));
    }

    private sealed class Node
    {
        public Node(string name, bool isStream) {
            Name = name;
            IsStream = isStream;
        }

        public string Name { get; }
        public bool IsStream { get; }
        public byte[] Data { get; set; } = Array.Empty<byte>();
        public List<Node> Children { get; } = new List<Node>();
        public int Id { get; set; }
        public uint StartSector { get; set; } = EndOfChain;
    }

    public byte[] Build() {
        var root = new Node("Root Entry", isStream: false);
        foreach (var kv in _streams) {
            var parts = kv.Key.Split('/');
            var current = root;
            for (int i = 0; i < parts.Length; i++) {
                var last = i == parts.Length - 1;
                var next = current.Children.FirstOrDefault(c => c.Name == parts[i]);
                if (next is null) {
                    next = new Node(parts[i], last);
                    current.Children.Add(next);
                }
                if (last) {
                    next.Data = kv.Value;
                }
                current = next;
            }
        }

        var nodes = new List<Node>();
        var queue = new Queue<Node>();
        queue.Enqueue(root);
        while (queue.Count > 0) {
            var node = queue.Dequeue();
            node.Id = nodes.Count;
            nodes.Add(node);
            foreach (var child in node.Children) {
                queue.Enqueue(child);
            }
        }

        // Mini stream: the small streams packed into 64-byte mini sectors.
        var miniFat = new List<uint>();
        var miniStream = new MemoryStream();
        foreach (var node in nodes.Where(n => n.IsStream && n.Data.Length > 0 && n.Data.Length < MiniStreamCutoff)) {
            var count = (node.Data.Length + MiniSectorSize - 1) / MiniSectorSize;
            node.StartSector = (uint)miniFat.Count;
            for (int i = 0; i < count; i++) {
                miniFat.Add(i == count - 1 ? EndOfChain : (uint)(miniFat.Count + 1));
            }
            var padded = new byte[count * MiniSectorSize];
            Buffer.BlockCopy(node.Data, 0, padded, 0, node.Data.Length);
            miniStream.Write(padded, 0, padded.Length);
        }

        var sectors = new List<byte[]>();
        var fat = new List<uint>();
        uint AddChain(byte[] data) {
            if (data.Length == 0) {
                return EndOfChain;
            }
            var start = (uint)sectors.Count;
            var count = (data.Length + SectorSize - 1) / SectorSize;
            for (int i = 0; i < count; i++) {
                var sector = new byte[SectorSize];
                Buffer.BlockCopy(data, i * SectorSize, sector, 0, Math.Min(SectorSize, data.Length - i * SectorSize));
                sectors.Add(sector);
                fat.Add(i == count - 1 ? EndOfChain : (uint)sectors.Count);
            }
            return start;
        }

        root.StartSector = AddChain(miniStream.ToArray());
        root.Data = new byte[miniStream.Length];
        var miniFatBytes = new byte[miniFat.Count * 4];
        Buffer.BlockCopy(miniFat.ToArray(), 0, miniFatBytes, 0, miniFatBytes.Length);
        var firstMiniFat = AddChain(miniFatBytes);
        foreach (var node in nodes.Where(n => n.IsStream && n.Data.Length >= MiniStreamCutoff)) {
            node.StartSector = AddChain(node.Data);
        }

        var directory = new byte[((nodes.Count + 3) / 4) * 4 * 128];
        foreach (var node in nodes) {
            var offset = node.Id * 128;
            var name = Encoding.Unicode.GetBytes(node.Name + "\0");
            Buffer.BlockCopy(name, 0, directory, offset, name.Length);
            BitConverter.GetBytes((ushort)name.Length).CopyTo(directory, offset + 0x40);
            directory[offset + 0x42] = node == root ? (byte)5 : node.IsStream ? (byte)2 : (byte)1;
            directory[offset + 0x43] = 1;
            BitConverter.GetBytes(NoStream).CopyTo(directory, offset + 0x44);
            BitConverter.GetBytes(NoStream).CopyTo(directory, offset + 0x48);
            BitConverter.GetBytes(node.Children.Count > 0 ? (uint)node.Children[0].Id : NoStream).CopyTo(directory, offset + 0x4C);
            BitConverter.GetBytes(node.StartSector).CopyTo(directory, offset + 0x74);
            BitConverter.GetBytes((uint)node.Data.Length).CopyTo(directory, offset + 0x78);
        }
        // Siblings form a tree through left and right; a chain to the right is a valid, if unbalanced, tree.
        foreach (var node in nodes) {
            for (int i = 0; i + 1 < node.Children.Count; i++) {
                BitConverter.GetBytes((uint)node.Children[i + 1].Id).CopyTo(directory, node.Children[i].Id * 128 + 0x48);
            }
        }
        for (int i = nodes.Count; i < directory.Length / 128; i++) {
            BitConverter.GetBytes(NoStream).CopyTo(directory, i * 128 + 0x44);
            BitConverter.GetBytes(NoStream).CopyTo(directory, i * 128 + 0x48);
            BitConverter.GetBytes(NoStream).CopyTo(directory, i * 128 + 0x4C);
        }
        var firstDirectory = AddChain(directory);

        var entriesPerSector = SectorSize / 4;
        var fatSectorCount = 1;
        while (sectors.Count + fatSectorCount > fatSectorCount * entriesPerSector) {
            fatSectorCount++;
        }
        var fatSectorIds = Enumerable.Range(sectors.Count, fatSectorCount).Select(i => (uint)i).ToArray();
        fat.AddRange(fatSectorIds.Select(_ => FatSectorMark));
        while (fat.Count < fatSectorCount * entriesPerSector) {
            fat.Add(FreeSector);
        }
        var fatBytes = new byte[fat.Count * 4];
        Buffer.BlockCopy(fat.ToArray(), 0, fatBytes, 0, fatBytes.Length);
        for (int i = 0; i < fatSectorCount; i++) {
            var sector = new byte[SectorSize];
            Buffer.BlockCopy(fatBytes, i * SectorSize, sector, 0, SectorSize);
            sectors.Add(sector);
        }

        var header = new byte[SectorSize];
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(header, 0);
        BitConverter.GetBytes((ushort)0x3E).CopyTo(header, 0x18);
        BitConverter.GetBytes((ushort)3).CopyTo(header, 0x1A);
        BitConverter.GetBytes((ushort)0xFFFE).CopyTo(header, 0x1C);
        BitConverter.GetBytes((ushort)9).CopyTo(header, 0x1E);
        BitConverter.GetBytes((ushort)6).CopyTo(header, 0x20);
        BitConverter.GetBytes((uint)fatSectorCount).CopyTo(header, 0x2C);
        BitConverter.GetBytes(firstDirectory).CopyTo(header, 0x30);
        BitConverter.GetBytes((uint)MiniStreamCutoff).CopyTo(header, 0x38);
        BitConverter.GetBytes(firstMiniFat).CopyTo(header, 0x3C);
        BitConverter.GetBytes((uint)((miniFatBytes.Length + SectorSize - 1) / SectorSize)).CopyTo(header, 0x40);
        BitConverter.GetBytes(EndOfChain).CopyTo(header, 0x44);
        for (int i = 0; i < 109; i++) {
            BitConverter.GetBytes(i < fatSectorIds.Length ? fatSectorIds[i] : FreeSector).CopyTo(header, 0x4C + i * 4);
        }

        var output = new MemoryStream();
        output.Write(header, 0, header.Length);
        foreach (var sector in sectors) {
            output.Write(sector, 0, sector.Length);
        }
        return output.ToArray();
    }
}
