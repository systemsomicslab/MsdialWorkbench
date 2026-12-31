using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.View.Core;
using CompMs.App.Msdial.ViewModel.DataObj;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcMsApi.Algorithm.Alignment;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.Model.Service.Tests;

/// <summary>How a person gets to the page of the automatic RT correction.</summary>
[TestClass]
public class RtCorrectionReportTests
{
    private string _folder = string.Empty;
    private AlignmentFileBean _alignmentFile = new();
    private MessageBroker _broker = new();
    private readonly List<MessageRequest> _messages = new();
    private readonly List<string> _opened = new();

    [TestInitialize]
    public void Setup() {
        _folder = Path.Combine(Path.GetTempPath(), $"msdial-rt-report-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_folder);
        _alignmentFile = new AlignmentFileBean { FileName = "Result1", FilePath = Path.Combine(_folder, "Result1.arf2"), };
        _broker = new MessageBroker();
    }

    [TestCleanup]
    public void Cleanup() {
        Directory.Delete(_folder, recursive: true);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AfterTheAlignment_ThePageIsOffered(bool answer) {
        var path = WritePage();
        Answer(answer);

        RtCorrectionReport.Announce(_broker, _alignmentFile, "What the correction did.", MessageSeverity.Information, _opened.Add);

        var message = _messages.Single();
        Assert.IsTrue(message.AsksYesNo);
        StringAssert.StartsWith(message.Content, "What the correction did.");
        StringAssert.Contains(message.Content, "Open the report in your web browser?");
        CollectionAssert.AreEqual(answer ? new[] { path } : Array.Empty<string>(), _opened);
    }

    [TestMethod]
    public void WithoutAPage_TheMessageIsShownAsItWas() {
        Answer(true);

        RtCorrectionReport.Announce(_broker, _alignmentFile, "What the correction did.", MessageSeverity.Warning, _opened.Add);

        Assert.AreEqual("What the correction did.", _messages.Single().Content);
        Assert.IsFalse(_messages.Single().AsksYesNo);
        Assert.AreEqual(0, _opened.Count);
    }

    [TestMethod]
    public void APageThatCannotBeOpened_IsSaidWithItsPath() {
        var path = WritePage();
        Answer(true);

        RtCorrectionReport.Open(_broker, path, _ => throw new Win32Exception(1155));

        Assert.AreEqual(MessageSeverity.Error, _messages.Single().Severity);
        StringAssert.Contains(_messages.Single().Content, path);
    }

    [TestMethod]
    public void TheNavigatorsMenu_IsOnOnlyWhenTheResultHasAPage() {
        TestApplication.Ensure();
        using var file = new AlignmentFileBeanModel(_alignmentFile, Array.Empty<AnalysisFileBean>());
        using var viewModel = new AlignmentFileBeanViewModel(file);

        Assert.IsFalse(viewModel.OpenRtCorrectionReportCommand.CanExecute(null));
        WritePage();
        Assert.IsTrue(viewModel.OpenRtCorrectionReportCommand.CanExecute(null));

        Application.Current.Dispatcher.Invoke(() => {
            // The brushes the navigator takes from App.xaml, which the tests do not load.
            var brushes = new ResourceDictionary { ["MainThemeColor"] = Brushes.LightBlue, ["AccentColor"] = Brushes.Red, };
            Application.Current.Resources.MergedDictionaries.Add(brushes);
            try {
                var list = (ListBox)new Navigator().FindName("ListBox_AlignedFiles");
                var menu = new ListBoxItem { Style = list.ItemContainerStyle, }.ContextMenu;
                menu.DataContext = viewModel;
                // Bindings of a menu that is not on screen are made when the dispatcher gets to them.
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                var entry = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Open RT correction report"));
                Assert.AreEqual("Open RT correction report", entry.Header);
                Assert.AreSame(viewModel.OpenRtCorrectionReportCommand, entry.Command);
            }
            finally {
                Application.Current.Resources.MergedDictionaries.Remove(brushes);
            }
        });
        TestApplication.WaitForBackgroundWork();
    }

    private void Answer(bool yes) {
        _broker.Subscribe<MessageRequest>(message => {
            _messages.Add(message);
            message.Result = yes;
        });
    }

    private string WritePage() {
        var path = AutomaticAlignmentRtCorrectionWorkflow.ReportPathFor(_alignmentFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "<!DOCTYPE html>");
        return path;
    }
}
