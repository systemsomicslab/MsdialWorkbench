using CompMs.App.Msdial.ViewModel.PeakCuration;
using CompMs.Common.Components;
using CompMs.Common.Enum;
using CompMs.Common.Interfaces;
using CompMs.Common.Utility;
using CompMs.CommonMVVM;
using CompMs.Graphics.Chromatogram.ManualPeakModification;
using CompMs.Graphics.Core.Base;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialGcMsApi.Parameter;
using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.PeakCuration
{
    /// <summary>
    /// The Manual peak editor: sets the aligned peak of the samples of one alignment spot by hand, one
    /// sample at a time, moving between them with Back / Next, the keys or the sample list.
    /// </summary>
    public partial class ChromatogramManualPeakPickViewerLegacy : Window {
        private const string BaseTitle = "Chromatogram manual peak picking viewer";

        // Kept for the rest of the application session only.
        private static Size? s_lastSize;
        private static double? s_lastSampleListHeight;

        private readonly ManualPeakEditorNavigation<SampleTableRow>? _navigation;
        private bool _syncingSelection;

        public ChromatogramManualPeakPickViewerLegacy() {
            InitializeComponent();
        }

        /// <param name="rows">The samples of the spot, in the order the Sample chromatogram table shows them.</param>
        /// <param name="start">The sample to show first.</param>
        public ChromatogramManualPeakPickViewerLegacy(IReadOnlyList<SampleTableRow> rows, SampleTableRow start, ParameterBase param) {
            InitializeComponent();

            if (s_lastSize is Size size) {
                Width = size.Width;
                Height = size.Height;
            }
            if (s_lastSampleListHeight is double listHeight) {
                SampleListRow.Height = new GridLength(listHeight);
            }

            var startIndex = Math.Max(0, IndexOf(rows, start));
            _navigation = new ManualPeakEditorNavigation<SampleTableRow>(
                rows,
                startIndex,
                row => new ChromatogramManualPeakPickViewModelLegacy(row, param),
                () => UnsavedPeakEditDialog.Ask(this));
            _navigation.PropertyChanged += Navigation_PropertyChanged;
            DataContext = _navigation;

            ShowCurrent();
            // The list has no rows to select until it is laid out.
            Loaded += (_, _) => SyncSelection();
        }

        /// <summary>True once any sample has been written.</summary>
        public bool AnyWritten => _navigation?.AnyWritten ?? false;

        /// <summary>The sample shown last, for the Sample chromatogram table to select.</summary>
        public SampleTableRow? LastShown => _navigation?.Current.Row;

        private static int IndexOf(IReadOnlyList<SampleTableRow> rows, SampleTableRow row) {
            for (int i = 0; i < rows.Count; i++) {
                if (ReferenceEquals(rows[i], row)) {
                    return i;
                }
            }
            return -1;
        }

        private void SetAxisLabels(SampleTableRow row) {
            var isRI = row.AlignmentProperty.ChromXType == CompMs.Common.Components.ChromXType.RI;
            var isDrift = row.AlignmentProperty.ChromXType == CompMs.Common.Components.ChromXType.Drift;

            if (isRI) {
                this.Label_RtTop.Content = "Retention index";
                this.Label_RtLeft.Content = "RI left";
                this.Label_RtRight.Content = "RI right";
            }
            else if (_navigation?.Edit is ChromatogramManualPeakPickViewModelLegacy { IsOnMeasuredAxis: true }) {
                // The chromatogram and every value shown are on this file's measured RT; Update writes
                // the aligned peak on the aligned (reference file) axis.
                this.Label_RtTop.Content = "Original RT (min): ";
                this.Label_RtLeft.Content = "Original RT left:";
                this.Label_RtRight.Content = "Original RT right: ";
            }
            else if (isDrift) {
                this.Label_RtTop.Content = "Mobility";
                this.Label_RtLeft.Content = "Mobility left";
                this.Label_RtRight.Content = "Mobility right";
            }
            else {
                this.Label_RtTop.Content = "Retention time (min): ";
                this.Label_RtLeft.Content = "RT left:";
                this.Label_RtRight.Content = "RT right: ";
            }
        }

        private void Navigation_PropertyChanged(object? sender, PropertyChangedEventArgs e) {
            switch (e.PropertyName) {
                case nameof(ManualPeakEditorNavigation<SampleTableRow>.Current):
                    TextBlock_Status.Text = string.Empty;
                    ShowCurrent();
                    break;
                case nameof(ManualPeakEditorNavigation<SampleTableRow>.HasUnsavedEdit):
                    UpdateTitle();
                    break;
            }
        }

        private void ShowCurrent() {
            if (_navigation is not null) {
                // Whether the values are on the file's measured RT can differ between files.
                SetAxisLabels(_navigation.Current.Row);
            }
            UpdateTitle();
            SyncSelection();
        }

        private void UpdateTitle() {
            if (_navigation is null) {
                return;
            }
            var title = $"{BaseTitle} - {_navigation.Current.Number} / {_navigation.Samples.Count}: {_navigation.Current.Row.AlignedPeakProperty.FileName}";
            if (_navigation.Edit is ChromatogramManualPeakPickViewModelLegacy vm && vm.IsOnMeasuredAxis) {
                title += " (original RT of this file)";
                if (!vm.CanWrite && !string.IsNullOrEmpty(vm.AxisNote)) {
                    title += " - read only: " + vm.AxisNote;
                }
            }
            if (_navigation.HasUnsavedEdit) {
                title += " *";
            }
            Title = title;
        }

        private void SyncSelection() {
            if (_navigation is null) {
                return;
            }
            _syncingSelection = true;
            try {
                DataGrid_Samples.SelectedIndex = _navigation.CurrentIndex;
                // ↑/↓ in the list count from the current cell, not from the selection: move it along,
                // in the same column, and the keyboard focus with it when the focus is in the list.
                var column = DataGrid_Samples.CurrentCell.Column ?? DataGrid_Samples.Columns.FirstOrDefault();
                if (column is not null) {
                    DataGrid_Samples.CurrentCell = new DataGridCellInfo(_navigation.Current, column);
                }
                DataGrid_Samples.ScrollIntoView(_navigation.Current);
                if (column is not null && DataGrid_Samples.IsKeyboardFocusWithin) {
                    var index = _navigation.CurrentIndex;
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => {
                        if (DataGrid_Samples.ItemContainerGenerator.ContainerFromIndex(index) is DataGridRow row
                            && column.GetCellContent(row)?.Parent is DataGridCell cell) {
                            cell.Focus();
                        }
                    }));
                }
            }
            finally {
                _syncingSelection = false;
            }
        }

        private void DataGrid_Samples_SelectionChanged(object sender, SelectionChangedEventArgs e) {
            if (_syncingSelection || _navigation is null) {
                return;
            }
            var index = DataGrid_Samples.SelectedIndex;
            if (index < 0 || index == _navigation.CurrentIndex) {
                return;
            }
            // Moved after the grid has finished handling the click or key, since the move may ask
            // about an unsaved edit in a modal dialog.
            Dispatcher.BeginInvoke(new Action(() => {
                if (_navigation.CurrentIndex != index && !_navigation.MoveTo(index)) {
                    // The person chose to stay: put the selection back.
                    SyncSelection();
                }
            }));
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e) {
            // Taken before the focused element sees them, wherever the focus is. Keys with a modifier
            // (Shift+arrows to select text, Ctrl+C to copy a value) are left to the focused element.
            if (_navigation is null || Keyboard.Modifiers != ModifierKeys.None) {
                return;
            }
            switch (e.Key) {
                case Key.Left:
                    _navigation.Back();
                    e.Handled = true;
                    break;
                case Key.Right:
                    _navigation.Next();
                    e.Handled = true;
                    break;
                case Key.Enter:
                    if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.ButtonBase) {
                        // Enter presses the focused button (Close, Back, ...), as it does anywhere else.
                        break;
                    }
                    UpdateAndNext();
                    e.Handled = true;
                    break;
                case Key.Escape:
                    Close();
                    e.Handled = true;
                    break;
            }
        }

        private void UpdateAndNext() {
            if (_navigation is null) {
                return;
            }
            if (_navigation.UpdateAndNext() == UpdateAndNextResult.StayedOnLast) {
                TextBlock_Status.Text = "This is the last sample.";
            }
        }

        private void Button_Back_Click(object sender, RoutedEventArgs e) {
            _navigation?.Back();
        }

        private void Button_Next_Click(object sender, RoutedEventArgs e) {
            _navigation?.Next();
        }

        private void Button_Update_Click(object sender, RoutedEventArgs e) {
            if (_navigation is null) {
                return;
            }
            TextBlock_Status.Text = _navigation.Update() ? "Updated." : "Nothing to update.";
        }

        private void Button_Close_Click(object sender, RoutedEventArgs e) {
            Close();
        }

        private void Window_Closing(object sender, CancelEventArgs e) {
            if (WindowState == WindowState.Normal) {
                s_lastSize = new Size(ActualWidth, ActualHeight);
            }
            s_lastSampleListHeight = SampleListRow.ActualHeight;
        }
    }

    public class ChromatogramManualPeakPickViewModelLegacy : ViewModelBase, IManualPeakEdit {

        public SampleTableRow SelectedData { get; set; }
        public PeakModUCLegacy ChromUC { get; set; }
        public ParameterBase Param { get; set; }

        //GC
        private Dictionary<int, float>? carbonRtDict;
        private Dictionary<int, float> fiehnRiDictionary;
        private FiehnRiCoefficient? fiehnRiCoeff;
        private FiehnRiCoefficient? revFiehnRiCoeff;

        //Ion mobility
        public bool IsIonMobility { get; set; }
        public bool IsRi { get; set; }

        /// <summary>
        /// True when the alignment corrected RTs: the chromatogram, and every RT shown and picked here,
        /// are on the file's measured RT axis, and the aligned peak is written on the aligned axis.
        /// </summary>
        public bool IsOnMeasuredAxis { get; }

        /// <summary>
        /// True once the person has changed the peak (picked another or moved its edges) and the change
        /// has not been written yet.
        /// </summary>
        public bool IsEdited {
            get => _isEdited;
            private set => SetProperty(ref _isEdited, value);
        }
        private bool _isEdited;

        /// <summary>False when this peak can be viewed but never written; <see cref="AxisNote"/> says why.</summary>
        public bool CanWrite => !IsOnMeasuredAxis || SelectedData.RtAxis.CanWrite;

        /// <summary>Why Update writes nothing for this peak, or empty when it writes.</summary>
        public string AxisNote { get; } = string.Empty;

        private readonly bool _initialized;

        #region
        public int? ScanTop {
            get { return ChromUC.drawing?.ChromPeakProperty.ScanTop; }
            set { OnPropertyChanged("ScanTop"); }
        }

        public float? RtTop {
            get { return ChromUC.drawing?.ChromPeakProperty.RtTop; }
            set { OnPropertyChanged("RtTop"); }
        }

        public float? HeightFromZero {
            get { return ChromUC.drawing?.ChromPeakProperty.HeightFromZero; }
            set { OnPropertyChanged("HeightFromZero"); }
        }

        public float? AreaFromZero {
            get { return ChromUC.drawing?.ChromPeakProperty.AreaFromZero; }
            set { OnPropertyChanged("AreaFromZero"); }
        }

        public int? ScanLeft {
            get { return ChromUC.drawing?.ChromPeakProperty.ScanLeft; }
            set { OnPropertyChanged("ScanLeft"); }
        }

        public float? ScanRight {
            get { return ChromUC.drawing?.ChromPeakProperty.ScanRight; }
            set { OnPropertyChanged("ScanRight"); }
        }

        public float? RtLeft {
            get { return ChromUC.drawing?.ChromPeakProperty.RtLeft; }
            set { OnPropertyChanged("RtLeft"); }
        }

        public float? RtRight {
            get { return ChromUC.drawing?.ChromPeakProperty.RtRight; }
            set { OnPropertyChanged("RtRight"); }
        }

        public float? HeightLeftFromZero {
            get { return ChromUC.drawing?.ChromPeakProperty.HeightLeftFromZero; }
            set { OnPropertyChanged("HeightLeftFromZero"); }
        }

        public float? HeightRightFromZero {
            get { return ChromUC.drawing?.ChromPeakProperty.HeightRightFromZero; }
            set { OnPropertyChanged("HeightRightFromZero"); }
        }

        public float? HeightFromBaseline {
            get { return ChromUC.drawing?.ChromPeakProperty.HeightFromBaseline; }
            set { OnPropertyChanged("HeightFromBaseline"); }
        }

        public float? HeightFromParallelBaseline {
            get { return ChromUC.drawing?.ChromPeakProperty.HeightFromParallelBaseline; }
            set { OnPropertyChanged("HeightFromParallelBaseline"); }
        }

        public float? AreaFromBaseline {
            get { return ChromUC.drawing?.ChromPeakProperty.AreaFromBaseline; }
            set { OnPropertyChanged("AreaFromBaseline"); }
        }

        public float? AreaFromParallelBaseline {
            get { return ChromUC.drawing?.ChromPeakProperty.AreaFromParallelBaseline; }
            set { OnPropertyChanged("AreaFromParallelBaseline"); }
        }

        public float? SignalToNoise {
            get { return ChromUC.drawing?.ChromPeakProperty.SignalToNoise; }
            set { OnPropertyChanged("SignalToNoise"); }
        }
        #endregion

        public ChromatogramManualPeakPickViewModelLegacy(SampleTableRow selectedData, ParameterBase param) {
            this.SelectedData = selectedData;
            this.fiehnRiDictionary = RetentionIndexHandler.GetFiehnFamesDictionary();
            this.Param = param;

            var fileID = this.SelectedData.AlignedPeakProperty.FileID;
            var filename = this.SelectedData.AlignedPeakProperty.FileName;
            var peaklist = this.SelectedData.ChromVM.ChromatogramBean.ChromatogramDataPointCollection;

            var rttop = this.SelectedData.AlignedPeakProperty.ChromXsTop.Value;
            var rtleft = this.SelectedData.AlignedPeakProperty.ChromXsLeft.Value;
            var rtRight = this.SelectedData.AlignedPeakProperty.ChromXsRight.Value;

            var noise = this.SelectedData.AlignedPeakProperty.EstimatedNoise;
            var sn = this.SelectedData.AlignedPeakProperty.SignalToNoise;
            var areaFactore = 1.0;

            if (this.SelectedData.AlignmentProperty.IsMultiLayeredData)
                this.IsIonMobility = true;

            var isRI = this.SelectedData.AlignmentProperty.ChromXType == CompMs.Common.Components.ChromXType.RI ? true : false;
            this.IsRi = isRI;
            if (isRI) {
                rttop = this.SelectedData.AlignedPeakProperty.ChromXsTop.RI.Value;
                rtleft = this.SelectedData.AlignedPeakProperty.ChromXsLeft.RI.Value;
                rtRight = this.SelectedData.AlignedPeakProperty.ChromXsRight.RI.Value;

                areaFactore = (this.SelectedData.AlignedPeakProperty.ChromXsRight.RT.Value - this.SelectedData.AlignedPeakProperty.ChromXsLeft.RT.Value) / (rtRight - rtleft);

                this.carbonRtDict = Param.FileIdRiInfoDictionary[fileID].RiDictionary;

                if (isRI && Param.MachineCategory == MachineCategory.GCMS && ((MsdialGcmsParameter)Param).RiCompoundType == RiCompoundType.Fames && Param.FileIdRiInfoDictionary[fileID].RiDictionary is { } ridict) {
                    this.fiehnRiCoeff = RetentionIndexHandler.GetFiehnRiCoefficient(fiehnRiDictionary, ridict);
                    this.revFiehnRiCoeff = RetentionIndexHandler.GetFiehnRiCoefficient(ridict, fiehnRiDictionary);
                }
            }
            else if (this.IsIonMobility) {
                rttop = this.SelectedData.AlignedPeakProperty.ChromXsTop.Drift.Value;
                rtleft = this.SelectedData.AlignedPeakProperty.ChromXsLeft.Drift.Value;
                rtRight = this.SelectedData.AlignedPeakProperty.ChromXsRight.Drift.Value;
            }
            else if (this.SelectedData.RtAxis.IsCorrected) {
                // The chromatogram is on the file's measured RT axis, the aligned peak on the aligned
                // axis: the peak is integrated where it lies on the chromatogram.
                IsOnMeasuredAxis = true;
                var rtAxis = this.SelectedData.RtAxis;
                rttop = rtAxis.ToOriginal(rttop);
                rtleft = rtAxis.ToOriginal(rtleft);
                rtRight = rtAxis.ToOriginal(rtRight);
                if (!rtAxis.CanWrite) {
                    AxisNote = rtAxis.Note;
                }
            }


            var dv = getChromatogramDrawingVisual(filename, peaklist, rttop, rtleft, rtRight, noise, sn, areaFactore);
            dv.PropertyChanged += DrawVisual_PropertyChanged;
            dv.CalculateChromPeakProperties(dv.SeriesList.Series[0]);

            this.ChromUC = new PeakModUCLegacy(dv, true);
            _initialized = true;
        }

        private void DrawVisual_PropertyChanged(object sender, PropertyChangedEventArgs e) {
            if (e.PropertyName == "IsPeakPropertyChanged") {
                if (_initialized) {
                    IsEdited = true;
                }
                var dv = (DrawVisualManualPeakModification)sender;
                if (dv != null) {
                    var prop = dv.ChromPeakProperty;
                    if (prop != null) {
                        updateVM();
                    }
                }
            }
        }

        private void updateVM() {
            OnPropertyChanged("ScanTop");
            OnPropertyChanged("RtTop");
            OnPropertyChanged("HeightFromZero");
            OnPropertyChanged("AreaFromZero");
            OnPropertyChanged("ScanLeft");
            OnPropertyChanged("ScanRight");
            OnPropertyChanged("RtLeft");
            OnPropertyChanged("RtRight");
            OnPropertyChanged("HeightLeftFromZero");
            OnPropertyChanged("HeightRightFromZero");
            OnPropertyChanged("HeightFromBaseline");
            OnPropertyChanged("HeightFromParallelBaseline");
            OnPropertyChanged("AreaFromBaseline");
            OnPropertyChanged("AreaFromParallelBaseline");
            OnPropertyChanged("SignalToNoise");
        }

        private DrawVisualManualPeakModification getChromatogramDrawingVisual(string filename, IReadOnlyList<IChromatogramPeak> peaklist,
            double rtTop, double rtLeft, double rtRight, double estimatedNoise, double signalToNoise, double areaFactor) {

            var xTitle = "Retention time (min)";
            if (areaFactor != 1.0F)
                xTitle = "Retention index";
            else if (IsOnMeasuredAxis)
                xTitle = "Original retention time (min; this file's measured RT)";

            var area = new Area() {
                AxisX = new AxisX() { AxisLabel = xTitle },
                AxisY = new AxisY() { AxisLabel = "Intensity" },
                LabelSpace = new LabelSpace(0, 10, 0, 0)
            };
            var title = new Title() { Label = "Extracted ion chromatogram" };

            var slist = new SeriesList();
            var point = new Series() {
                ChartType = ChartType.Chromatogram,
                MarkerType = MarkerType.None,
                XaxisUnit = XaxisUnit.Minuites,
                MarkerSize = new Size(7, 7),
                Pen = new Pen(Brushes.Blue, 1.0),
                Brush = Brushes.Blue
            };

            foreach (var p in peaklist) {
                point.AddPoint((float)p.ChromXs.Value, (float)p.Intensity);
            }
            point.Accessory = new Accessory();
            point.Accessory.SetChromatogram(rtTop, rtLeft, rtRight, estimatedNoise, signalToNoise, areaFactor);
            slist.Series.Add(point);

            return new DrawVisualManualPeakModification(area, title, slist);
        }

        /// <summary>
        /// Writes the picked peak into the aligned peak; false when nothing is written. An unchanged
        /// peak, or one whose place on the measured axis is unknown, is not written.
        /// </summary>
        bool IManualPeakEdit.Write() => UpdateAlignedProp();

        public bool UpdateAlignedProp() {
            if (!IsEdited || !CanWrite || this.ChromUC.drawing?.ChromPeakProperty is null) {
                // Nothing was changed, so nothing is written: re-integrating the unchanged peak with this
                // dialog's integrator would replace the alignment's values and mark them as curated.
                // And a peak whose place on the measured axis is unknown is never written.
                return false;
            }
            var prop = this.ChromUC.drawing.ChromPeakProperty;
            var type = this.SelectedData.AlignedPeakProperty.ChromXsTop.Type;
            var unit = this.SelectedData.AlignedPeakProperty.ChromXsTop.Unit;
            var centralTime = this.SelectedData.AlignmentProperty.TimesCenter;

            if (prop.RtTop <= 0) { // meaning not detected
                this.SelectedData.AlignedPeakProperty.ChromXsTop = new ChromXs(centralTime, type, unit);
                this.SelectedData.AlignedPeakProperty.ChromXsLeft = new ChromXs(centralTime, type, unit);
                this.SelectedData.AlignedPeakProperty.ChromXsRight = new ChromXs(centralTime, type, unit);
            }
            else if (IsOnMeasuredAxis) {
                // Picked on the measured axis; the aligned peak's fields are on the aligned axis.
                var rtAxis = this.SelectedData.RtAxis;
                this.SelectedData.AlignedPeakProperty.ChromXsTop = new ChromXs(rtAxis.ToAligned(prop.RtTop), type, unit);
                this.SelectedData.AlignedPeakProperty.ChromXsLeft = new ChromXs(rtAxis.ToAligned(prop.RtLeft), type, unit);
                this.SelectedData.AlignedPeakProperty.ChromXsRight = new ChromXs(rtAxis.ToAligned(prop.RtRight), type, unit);
            }
            else {
                this.SelectedData.AlignedPeakProperty.ChromXsTop = new ChromXs(prop.RtTop, type, unit);
                this.SelectedData.AlignedPeakProperty.ChromXsLeft = new ChromXs(prop.RtLeft, type, unit);
                this.SelectedData.AlignedPeakProperty.ChromXsRight = new ChromXs(prop.RtRight, type, unit);

                if (this.IsRi) {

                    var rtTop = 0.0F;
                    var rtLeft = 0.0F;
                    var rtRight = 0.0F;

                    var isFiehn = Param.MachineCategory == CompMs.Common.Enum.MachineCategory.GCMS && ((MsdialGcmsParameter)Param).RiCompoundType == RiCompoundType.Fames;

                    if (isFiehn && revFiehnRiCoeff is not null) {
                        rtTop = (float)RetentionIndexHandler.ConvertFiehnRiToRetentionTime(revFiehnRiCoeff, prop.RtTop);
                        rtLeft = (float)RetentionIndexHandler.ConvertFiehnRiToRetentionTime(revFiehnRiCoeff, prop.RtLeft);
                        rtRight = (float)RetentionIndexHandler.ConvertFiehnRiToRetentionTime(revFiehnRiCoeff, prop.RtRight);
                    }
                    else if (carbonRtDict is not null) {
                        rtTop = (float)RetentionIndexHandler.ConvertKovatsRiToRetentiontime(carbonRtDict, prop.RtTop);
                        rtLeft = (float)RetentionIndexHandler.ConvertKovatsRiToRetentiontime(carbonRtDict, prop.RtLeft);
                        rtRight = (float)RetentionIndexHandler.ConvertKovatsRiToRetentiontime(carbonRtDict, prop.RtRight);
                    }

                    this.SelectedData.AlignedPeakProperty.ChromXsTop.RT = new RetentionTime(rtTop, unit: SelectedData.AlignedPeakProperty.ChromXsTop.RT.Unit);
                    this.SelectedData.AlignedPeakProperty.ChromXsLeft.RT = new RetentionTime(rtLeft, unit: SelectedData.AlignedPeakProperty.ChromXsLeft.RT.Unit);
                    this.SelectedData.AlignedPeakProperty.ChromXsRight.RT = new RetentionTime(rtRight, unit: SelectedData.AlignedPeakProperty.ChromXsRight.RT.Unit);

                }
            }

            this.SelectedData.AlignedPeakProperty.PeakHeightTop = prop.HeightFromZero;
            this.SelectedData.AlignedPeakProperty.PeakAreaAboveZero = prop.AreaFromZero;
            this.SelectedData.AlignedPeakProperty.PeakAreaAboveBaseline = prop.AreaFromBaseline;
            this.SelectedData.AlignedPeakProperty.IsManuallyModifiedForQuant = true;
            this.SelectedData.AlignedPeakProperty.SignalToNoise = prop.SignalToNoise;

            this.SelectedData.ChromVM.TargetRt = prop.RtTop;
            this.SelectedData.ChromVM.TargetLeftRt = prop.RtLeft;
            this.SelectedData.ChromVM.TargetRightRt = prop.RtRight;
            var isPeakDetected = prop.RtTop > 0;
            this.SelectedData.ChromVM.setInitialValuesByChromatogramBeanCollection(this.SelectedData.ChromVM.ChromatogramBean, prop.RtTop, isPeakDetected);
            this.SelectedData.UpdateDrawing();
            this.SelectedData.UpdateBackgroundColor();
            IsEdited = false;
            return true;
        }
    }
}
