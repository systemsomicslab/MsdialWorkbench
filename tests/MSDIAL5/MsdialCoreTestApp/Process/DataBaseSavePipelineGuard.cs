using CompMs.Common.MessagePack;
using CompMs.MsdialCore.DataObj;
using System;

namespace CompMs.App.MsdialConsole.Process
{
    /// <summary>
    /// Chooses how the Console's project save writes the libraries (.dbs): serialized ahead on a background thread
    /// (<see cref="DataBaseSaveOptions.Pipelined(long)"/>) when the memory that needs is available, otherwise one after
    /// another as before. The file written is the same either way.
    /// </summary>
    internal static class DataBaseSavePipelineGuard
    {
        /// <summary>Set to 1 to write the libraries one after another, as before.</summary>
        internal const string SerialVariable = "MSDIAL_DBS_SAVE_SERIAL";

        /// <summary>Kept free beyond what the pipeline itself can hold.</summary>
        internal const long MarginBytes = 4L * 1024 * 1024 * 1024;

        internal static DataBaseSaveOptions Choose() {
            return Choose(ReadVariable(), AvailablePhysicalMemory.TryRead());
        }

        /// <param name="serialVariable">The value of <see cref="SerialVariable"/>, or null.</param>
        /// <param name="availableBytes">The physical memory available now, or null when it cannot be read.</param>
        internal static DataBaseSaveOptions Choose(string? serialVariable, long? availableBytes) {
            if (serialVariable?.Trim() == "1") {
                return DataBaseSaveOptions.Serial;
            }
            var queueBytes = DataBaseSaveOptions.DefaultPipelineQueueBytes;
            if (availableBytes is long available && available >= RequiredAvailableBytes(queueBytes)) {
                return DataBaseSaveOptions.Pipelined(queueBytes);
            }
            return DataBaseSaveOptions.Serial;
        }

        /// <summary>
        /// What the pipeline can hold beyond the serial save, plus the margin: the queue of compressed chunks (a chunk
        /// larger than the queue is handed over alone), and the chunk the background thread holds while it waits. A
        /// compressed chunk is at most about its serialized size, a little over
        /// <see cref="LargeListMessagePack.OffsetCutoff"/> (library chunks compress to much less), so two chunks bound
        /// the excess over the queue.
        /// </summary>
        internal static long RequiredAvailableBytes(long queueBytes) {
            return queueBytes + 2L * LargeListMessagePack.OffsetCutoff + MarginBytes;
        }

        private static string? ReadVariable() {
            try {
                return Environment.GetEnvironmentVariable(SerialVariable);
            }
            catch (Exception) {
                return null;
            }
        }
    }
}
