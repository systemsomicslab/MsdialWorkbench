using MessagePack;

namespace CompMs.MsdialCore.DataObj;

[MessagePackObject]
public class AlignmentFileBean : IFileBean {
    [IgnoreMember]
    public PeakSpotTagRegistry? CurationTags { get; set; }

    [Key(0)]
    public int FileID { get; set; }
    [Key(1)]
    public string FilePath { get; set; } = string.Empty;
    [Key(2)]
    public string FileName { get; set; } = string.Empty;
    [Key(3)]
    public string SpectraFilePath { get; set; } = string.Empty;
    [Key(4)]
    public string EicFilePath { get; set; } = string.Empty;
    [Key(5)]
    public string ProteinAssembledResultFilePath { get; set; } = string.Empty;

    /// <summary>
    /// The MS-DIAL build that made this result (<see cref="CompMs.Common.MsdialBuildIdentity.PaperIdentity"/>, for example "MS-DIAL ver. 5.5.261105"), kept so
    /// that it survives the project being saved by a newer build. Null for a result aligned before it was recorded.
    /// </summary>
    [Key(6)]
    public string? MsdialVersion { get; set; }

    /// <summary>When this result was aligned; default for a result aligned before it was recorded.</summary>
    [Key(7)]
    public System.DateTime AlignedAt { get; set; }
}
