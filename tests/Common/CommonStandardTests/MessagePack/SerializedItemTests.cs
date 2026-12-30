using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.Common.MessagePack.Tests;

[TestClass]
[DoNotParallelize] // OffsetCutoff is a static the tests set
public class SerializedItemTests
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

    [TestMethod]
    public void SkipEndsWhereTheReaderOfMessagePackEnds() {
        foreach (var (name, bytes) in Values()) {
            var reader = new MessagePackReader(bytes);
            reader.Skip();
            Assert.AreEqual(bytes.Length, reader.Consumed, name);
            var padded = new byte[] { 0xc1 }.Concat(bytes).Concat(new byte[] { 0xc1, 0xc1 }).ToArray();
            Assert.AreEqual(1 + bytes.Length, SerializedItem.Skip(padded, 1, 1, padded.Length), name);
        }
    }

    [TestMethod]
    public void SkipPassesSeveralValues() {
        var values = Values().Select(v => v.Bytes).ToArray();
        var bytes = values.SelectMany(b => b).ToArray();
        Assert.AreEqual(bytes.Length, SerializedItem.Skip(bytes, 0, values.Length, bytes.Length));
        Assert.AreEqual(0, SerializedItem.Skip(bytes, 0, 0, bytes.Length));
        Assert.AreEqual(values[0].Length + values[1].Length, SerializedItem.Skip(bytes, 0, 2, bytes.Length));
    }

    [TestMethod]
    public void DataThatEndsWithinAValueIsAnError() {
        foreach (var (name, bytes) in Values()) {
            // The data continue behind the end with zeros, as they can in a reused buffer.
            var longer = bytes.Concat(new byte[16]).ToArray();
            for (int end = 0; end < Math.Min(bytes.Length, 40); end++) {
                Assert.ThrowsException<MessagePackSerializationException>(() => SerializedItem.Skip(longer, 0, 1, end), name + " " + end);
            }
        }
        Assert.ThrowsException<MessagePackSerializationException>(() => SerializedItem.Skip(new byte[] { 0xc1 }, 0, 1, 1));
    }

    [TestMethod]
    public void MembersAreReadByTheirKeys() {
        var bytes = MessagePackSerializer.Serialize(Record(7));
        var item = new SerializedItem(bytes, 0, bytes.Length);
        Assert.IsTrue(item.Count > 14);
        var mode = item.GetMember(3);
        Assert.AreEqual((int)IonMode.Negative, mode.ReadInt32());
        var name = item.GetMember(5);
        Assert.AreEqual("Record 7", name.ReadString());
        var compoundClass = item.GetMember(14);
        Assert.AreEqual("PE", compoundClass.ReadString());
        Assert.AreEqual(bytes.Length, item.GetEnd());
    }

    [TestMethod]
    public void MembersAreAskedForInTheirOrder() {
        var bytes = MessagePackSerializer.Serialize(Record(7));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => {
            var item = new SerializedItem(bytes, 0, bytes.Length);
            item.GetMember(5);
            item.GetMember(3);
        });
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => {
            var item = new SerializedItem(bytes, 0, bytes.Length);
            item.GetMember(item.Count);
        });
    }

    [TestMethod]
    public void NullHasNoMembers() {
        var item = new SerializedItem(new byte[] { 0xc0, 0x01 }, 0, 2);
        Assert.AreEqual(0, item.Count);
        Assert.AreEqual(1, item.GetEnd());
    }

    [TestMethod]
    public void WhatIsNotAnArrayOfMembersIsAnError() {
        Assert.ThrowsException<MessagePackSerializationException>(() => new SerializedItem(new byte[] { 0x01 }, 0, 1));
        Assert.ThrowsException<MessagePackSerializationException>(() => new SerializedItem(new byte[] { 0x91 }, 1, 1));
    }

    [DataTestMethod]
    [DataRow(1, 1 << 30)] [DataRow(3, 1 << 30)] [DataRow(1, 5000)] [DataRow(3, 5000)]
    public void SelectedItemsAreTheItemsOfTheWholeListInTheirOrder(int numThreads, int offsetCutoff) {
        var records = Enumerable.Range(0, 7000).Select(i => i % 1000 == 999 ? null : Record(i)).ToArray();
        LargeListMessagePack.OffsetCutoff = offsetCutoff;
        var stream = new MemoryStream();
        LargeListMessagePack.Serialize(stream, records);

        stream.Position = 0;
        var expected = LargeListMessagePack.Deserialize<MoleculeMsReference>(stream).Where(r => r is null || r.CompoundClass == "PC").ToArray();
        var asked = 0;
        var read = 0;
        stream.Position = 0;
        var actual = LargeListMessagePack.DeserializeSelected<MoleculeMsReference>(
            stream,
            (ref SerializedItem item, MessagePackSerializerOptions _) => {
                asked++;
                if (item.Count == 0) {
                    return true;
                }
                var compoundClass = item.GetMember(14);
                return compoundClass.ReadString() == "PC";
            },
            _ => System.Threading.Interlocked.Increment(ref read),
            numThreads);

        Assert.AreEqual(records.Length, asked);
        Assert.AreEqual(expected.Length, read);
        Assert.AreEqual(expected.Length, actual.Count);
        for (int i = 0; i < expected.Length; i++) {
            CollectionAssert.AreEqual(MessagePackSerializer.Serialize(expected[i]), MessagePackSerializer.Serialize(actual[i]));
        }
    }

    [TestMethod]
    public void NoSelectedItemsGiveAnEmptyList() {
        var stream = new MemoryStream();
        LargeListMessagePack.Serialize(stream, new[] { Record(0), Record(1) });
        stream.Position = 0;
        Assert.AreEqual(0, LargeListMessagePack.DeserializeSelected<MoleculeMsReference>(stream, (ref SerializedItem _, MessagePackSerializerOptions __) => false, null, 2).Count);
        Assert.AreEqual(0, LargeListMessagePack.DeserializeSelected<MoleculeMsReference>(new MemoryStream(), (ref SerializedItem _, MessagePackSerializerOptions __) => true, null, 2).Count);
    }

    private static MoleculeMsReference Record(int i) => new() {
        ScanID = i, Name = $"Record {i}", PrecursorMz = 500 + i * 0.001, IonMode = i % 3 == 0 ? IonMode.Positive : IonMode.Negative,
        CompoundClass = i % 2 == 0 ? "PC" : "PE", AdductType = AdductIon.GetAdductIon(i % 3 == 0 ? "[M+H]+" : "[M-H]-"),
        Spectrum = Enumerable.Range(0, i % 20).Select(j => new SpectrumPeak(100 + j, 10 * j)).ToList(),
    };

    private static IEnumerable<(string Name, byte[] Bytes)> Values() {
        var random = new Random(1);
        yield return Value("nil", (ref MessagePackWriter w) => w.WriteNil());
        yield return Value("true", (ref MessagePackWriter w) => w.Write(true));
        yield return Value("false", (ref MessagePackWriter w) => w.Write(false));
        foreach (var number in new[] { 0, 1, 127, 128, 255, 256, 65535, 65536, int.MaxValue, uint.MaxValue, 1L << 40, -1, -32, -33, -128, -129, -32768, -32769, int.MinValue, long.MinValue, }) {
            yield return Value($"integer {number}", (ref MessagePackWriter w) => w.Write(number));
        }
        yield return Value("float", (ref MessagePackWriter w) => w.Write(1.5f));
        yield return Value("double", (ref MessagePackWriter w) => w.Write(1.5d));
        foreach (var length in new[] { 0, 1, 31, 32, 255, 256, 65535, 65536, }) {
            var bytes = new byte[length];
            random.NextBytes(bytes);
            yield return Value($"string of {length}", (ref MessagePackWriter w) => w.Write(new string('a', length)));
            yield return Value($"bytes of {length}", (ref MessagePackWriter w) => w.Write(bytes));
            yield return Value($"array of {length}", (ref MessagePackWriter w) => {
                w.WriteArrayHeader(length);
                foreach (var b in bytes) { w.Write(b * 300); }
            });
            yield return Value($"map of {length}", (ref MessagePackWriter w) => {
                w.WriteMapHeader(length);
                foreach (var b in bytes) { w.Write(b); w.Write("v"); }
            });
        }
        foreach (var length in new[] { 1, 2, 3, 4, 8, 16, 255, 256, 65535, 65536, }) {
            yield return Value($"extension of {length}", (ref MessagePackWriter w) => w.WriteExtensionFormat(new ExtensionResult(5, new byte[length])));
        }
        yield return Value("nested", (ref MessagePackWriter w) => {
            w.WriteArrayHeader(3);
            w.WriteArrayHeader(2); w.Write("a"); w.WriteNil();
            w.WriteMapHeader(1); w.Write(1); w.WriteArrayHeader(1); w.Write(2.5);
            w.Write(7);
        });
    }

    private delegate void Write(ref MessagePackWriter writer);

    private static (string, byte[]) Value(string name, Write write) {
        var buffer = new ArrayBufferWriter();
        var writer = new MessagePackWriter(buffer);
        write(ref writer);
        writer.Flush();
        return (name, buffer.ToArray());
    }

    private sealed class ArrayBufferWriter : IBufferWriter<byte>
    {
        private byte[] _bytes = new byte[64];
        private int _length;

        public byte[] ToArray() => _bytes.Take(_length).ToArray();
        public void Advance(int count) => _length += count;
        public Memory<byte> GetMemory(int sizeHint = 0) {
            var needed = _length + Math.Max(sizeHint, 1);
            if (_bytes.Length < needed) {
                Array.Resize(ref _bytes, Math.Max(needed, 2 * _bytes.Length));
            }
            return _bytes.AsMemory(_length);
        }
        public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
    }
}
