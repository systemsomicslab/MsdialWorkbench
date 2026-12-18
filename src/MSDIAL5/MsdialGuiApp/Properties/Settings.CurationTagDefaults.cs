using CompMs.Common.MessagePack;
using CompMs.MsdialCore.DataObj;
using MessagePack;
using System;
using System.Configuration;
using System.Diagnostics;
using System.IO;

namespace CompMs.App.Msdial.Properties;

internal sealed partial class Settings {
    [UserScopedSetting]
    [DefaultSettingValue("")]
    public string CurationTagDefaults {
        get => (string)this[nameof(CurationTagDefaults)];
        set => this[nameof(CurationTagDefaults)] = value;
    }

    public PeakSpotTagRegistry LoadCurationTagDefaults() {
        var saved = CurationTagDefaults;
        if (string.IsNullOrEmpty(saved)) {
            return new PeakSpotTagRegistry();
        }
        try {
            using var stream = new MemoryStream(Convert.FromBase64String(saved), writable: false);
            return new PeakSpotTagRegistry(MessagePackDefaultHandler.LoadFromStream<PeakSpotTagDefinition[]>(stream));
        }
        catch (Exception ex) when (ex is FormatException or MessagePackSerializationException) {
            Debug.WriteLine($"Could not read personal curation tag defaults: {ex.Message}");
            return new PeakSpotTagRegistry();
        }
    }

    public void SaveCurationTagDefaults(PeakSpotTagRegistry tags) {
        using var stream = new MemoryStream();
        MessagePackDefaultHandler.SaveToStream(tags.Snapshot(), stream);

        var previous = CurationTagDefaults;
        CurationTagDefaults = Convert.ToBase64String(stream.ToArray());
        try {
            Save();
        }
        catch (ConfigurationErrorsException) {
            CurationTagDefaults = previous;
            throw;
        }
    }
}
