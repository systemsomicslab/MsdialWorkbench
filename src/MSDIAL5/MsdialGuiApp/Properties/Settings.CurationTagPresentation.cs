using System.Configuration;

namespace CompMs.App.Msdial.Properties;

internal sealed partial class Settings {
    [UserScopedSetting]
    [DefaultSettingValue("")]
    public string CurationTagPresentation {
        get => (string)this[nameof(CurationTagPresentation)];
        set => this[nameof(CurationTagPresentation)] = value;
    }
}
