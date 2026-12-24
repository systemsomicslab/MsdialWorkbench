using Accord.Statistics.Kernels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Parser.Tests
{
    [TestClass()]
    public class DirectoryTreeStreamManagerTests
    {
        [TestMethod()]
        public async Task DirectoryTreeStreamManagerTest() {
            var folder = Path.GetTempPath();

            using (IStreamManager manager = new DirectoryTreeStreamManager(folder)) {
                var s = await manager.Create("ABC");
                var t = manager.Create("XYZ");
                Assert.IsTrue(t.IsCompleted);

                Write(s, "abc");
                s.Close();

                s = await t;
                Write(s, "xyz");
                manager.Release(s);

                using (var subManager = manager.Join("DEF")) {
                    var u = await subManager.Create("GHI");
                    Write(u, "ghi");
                    u.Close();
                }

                var v =  await manager.Create("JKL");
                Write(v, "jkl");
                v.Close();

                manager.Complete();
            }

            Assert.IsTrue(File.Exists(Path.Combine(folder, "ABC")));
            Assert.IsTrue(File.Exists(Path.Combine(folder, "XYZ")));
            Assert.IsTrue(File.Exists(Path.Combine(folder, "DEF", "GHI")));
            Assert.IsTrue(File.Exists(Path.Combine(folder, "JKL")));

            using (IStreamManager manager = new DirectoryTreeStreamManager(folder)) {
                var s = await manager.Get("ABC");
                var t = manager.Get("XYZ");
                Assert.IsTrue(t.IsCompleted);

                var buffer = new byte[3];
                s.Read(buffer, 0, buffer.Length);
                Assert.AreEqual("abc", Encoding.UTF8.GetString(buffer));
                s.Dispose();

                s = await t;
                s.Read(buffer, 0, buffer.Length);
                Assert.AreEqual("xyz", Encoding.UTF8.GetString(buffer));
                s.Close();

                using (var subManager = manager.Join("DEF")) {
                    var u = await subManager.Get("GHI");
                    u.Read(buffer, 0, buffer.Length);
                    Assert.AreEqual("ghi", Encoding.UTF8.GetString(buffer));
                    u.Close();
                }

                var v = await manager.Get("JKL");
                v.Read(buffer, 0, buffer.Length);
                Assert.AreEqual("jkl", Encoding.UTF8.GetString(buffer));
                v.Close();

                manager.Complete();
            }

            File.Delete(Path.Combine(folder, "ABC"));
            File.Delete(Path.Combine(folder, "XYZ"));
            File.Delete(Path.Combine(folder, "DEF", "GHI"));
            File.Delete(Path.Combine(folder, "JKL"));
        }

        [TestMethod()]
        public async Task FailedTest() {
            var folder = Path.GetTempPath();
            using (var stream = File.Open(Path.Combine(folder, "ABC"), FileMode.Create)) {
                Write(stream, "abc");
            }
            using (var stream = File.Open(Path.Combine(folder, "XYZ"), FileMode.Create)) {
                Write(stream, "xyz");
            }
            Assert.IsTrue(File.Exists(Path.Combine(folder, "ABC")));
            Assert.IsTrue(File.Exists(Path.Combine(folder, "XYZ")));
            
            try {
                using (IStreamManager manager = new DirectoryTreeStreamManager(folder)) {
                    var s = await manager.Create("ABC");
                    var t = manager.Create("XYZ");

                    Write(s, "Failed");
                    manager.Release(s);

                    s = await t;
                    Write(s, "Failed");

                    throw new Exception();

#pragma warning disable CS0162 // Unreachable code detected
                    manager.Complete();
#pragma warning restore CS0162 // Unreachable code detected
                }
            }
            catch {

            }

            Assert.IsTrue(File.Exists(Path.Combine(folder, "ABC")));
            using (var stream = File.Open(Path.Combine(folder, "ABC"), FileMode.Open)) {
                var buffer = new byte[1024];
                stream.Read(buffer, 0, buffer.Length);
                StringAssert.StartsWith( Encoding.UTF8.GetString(buffer), "abc");
            }
            Assert.IsTrue(File.Exists(Path.Combine(folder, "XYZ")));
            using (var stream = File.Open(Path.Combine(folder, "XYZ"), FileMode.Open)) {
                var buffer = new byte[1024];
                stream.Read(buffer, 0, buffer.Length);
                StringAssert.StartsWith( Encoding.UTF8.GetString(buffer), "xyz");
            }
        }

        [TestMethod()]
        public async Task GetMissingKeyThrowsFileNotFoundWithFileName() {
            var root = Path.Combine(Path.GetTempPath(), $"msdial-dtsm-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try {
                using (IStreamManager manager = new DirectoryTreeStreamManager(root)) {
                    var ex = await Assert.ThrowsExceptionAsync<FileNotFoundException>(async () => await manager.Get("x"));
                    Assert.AreEqual(Path.Combine(root, "x"), ex.FileName);
                }
            }
            finally {
                Directory.Delete(root, recursive: true);
            }
        }

        [TestMethod()]
        public async Task BesideTargetWritesTheSameBytesBesideTheTargetAndRenamesThemIntoPlace() {
            var root = NewFolder();
            try {
                var target = Path.Combine(root, "sub", "ABC");
                using (IStreamManager manager = new DirectoryTreeStreamManager(root, TemporaryFilePlacement.BesideTarget)) {
                    var s = await manager.Create(Path.Combine("sub", "ABC"));
                    var tmpFile = ((FileStream)s).Name;
                    // In the target's folder (created for it), hidden, and the only file there until Complete.
                    Assert.AreEqual(Path.Combine(root, "sub"), Path.GetDirectoryName(tmpFile));
                    StringAssert.StartsWith(Path.GetFileName(tmpFile), ".msdial-");
                    CollectionAssert.AreEqual(new[] { tmpFile }, Directory.GetFiles(Path.Combine(root, "sub")));
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
                        Assert.IsTrue((File.GetAttributes(tmpFile) & FileAttributes.Hidden) != 0);
                    }
                    Write(s, "abc");
                    s.Close();

                    // Readable under its key before Complete, as with the default placement.
                    using (var r = await manager.Get(Path.Combine("sub", "ABC"))) {
                        Assert.AreEqual("abc", Read(r));
                    }

                    // A rename keeps the file's creation time; a copy across volumes would not (Windows keeps creation times).
                    var created = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
                    var windows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
                    if (windows) {
                        File.SetCreationTimeUtc(tmpFile, created);
                    }
                    manager.Complete();

                    Assert.IsFalse(File.Exists(tmpFile));
                    if (windows) {
                        Assert.AreEqual(created, File.GetCreationTimeUtc(target));
                    }
                }

                CollectionAssert.AreEqual(new[] { target }, Directory.GetFiles(root, "*", SearchOption.AllDirectories));
                Assert.AreEqual("abc", File.ReadAllText(target));
                Assert.AreEqual((FileAttributes)0, File.GetAttributes(target) & FileAttributes.Hidden);
            }
            finally {
                Directory.Delete(root, recursive: true);
            }
        }

        [TestMethod()]
        public async Task BesideTargetGivesTheSameFilesAsTheDefaultPlacement() {
            var root = NewFolder();
            try {
                foreach (var (folder, placement) in new[] { ("default", TemporaryFilePlacement.SystemTemporaryFolder), ("beside", TemporaryFilePlacement.BesideTarget) }) {
                    using (IStreamManager manager = new DirectoryTreeStreamManager(Path.Combine(root, folder), placement)) {
                        var s = await manager.Create("ABC");
                        s.Write(Bytes, 0, Bytes.Length);
                        s.Close();
                        using (var subManager = manager.Join("DEF")) {
                            var u = await subManager.Create("GHI");
                            Write(u, "ghi");
                            u.Close();
                        }
                        manager.Complete();
                    }
                }
                CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(root, "default", "ABC")), File.ReadAllBytes(Path.Combine(root, "beside", "ABC")));
                CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(root, "default", "DEF", "GHI")), File.ReadAllBytes(Path.Combine(root, "beside", "DEF", "GHI")));
                CollectionAssert.AreEquivalent(
                    new[] { Path.Combine(root, "beside", "ABC"), Path.Combine(root, "beside", "DEF", "GHI") },
                    Directory.GetFiles(Path.Combine(root, "beside"), "*", SearchOption.AllDirectories));
            }
            finally {
                Directory.Delete(root, recursive: true);
            }
        }

        [TestMethod()]
        public async Task BesideTargetJoinedManagersShareThePlacementAndTheirDisposeDeletesNothing() {
            var root = NewFolder();
            try {
                using (IStreamManager manager = new DirectoryTreeStreamManager(root, TemporaryFilePlacement.BesideTarget)) {
                    string tmpFile;
                    using (var subManager = manager.Join("DEF")) {
                        var u = await subManager.Create("GHI");
                        tmpFile = ((FileStream)u).Name;
                        Assert.AreEqual(Path.Combine(root, "DEF"), Path.GetDirectoryName(tmpFile));
                        Write(u, "ghi");
                        u.Close();
                    }
                    // The joined manager was disposed before the root completed: the file is still there to be moved.
                    Assert.IsTrue(File.Exists(tmpFile));
                    manager.Complete();
                }
                CollectionAssert.AreEqual(new[] { Path.Combine(root, "DEF", "GHI") }, Directory.GetFiles(root, "*", SearchOption.AllDirectories));
            }
            finally {
                Directory.Delete(root, recursive: true);
            }
        }

        [TestMethod()]
        public async Task BesideTargetDeletesWhatWasNotMovedWhenASaveFailsAndLeavesTheTargetsAsTheyWere() {
            var root = NewFolder();
            try {
                File.WriteAllText(Path.Combine(root, "ABC"), "abc");
                try {
                    using (IStreamManager manager = new DirectoryTreeStreamManager(root, TemporaryFilePlacement.BesideTarget)) {
                        var s = await manager.Create("ABC");
                        Write(s, "Failed");
                        manager.Release(s);
                        var t = await manager.Create("XYZ");
                        Write(t, "Failed");
                        t.Close();
                        throw new InvalidOperationException("Simulated failure before Complete.");
                    }
                }
                catch (InvalidOperationException) {
                }

                CollectionAssert.AreEqual(new[] { Path.Combine(root, "ABC") }, Directory.GetFiles(root, "*", SearchOption.AllDirectories));
                Assert.AreEqual("abc", File.ReadAllText(Path.Combine(root, "ABC")));
            }
            finally {
                Directory.Delete(root, recursive: true);
            }
        }

        [TestMethod()]
        public async Task BesideTargetAKeyCreatedTwiceThrowsBeforeWritingAFile() {
            var root = NewFolder();
            try {
                using (IStreamManager manager = new DirectoryTreeStreamManager(root, TemporaryFilePlacement.BesideTarget)) {
                    var s = await manager.Create("ABC");
                    s.Close();
                    await Assert.ThrowsExceptionAsync<ArgumentException>(() => manager.Create("ABC"));
                    Assert.AreEqual(1, Directory.GetFiles(root).Length);
                }
                Assert.AreEqual(0, Directory.GetFiles(root).Length);
            }
            finally {
                Directory.Delete(root, recursive: true);
            }
        }

        [DataTestMethod()]
        [DataRow(TemporaryFilePlacement.SystemTemporaryFolder)]
        [DataRow(TemporaryFilePlacement.BesideTarget)]
        public async Task AReplacedTargetLeavesOnlyTheNewFile(TemporaryFilePlacement placement) {
            var root = NewFolder();
            try {
                var target = Path.Combine(root, "ABC");
                File.WriteAllText(target, "old");
                using (IStreamManager manager = new DirectoryTreeStreamManager(root, placement)) {
                    var s = await manager.Create("ABC");
                    Write(s, "new");
                    s.Close();
                    manager.Complete();
                }
                CollectionAssert.AreEqual(new[] { target }, Directory.GetFiles(root, "*", SearchOption.AllDirectories));
                Assert.AreEqual("new", File.ReadAllText(target));
                Assert.AreEqual((FileAttributes)0, File.GetAttributes(target) & FileAttributes.Hidden);
            }
            finally {
                Directory.Delete(root, recursive: true);
            }
        }

        [DataTestMethod()]
        [DataRow(TemporaryFilePlacement.SystemTemporaryFolder)]
        [DataRow(TemporaryFilePlacement.BesideTarget)]
        public async Task AFailedMoveLeavesTheExistingTargetAsItWas(TemporaryFilePlacement placement) {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
                Assert.Inconclusive("The move is made to fail with a sharing violation, which only Windows has.");
            }
            var root = NewFolder();
            string tmpFile = null;
            try {
                var target = Path.Combine(root, "ABC");
                File.WriteAllText(target, "old");
                using (IStreamManager manager = new DirectoryTreeStreamManager(root, placement)) {
                    using (var s = await manager.Create("ABC")) {
                        tmpFile = ((FileStream)s).Name;
                        Write(s, "new");
                        s.Flush();

                        // The stream is still open, without sharing: the temporary file cannot be moved.
                        Assert.ThrowsException<IOException>(() => manager.Complete());

                        Assert.IsTrue(File.Exists(target), "The existing target was lost.");
                    }
                }
                CollectionAssert.AreEqual(new[] { target }, Directory.GetFiles(root, "*", SearchOption.AllDirectories));
                Assert.AreEqual("old", File.ReadAllText(target));
            }
            finally {
                Directory.Delete(root, recursive: true);
                if (File.Exists(tmpFile)) {
                    // The default placement leaves the temporary file of a failed save, as it always did.
                    File.Delete(tmpFile);
                }
            }
        }

        [DataTestMethod()]
        [DataRow(TemporaryFilePlacement.SystemTemporaryFolder)]
        [DataRow(TemporaryFilePlacement.BesideTarget)]
        public async Task AReadOnlyTargetIsRefusedAndLeftAsItWas(TemporaryFilePlacement placement) {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
                Assert.Inconclusive("Only Windows refuses to delete a read-only file.");
            }
            var root = NewFolder();
            var target = Path.Combine(root, "ABC");
            string tmpFile = null;
            try {
                File.WriteAllText(target, "old");
                File.SetAttributes(target, FileAttributes.ReadOnly);
                using (IStreamManager manager = new DirectoryTreeStreamManager(root, placement)) {
                    var s = await manager.Create("ABC");
                    tmpFile = ((FileStream)s).Name;
                    Write(s, "new");
                    s.Close();
                    Assert.ThrowsException<UnauthorizedAccessException>(() => manager.Complete());
                }
                CollectionAssert.AreEqual(new[] { target }, Directory.GetFiles(root, "*", SearchOption.AllDirectories));
                Assert.AreEqual("old", File.ReadAllText(target));
            }
            finally {
                File.SetAttributes(target, FileAttributes.Normal);
                Directory.Delete(root, recursive: true);
                if (File.Exists(tmpFile)) {
                    File.Delete(tmpFile);
                }
            }
        }

        [TestMethod()]
        public async Task TheDefaultPlacementIsStillTheSystemTemporaryFolder() {
            var root = NewFolder();
            try {
                using (IStreamManager manager = new DirectoryTreeStreamManager(root)) {
                    Assert.AreEqual(TemporaryFilePlacement.SystemTemporaryFolder, ((DirectoryTreeStreamManager)manager).Placement);
                    var s = await manager.Create("ABC");
                    var tmpFile = ((FileStream)s).Name;
                    Assert.AreEqual(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(Path.GetFullPath(tmpFile)));
                    Assert.AreEqual(0, Directory.GetFiles(root).Length);
                    Write(s, "abc");
                    s.Close();
                    manager.Complete();
                }
                Assert.AreEqual("abc", File.ReadAllText(Path.Combine(root, "ABC")));
            }
            finally {
                Directory.Delete(root, recursive: true);
            }
        }

        private static readonly byte[] Bytes = CreateBytes();

        private static byte[] CreateBytes() {
            var bytes = new byte[300000];
            new Random(7).NextBytes(bytes);
            return bytes;
        }

        private static string NewFolder() {
            var root = Path.Combine(Path.GetTempPath(), $"msdial-dtsm-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            return root;
        }

        private static string Read(Stream s) {
            using (var reader = new StreamReader(s, Encoding.UTF8)) {
                return reader.ReadToEnd();
            }
        }

        private void Write(Stream s, string c) {
            var b = Encoding.UTF8.GetBytes(c);
            s.Write(b, 0, b.Length);
        }
    }
}