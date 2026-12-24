namespace Rfx.Riken.OsakaUniv;

/// <summary>
/// The organism a sample comes from, for the console's structure ranking. Without an organism the feature is off
/// and every output is the one MS-FINDER writes without it.
/// </summary>
public sealed class MsfinderOrganismContextSettings
{
    /// <summary>A species, genus or family name, such as "Arabidopsis thaliana". Empty (the default) means off.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The file of the organism table; see docs/msfinder-organism-context.md.</summary>
    public string TableFilePath { get; set; } = string.Empty;

    public bool IsOn => Name != "";

    public MsfinderOrganismContextSettings Clone() => new MsfinderOrganismContextSettings { Name = Name, TableFilePath = TableFilePath };
}
