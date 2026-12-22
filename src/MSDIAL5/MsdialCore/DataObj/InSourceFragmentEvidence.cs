namespace CompMs.MsdialCore.DataObj;

/// <summary>What the evidence says about an ion whose m/z is a product ion of a heavier, coeluting ion.</summary>
public enum InSourceFragmentEvidence
{
    /// <summary>Not judged: another kind of link, the heavier ion of the link, or a result of an earlier version.</summary>
    NotEvaluated = 0,
    /// <summary>Likely an in-source fragment of the heavier ion.</summary>
    Likely = 1,
    /// <summary>Not an in-source fragment of this heavier ion. It can still be one of another ion.</summary>
    Unlikely = 2,
    /// <summary>
    /// A molecular ion, and so no fragment of any heavier ion: its adduct, cluster or noncovalent multimer coelutes, or only
    /// its library match includes the retention time.
    /// </summary>
    MolecularIon = 3,
}
