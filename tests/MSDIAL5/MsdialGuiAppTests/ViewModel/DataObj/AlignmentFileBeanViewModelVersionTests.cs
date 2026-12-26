using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.View.Core;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.ViewModel.DataObj.Tests;

/// <summary>The navigator shows which MS-DIAL build aligned each result and copies it for a methods section.</summary>
[TestClass]
public class AlignmentFileBeanViewModelVersionTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Setup() {
        _folder = Path.Combine(Path.GetTempPath(), $"msdial-alignment-version-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_folder);
    }

    [TestCleanup]
    public void Cleanup() {
        if (Directory.Exists(_folder)) {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [TestMethod]
    public void AResultAlignedBeforeTheVersionWasRecordedSaysSoAndCopiesNothing() {
        using var file = new AlignmentFileBeanModel(new AlignmentFileBean { FileName = "old", FilePath = Path.Combine(_folder, "old.arf") }, Array.Empty<AnalysisFileBean>());
        using var viewModel = new AlignmentFileBeanViewModel(file);

        Assert.AreEqual("MS-DIAL version not recorded", viewModel.VersionShortDescription);
        Assert.IsFalse(viewModel.OpenVersionLogCommand.CanExecute(null));
        StringAssert.Contains(viewModel.CopyVersionPreview, "not recorded");
    }

    /// <summary>
    /// The copy stays clickable for an old result and says why there is nothing to copy, rather than a greyed-out item
    /// that looks broken; it never copies the running build's version in place of the one that aligned the result.
    /// </summary>
    [TestMethod]
    public void CopyOnAnOldResultExplainsAndLeavesTheClipboardAlone() {
        var broker = new MessageBroker();
        var messages = new List<MessageRequest>();
        broker.Subscribe<MessageRequest>(messages.Add);
        using var file = new AlignmentFileBeanModel(new AlignmentFileBean { FileName = "AlignmentResult_old", FilePath = Path.Combine(_folder, "old.arf") }, Array.Empty<AnalysisFileBean>());
        using var viewModel = new AlignmentFileBeanViewModel(file, broker);

        Assert.IsTrue(viewModel.CopyVersionForPaperCommand.CanExecute(null));
        viewModel.CopyVersionForPaperCommand.Execute(null);

        var message = messages.Single();
        Assert.AreEqual(MessageSeverity.Information, message.Severity);
        StringAssert.Contains(message.Content, "AlignmentResult_old");
        StringAssert.Contains(message.Content, "Run the alignment again");
    }

    [TestMethod]
    public void ARecordedResultShowsItsVersionAndTheTextItCopies() {
        var bean = new AlignmentFileBean { FileName = "new", FilePath = Path.Combine(_folder, "new.arf"), MsdialVersion = "5.5.261226+04d5d529", AlignedAt = new DateTime(2026, 12, 26, 14, 3, 0) };
        using var file = new AlignmentFileBeanModel(bean, Array.Empty<AnalysisFileBean>());
        using var viewModel = new AlignmentFileBeanViewModel(file);

        Assert.AreEqual("MS-DIAL 5.5.261226+04d5d529", viewModel.VersionShortDescription);
        Assert.AreEqual("MS-DIAL ver. 5.5.261226 (commit 04d5d529)", viewModel.CopyVersionPreview);
        Assert.IsTrue(viewModel.CopyVersionForPaperCommand.CanExecute(null));
        Assert.AreEqual("Aligned with MS-DIAL 5.5.261226+04d5d529 on 2026-12-26 14:03", viewModel.VersionDescription);

        Assert.IsFalse(viewModel.OpenVersionLogCommand.CanExecute(null));
        AlignmentVersionLog.Append(bean, "LCMS", 1, bean.AlignedAt);
        Assert.IsTrue(viewModel.OpenVersionLogCommand.CanExecute(null));
    }

    [TestMethod]
    public void CopyPutsTheMethodsTextOnTheClipboard() {
        TestApplication.Ensure();
        var bean = new AlignmentFileBean { FileName = "new", FilePath = Path.Combine(_folder, "new.arf"), MsdialVersion = "5.5.261226+04d5d529" };
        using var file = new AlignmentFileBeanModel(bean, Array.Empty<AnalysisFileBean>());
        using var viewModel = new AlignmentFileBeanViewModel(file);

        Application.Current.Dispatcher.Invoke(() => {
            var before = Clipboard.GetDataObject();
            try {
                viewModel.CopyVersionForPaperCommand.Execute(null);
                Assert.AreEqual("MS-DIAL ver. 5.5.261226 (commit 04d5d529)", Clipboard.GetText());
            }
            finally {
                // Leave the clipboard of the person running the tests as it was.
                if (before is not null) {
                    Clipboard.SetDataObject(before, copy: true);
                }
            }
        });
    }

    [TestMethod]
    public void TheNavigatorShowsTheVersionUnderTheNameAndOffersTheCopy() {
        TestApplication.Ensure();
        var bean = new AlignmentFileBean { FileName = "new", FilePath = Path.Combine(_folder, "new.arf"), MsdialVersion = "5.5.261226+04d5d529" };
        using var file = new AlignmentFileBeanModel(bean, Array.Empty<AnalysisFileBean>());
        using var viewModel = new AlignmentFileBeanViewModel(file);

        Application.Current.Dispatcher.Invoke(() => {
            // The brushes the navigator takes from App.xaml, which the tests do not load.
            var brushes = new ResourceDictionary { ["MainThemeColor"] = Brushes.LightBlue, ["AccentColor"] = Brushes.Red, };
            Application.Current.Resources.MergedDictionaries.Add(brushes);
            try {
                var list = (ListBox)new Navigator().FindName("ListBox_AlignedFiles");

                var item = (Panel)list.ItemTemplate.LoadContent();
                item.DataContext = viewModel;
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
                var texts = item.Children.OfType<TextBlock>().Select(text => text.Text).ToArray();
                CollectionAssert.AreEqual(new[] { "new", "MS-DIAL 5.5.261226+04d5d529" }, texts);

                var menu = new ListBoxItem { Style = list.ItemContainerStyle, }.ContextMenu;
                menu.DataContext = viewModel;
                // Bindings of a menu that is not on screen are made when the dispatcher gets to them.
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                var copy = menu.Items.OfType<MenuItem>().Single(entry => entry.Command == viewModel.CopyVersionForPaperCommand);
                var header = ((Panel)copy.Header).Children.OfType<TextBlock>().Select(text => text.Text).ToArray();
                CollectionAssert.AreEqual(new[] { "Copy", "MS-DIAL ver. 5.5.261226 (commit 04d5d529)" }, header);
                Assert.AreEqual(0, menu.Items.IndexOf(copy), "Copy is the first item of the menu.");
                Assert.IsTrue(menu.Items.OfType<MenuItem>().Any(entry => entry.Command == viewModel.OpenVersionLogCommand));
            }
            finally {
                Application.Current.Resources.MergedDictionaries.Remove(brushes);
            }
        });
        TestApplication.WaitForBackgroundWork();
    }
}
