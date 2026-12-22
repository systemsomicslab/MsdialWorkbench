using System;
using System.IO;

namespace CompMs.MsdialCore.DataObj
{
    /// <summary>
    /// How <see cref="DataBaseStorage.Save(Stream, DataBaseSaveOptions)"/> writes the libraries' entries. The bytes
    /// written are the same either way.
    /// </summary>
    public sealed class DataBaseSaveOptions
    {
        /// <summary>
        /// The default queue of <see cref="Pipelined(long)"/>: a few compressed chunks of a large MSP or LBM2 library (a
        /// chunk is a little over <see cref="CompMs.Common.MessagePack.LargeListMessagePack.OffsetCutoff"/> of serialized
        /// records before LZ4, much less after).
        /// </summary>
        public const long DefaultPipelineQueueBytes = 512L * 1024 * 1024;

        private DataBaseSaveOptions(long pipelineQueueBytes) {
            PipelineQueueBytes = pipelineQueueBytes;
        }

        /// <summary>One library after another, each serialized, compressed and written on the saving thread. The default.</summary>
        public static DataBaseSaveOptions Serial { get; } = new DataBaseSaveOptions(0);

        /// <summary>
        /// The molecule libraries (MSP, LBM2, text) serialized and LZ4-compressed on a background thread, ahead of the
        /// saving thread, which writes and deflates every entry in the serial order
        /// (<see cref="CompMs.Common.MessagePack.LargeListWritePipeline{T}"/>). It holds up to
        /// <paramref name="queueBytes"/> of compressed chunks, and one more chunk, beyond what the serial save holds.
        /// </summary>
        public static DataBaseSaveOptions Pipelined(long queueBytes = DefaultPipelineQueueBytes) {
            if (queueBytes <= 0) {
                throw new ArgumentOutOfRangeException(nameof(queueBytes), queueBytes, "The queue must hold at least one byte.");
            }
            return new DataBaseSaveOptions(queueBytes);
        }

        /// <summary>The compressed bytes made ahead and not yet written; 0 for <see cref="Serial"/>.</summary>
        public long PipelineQueueBytes { get; }

        /// <summary>Whether the molecule libraries are serialized ahead on a background thread.</summary>
        public bool IsPipelined => PipelineQueueBytes > 0;
    }
}
