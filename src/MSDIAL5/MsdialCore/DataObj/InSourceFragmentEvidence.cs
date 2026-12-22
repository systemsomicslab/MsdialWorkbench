namespace CompMs.MsdialCore.DataObj;

/// <summary>What the evidence says about an ion whose m/z is a product ion of a heavier, coeluting ion.</summary>
public enum InSourceFragmentEvidence
{
    /// <summary>Not judged: another kind of link, the heavier ion of the link, or a result of an earlier version.</summary>
    NotEvaluated = 0,
    /// <summary>Likely an in-source fragment of the heavier ion.</summary>
    Likely = 1,
    /// <summary>The evidence does not support an in-source fragment.</summary>
    Unlikely = 2,
    /// <summary>A molecular ion: the heavier ion is an adduct or multimer of it, or it has its own adducts or library retention time.</summary>
    MolecularIon = 3,
}
