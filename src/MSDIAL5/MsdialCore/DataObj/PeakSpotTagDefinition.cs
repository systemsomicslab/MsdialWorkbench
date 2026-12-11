using MessagePack;

namespace CompMs.MsdialCore.DataObj;

[MessagePackObject]
public sealed class PeakSpotTagDefinition {
    public PeakSpotTagDefinition(int id, string label, string glyph) {
        Id = id;
        Label = label;
        Glyph = glyph;
        var standard = PeakSpotTag.GetById(id);
        CanonicalName = standard?.Label;
        Tag = standard ?? PeakSpotTag.CreateCustom(id, label);
    }

    [Key(nameof(Id))]
    public int Id { get; }

    [Key(nameof(Label))]
    public string Label { get; }

    [Key(nameof(Glyph))]
    public string Glyph { get; }

    [IgnoreMember]
    public PeakSpotTag Tag { get; }

    [IgnoreMember]
    public string? CanonicalName { get; }

    [IgnoreMember]
    public bool IsAutomatic => Tag.IsAutomatic;
}
