using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CompMs.Common.MessagePack;

/// <summary>
/// What the binary copy of a database file knows of the text file it was made from: length, time of the last change
/// and SHA-256. They are the last bytes of the copy, behind the data, where a program that does not know them reads
/// the data as before.
/// </summary>
internal sealed class SourceFileRecord
{
    // Another number is needed when the program makes other data from the same text, so that older copies are made again.
    private static readonly byte[] Marker = Encoding.ASCII.GetBytes("MSFDB001");

    private const int Sha256Size = 32;
    private const int Size = sizeof(long) + sizeof(long) + Sha256Size + 8;

    // The local time to two seconds is what a zip archive keeps.
    private static readonly TimeSpan TimeResolution = TimeSpan.FromSeconds(2);

    private readonly long _length;
    private readonly long _lastWriteTicks;
    private readonly byte[] _sha256;

    private SourceFileRecord(long length, long lastWriteTicks, byte[] sha256) {
        _length = length;
        _lastWriteTicks = lastWriteTicks;
        _sha256 = sha256;
    }

    public string Sha256 => BitConverter.ToString(_sha256).Replace("-", string.Empty).ToLowerInvariant();

    /// <summary>The record of a text file as it is now.</summary>
    public static SourceFileRecord Of(string path) {
        var file = new FileInfo(path);
        return new SourceFileRecord(file.Length, file.LastWriteTime.Ticks, Hash(path));
    }

    /// <summary>The record in a binary copy; null when it has none, as the copies of earlier versions.</summary>
    public static SourceFileRecord ReadFrom(string copyPath) {
        using var stream = new FileStream(copyPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length < Size) {
            return null;
        }
        stream.Seek(-Size, SeekOrigin.End);
        using var reader = new BinaryReader(stream);
        var record = new SourceFileRecord(reader.ReadInt64(), reader.ReadInt64(), reader.ReadBytes(Sha256Size));
        return reader.ReadBytes(Marker.Length).SequenceEqual(Marker) ? record : null;
    }

    public void WriteTo(Stream stream) {
        var bytes = BitConverter.GetBytes(_length).Concat(BitConverter.GetBytes(_lastWriteTicks)).Concat(_sha256).Concat(Marker).ToArray();
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>
    /// Whether the text file is the one of the record. Its content is read only when the length agrees and the time
    /// does not, as after a copy that did not keep the time.
    /// </summary>
    public bool IsOf(string path) {
        var file = new FileInfo(path);
        return file.Exists && file.Length == _length
            && (Math.Abs(file.LastWriteTime.Ticks - _lastWriteTicks) <= TimeResolution.Ticks || Hash(path).SequenceEqual(_sha256));
    }

    private static byte[] Hash(string path) {
        using var sha256 = SHA256.Create();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return sha256.ComputeHash(stream);
    }
}
