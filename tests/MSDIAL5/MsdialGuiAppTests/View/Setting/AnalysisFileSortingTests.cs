using CompMs.App.Msdial.Model.DataObj.Tests;
using CompMs.App.Msdial.Utility;
using CompMs.App.Msdial.View.Setting;
using CompMs.App.Msdial.ViewModel.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Data;

namespace CompMs.App.Msdial.Tests.View.Setting;
[TestClass]
public class AnalysisFileSortingTests {
    [TestMethod]
    public void NumericColumnsSortNumerically() {
        Exception error = null;
        var thread = new Thread(() => {
            try {
                foreach (var view in new UserControl[] { new DatasetFileSettingView(), new AnalysisFilePropertyResettingView() }) {
                    var grid = (DataGrid)view.FindName("Datagrid_AnalysisFileProperties");
                    foreach (var header in new[] { "Analytical order", "Batch", "Factor", "Y variable" }) {
                        var column = grid.Columns.SingleOrDefault(c => Equals(c.Header, header));
                        if (column == null) continue;
                        var rows = new[] { "1", "10", "2" }.Select(value => {
                            var model = AnalysisFileBeanModelTestHelper.Create();
                            model.AnalysisBatch = int.Parse(value);
                            model.AnalysisFileAnalyticalOrder = int.Parse(value);
                            model.DilutionFactor = double.Parse(value);
                            model.ResponseVariable = double.Parse(value);
                            return new AnalysisFileBeanViewModel(model);
                        }).ToArray();
                        var collection = new ListCollectionView(rows);
                        collection.SortDescriptions.Add(new SortDescription(column.SortMemberPath, ListSortDirection.Ascending));
                        var actual = collection.Cast<AnalysisFileBeanViewModel>().Select(row => row.AnalysisFileAnalyticalOrder.Value).ToArray();
                        CollectionAssert.AreEqual(new[] { "1", "2", "10" }, actual, $"{view.GetType().Name}: {header}: {string.Join(", ", actual)}");
                        collection.SortDescriptions.Clear();
                        collection.SortDescriptions.Add(new SortDescription(column.SortMemberPath, ListSortDirection.Descending));
                        CollectionAssert.AreEqual(new[] { "10", "2", "1" }, collection.Cast<AnalysisFileBeanViewModel>().Select(row => row.AnalysisFileAnalyticalOrder.Value).ToArray(), $"{view.GetType().Name}: {header} descending");
                        foreach (var row in rows) row.Dispose();
                    }
                }
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw error;
    }

    [TestMethod]
    public void SortValuesFollowUncommittedAndInvalidEdits() {
        using var row = new AnalysisFileBeanViewModel(AnalysisFileBeanModelTestHelper.Create());
        row.AnalysisFileAnalyticalOrder.Value = "12";
        row.AnalysisBatch.Value = "13";
        row.DilutionFactor.Value = 1.5.ToString();
        row.ResponseVariable.Value = 2.5.ToString();
        Assert.AreEqual(12, row.AnalyticalOrderSortValue);
        Assert.AreEqual(13, row.BatchSortValue);
        Assert.AreEqual(1.5, row.DilutionFactorSortValue);
        Assert.AreEqual(2.5, row.ResponseVariableSortValue);
        row.AnalysisFileAnalyticalOrder.Value = "";
        row.AnalysisBatch.Value = "invalid";
        row.DilutionFactor.Value = "";
        row.ResponseVariable.Value = "invalid";
        Assert.IsNull(row.AnalyticalOrderSortValue);
        Assert.IsNull(row.BatchSortValue);
        Assert.IsNull(row.DilutionFactorSortValue);
        Assert.IsNull(row.ResponseVariableSortValue);
    }
    [TestMethod]
    public void NamesWithNumbersSortLikeExplorer() {
        var names = new[] { "20261210_s1_POS_1", "20261210_s10_POS_1", "20261210_s11_POS_1", "20261210_s12_POS_1", "20261210_s2_POS_1", "20261210_s3_POS_1", "20261210_s9_POS_1" };
        CollectionAssert.AreEqual(
            new[] { "20261210_s1_POS_1", "20261210_s2_POS_1", "20261210_s3_POS_1", "20261210_s9_POS_1", "20261210_s10_POS_1", "20261210_s11_POS_1", "20261210_s12_POS_1" },
            names.OrderBy(n => n, NaturalStringComparer.Instance).ToArray());
        CollectionAssert.AreEqual(new[] { "QC", "s01", "S2", "s010", "Sample" }, new[] { "Sample", "s010", "S2", "QC", "s01" }.OrderBy(n => n, NaturalStringComparer.Instance).ToArray());
        CollectionAssert.AreEqual(new[] { "a", "a1", "a_1", "ab" }, new[] { "ab", "a_1", "a1", "a" }.OrderBy(n => n, NaturalStringComparer.Instance).ToArray());
        Assert.AreNotEqual(0, NaturalStringComparer.Instance.Compare("s1", "s01"));
        Assert.AreEqual(0, NaturalStringComparer.Instance.Compare("s1", "s1"));
        Assert.IsTrue(NaturalStringComparer.Instance.Compare(null, "a") < 0);
        Assert.IsTrue(NaturalStringComparer.Instance.Compare("99999999999999999999999", "100000000000000000000000") < 0);
    }

    [TestMethod]
    public void NameAndPathColumnsSortNumbersNumerically() {
        Exception error = null;
        var thread = new Thread(() => {
            try {
                foreach (var view in new UserControl[] { new DatasetFileSettingView(), new AnalysisFilePropertyResettingView() }) {
                    var grid = (DataGrid)view.FindName("Datagrid_AnalysisFileProperties");
                    foreach (var header in new[] { "File name", "File path" }) {
                        var column = grid.Columns.SingleOrDefault(c => Equals(c.Header, header));
                        if (column == null) continue;
                        var rows = new[] { "s1", "s10", "s2" }.Select(name => {
                            var model = AnalysisFileBeanModelTestHelper.Create();
                            model.AnalysisFileName = name;
                            model.AnalysisFilePath = $@"C:\data\{name}.abf";
                            return new AnalysisFileBeanViewModel(model);
                        }).ToArray();
                        var collection = new ListCollectionView(rows);
                        collection.SortDescriptions.Add(new SortDescription(column.SortMemberPath, ListSortDirection.Ascending));
                        var actual = collection.Cast<AnalysisFileBeanViewModel>().Select(row => row.AnalysisFileName.Value).ToArray();
                        CollectionAssert.AreEqual(new[] { "s1", "s2", "s10" }, actual, $"{view.GetType().Name}: {header}: {string.Join(", ", actual)}");
                        foreach (var row in rows) row.Dispose();
                    }
                }
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw error;
    }
}
