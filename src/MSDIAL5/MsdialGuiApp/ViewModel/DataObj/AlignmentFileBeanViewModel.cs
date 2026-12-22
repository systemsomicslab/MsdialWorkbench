using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Service;
using Reactive.Bindings.Notifiers;
using System;
using System.Windows.Input;

namespace CompMs.App.Msdial.ViewModel.DataObj;

public class AlignmentFileBeanViewModel : FileBeanViewModel<AlignmentFileBeanModel>
{
    public AlignmentFileBeanViewModel(AlignmentFileBeanModel file) : base(file) {
        OpenRtCorrectionReportCommand = new OpenReportCommand(file);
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
}
