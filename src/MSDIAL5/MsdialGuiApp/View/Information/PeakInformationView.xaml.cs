using System;
using CompMs.App.Msdial.ViewModel.Information;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace CompMs.App.Msdial.View.Information
{
    /// <summary>
    /// Interaction logic for PeakInformationView.xaml
    /// </summary>
    public partial class PeakInformationView : UserControl
    {
        public PeakInformationView() {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e) {
            if (e.OldValue is PeakInformationViewModel previous) {
                PropertyChangedEventManager.RemoveHandler(previous.SelectedPeak, OnSelectedPeakChanged, nameof(previous.SelectedPeak.Value));
            }
            if (e.NewValue is PeakInformationViewModel current) {
                PropertyChangedEventManager.AddHandler(current.SelectedPeak, OnSelectedPeakChanged, nameof(current.SelectedPeak.Value));
            }
            DetailsScrollViewer.ScrollToTop();
        }

        private void OnSelectedPeakChanged(object? sender, PropertyChangedEventArgs e) {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.InvokeAsync(() => OnSelectedPeakChanged(sender, e));
                return;
            }
            if (DataContext is PeakInformationViewModel current && ReferenceEquals(sender, current.SelectedPeak)) {
                DetailsScrollViewer.ScrollToTop();
            }
        }
    }
}
