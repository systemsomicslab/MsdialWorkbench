using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rfx.Riken.OsakaUniv;
using Riken.Metabolomics.StructureFinder.Parser;
using CommonParser = CompMs.Common.StructureFinder.Parser.ExistStructureDbParser;

namespace Riken.Metabolomics.MsfinderCommon.Tests;

/// <summary>Every source column of the structure database switches on the setting of its name.</summary>
[TestClass]
public class StructureDatabaseColumnTests
{
    // The columns after SMILES, as the header of MsfinderStructureDB-VS15.esd spells them.
    private const string Columns = "HMDB,KNApSAcK,ChEBI,DrugBank,SMPDB,YMDB,T3DB,FooDB,NANPDB,STOFF,BMDB,LipidMAPS,Urine,Saliva,Feces,"
        + "ECMDB,CSF,Serum,PubChem,PlantCyc,UNPD,BLEXP,NPA,COCONUT";

    [TestMethod]
    [DataRow(Columns)]
    [DataRow("Csf")]
    public void EachColumn_IsReadAsItsSource(string header) {
        var columns = header.Split(',');
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".esd");
        var rows = columns.Select((_, i) => "water\tXLYOFNOQVPJJNP-UHFFFAOYSA-N\tXLYOFNOQVPJJNP\tN/A\t18.0105646863\tH2O\tO\t"
            + string.Join("\t", columns.Select((_, j) => i == j ? "ID" : "N/A")));
        File.WriteAllLines(file, new[] { "Title\tInChIkey\tShort InChIKey\tPubChem\tExact mass\tFormula\tSMILES\t" + string.Join("\t", columns) }.Concat(rows));
        try {
            CollectionAssert.AreEqual(columns.Select(column => column.ToLowerInvariant()).ToList(),
                ExistStructureDbParcer.ReadExistStructureDB(file).Select(query => SourcesOf(query.DatabaseQuery)).ToList());
            // The copy of the parser that MS-DIAL uses.
            CollectionAssert.AreEqual(columns.Select(column => column.ToLowerInvariant()).ToList(),
                CommonParser.ReadExistStructureDB(file).Select(query => SourcesOf(query.DatabaseQuery)).ToList());
        }
        finally {
            File.Delete(file);
        }
    }

    private static string SourcesOf(object databaseQuery) => string.Join(",", databaseQuery.GetType().GetProperties()
        .Where(property => (bool)property.GetValue(databaseQuery)).Select(property => property.Name.ToLowerInvariant()));
}
