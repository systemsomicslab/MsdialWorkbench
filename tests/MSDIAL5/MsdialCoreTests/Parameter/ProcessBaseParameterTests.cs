using CompMs.Common.Enum;
using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CompMs.MsdialCore.Parameter.Tests
{
    /// <summary>
    /// ThreadsPerFile takes the next MessagePack key, 2, after NumThreads. A project saved before it existed holds a
    /// two-member array and loads with ThreadsPerFile 0, the automatic budget; one saved with it keeps the value.
    /// </summary>
    [TestClass()]
    public class ProcessBaseParameterTests
    {
        [TestMethod()]
        public void ThreadsPerFileIsTheThirdMemberAndRoundTrips() {
            var saved = new ProcessBaseParameter { ProcessOption = ProcessOption.All, NumThreads = 16, ThreadsPerFile = 6, };

            var bytes = MessagePackSerializer.Serialize(saved);
            var loaded = MessagePackSerializer.Deserialize<ProcessBaseParameter>(bytes);

            Assert.AreEqual(0x93, bytes[0], "three members, keys 0 to 2 with no gap");
            Assert.AreEqual(16, bytes[2]);
            Assert.AreEqual(6, bytes[3]);
            Assert.AreEqual(16, loaded.NumThreads);
            Assert.AreEqual(6, loaded.ThreadsPerFile);
        }

        [TestMethod()]
        public void AProjectSavedWithoutThreadsPerFileLoadsWithTheAutomaticBudget() {
            // [ProcessOption.All, NumThreads 8], as every release before the member wrote it.
            var old = MessagePackSerializer.Serialize(new object[] { (int)ProcessOption.All, 8 });

            var loaded = MessagePackSerializer.Deserialize<ProcessBaseParameter>(old);

            Assert.AreEqual(ProcessOption.All, loaded.ProcessOption);
            Assert.AreEqual(8, loaded.NumThreads);
            Assert.AreEqual(0, loaded.ThreadsPerFile);
        }

        [TestMethod()]
        public void TheDefaultIsAutomatic() {
            Assert.AreEqual(0, new ProcessBaseParameter().ThreadsPerFile);
        }
    }
}
