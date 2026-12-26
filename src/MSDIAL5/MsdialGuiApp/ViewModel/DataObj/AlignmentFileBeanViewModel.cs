using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Service;
using Reactive.Bindings.Notifiers;
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace CompMs.App.Msdial.ViewModel.DataObj;

public class AlignmentFileBeanViewModel : FileBeanViewModel<AlignmentFileBeanModel>
{
    private readonly IMessageBroker _broker;

    public AlignmentFileBeanViewModel(AlignmentFileBeanModel file) : this(file, MessageBroker.Default) {
    }

    internal AlignmentFileBeanViewModel(AlignmentFileBeanModel file, IMessageBroker broker) : base(file) {
        _broker = broker;
        OpenRtCorrectionReportCommand = new OpenReportCommand(file);
        // Always on: a result aligned before the version was recorded says why there is nothing to copy, instead of
        // a greyed-out item that looks broken.
        CopyVersionForPaperCommand = new RelayCommand(() => true, CopyVersionForPaper);
        OpenVersionLogCommand = new RelayCommand(() => AlignmentVersionLogPath is not null, OpenVersionLog);
        // The result's entry is created before it is aligned, so its version arrives after this view model.
        PropertyChangedEventManager.AddHandler(file, (_, _) => {
            OnPropertyChanged(nameof(VersionDescription));
            OnPropertyChanged(nameof(VersionShortDescription));
            OnPropertyChanged(nameof(CopyVersionPreview));
        }, nameof(AlignmentFileBeanModel.VersionDescription));
    }

    /// <summary>Which MS-DIAL build aligned this result, for the navigator's tooltip.</summary>
    public string VersionDescription => File.VersionDescription;

    /// <summary>The line shown under the result's name, for example "MS-DIAL 5.5.261226+04d5d529".</summary>
    public string VersionShortDescription => File.VersionShortDescription;

    /// <summary>
    /// What the "Copy" item of the context menu copies, shown under it: for example
    /// "MS-DIAL ver. 5.5.261226 (commit 04d5d529)".
    /// </summary>
    public string CopyVersionPreview => File.VersionCitationText ?? "Version not recorded for this result";

    /// <summary>
    /// Copies the version as a methods section names it, for example "MS-DIAL ver. 5.5.261226 (commit 04d5d529)".
    /// For a result aligned before the version was recorded, explains that and how to get one recorded instead.
    /// </summary>
    public ICommand CopyVersionForPaperCommand { get; }

    /// <summary>Opens MSDIAL_alignment_history.tsv, the history of every alignment in the project folder.</summary>
    public ICommand OpenVersionLogCommand { get; }

    private string? AlignmentVersionLogPath => CompMs.MsdialCore.Algorithm.Alignment.AlignmentVersionLog.PathOf(File.AlignmentFileBean);

    private void CopyVersionForPaper() {
        if (File.VersionCitationText is not { } text) {
            // Copying the running build's version instead would put a version in a paper that did not make the result.
            _broker.Publish(new MessageRequest
            {
                Caption = "Copy version for paper",
                Content = $"\"{File.FileName}\" was aligned before MS-DIAL recorded which version aligned a result, so there is no version to copy."
                    + Environment.NewLine + Environment.NewLine
                    + "Run the alignment again with this MS-DIAL (Processing > Alignment). The new result records its version, and this menu copies it.",
                Severity = MessageSeverity.Information,
            });
            return;
        }
        try {
            Clipboard.SetText(text);
        }
        catch (COMException ex) {
            _broker.Publish(new MessageRequest
            {
                Caption = "Copy version for paper",
                Content = $"The clipboard is in use by another program: {ex.Message}{Environment.NewLine}{Environment.NewLine}{text}",
                Severity = MessageSeverity.Error,
            });
        }
    }

    private void OpenVersionLog() {
        if (AlignmentVersionLogPath is not { } path) {
            return;
        }
        try {
            using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true, })) {
            }
        }
        catch (Exception ex) when (ex is Win32Exception || ex is System.IO.IOException) {
            _broker.Publish(new MessageRequest
            {
                Caption = "Alignment history",
                Content = $"The alignment history could not be opened: {ex.Message}{Environment.NewLine}{Environment.NewLine}It is here:{Environment.NewLine}{path}",
                Severity = MessageSeverity.Error,
            });
        }
    }

    /// <summary>Opens the page of the result's automatic RT correction; off when the result has none.</summary>
    public ICommand OpenRtCorrectionReportCommand { get; }

    // The page is written and removed by alignments, not by this view model, so whether it exists is
    // asked again whenever WPF asks its commands (a menu opening, a click).
    private sealed class OpenReportCommand : ICommand
    {
        private readonly AlignmentFileBeanModel _file;

        public OpenReportCommand(AlignmentFileBeanModel file) {
            _file = file;
        }

        public event EventHandler? CanExecuteChanged {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }

        public bool CanExecute(object? parameter) => RtCorrectionReport.PathOf(_file.AlignmentFileBean) is not null;

        public void Execute(object? parameter) {
            if (RtCorrectionReport.PathOf(_file.AlignmentFileBean) is { } path) {
                RtCorrectionReport.Open(MessageBroker.Default, path);
            }
        }
    }

    // Whether a command applies is asked again whenever WPF asks (a menu opening), because the log and the version are
    // written by alignments, not by this view model.
    private sealed class RelayCommand : ICommand
    {
        private readonly Func<bool> _canExecute;
        private readonly Action _execute;

        public RelayCommand(Func<bool> canExecute, Action execute) {
            _canExecute = canExecute;
            _execute = execute;
        }

        public event EventHandler? CanExecuteChanged {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }

        public bool CanExecute(object? parameter) => _canExecute();

        public void Execute(object? parameter) {
            if (_canExecute()) {
                _execute();
            }
        }
    }
}
