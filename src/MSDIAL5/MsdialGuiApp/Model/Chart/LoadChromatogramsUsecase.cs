using CompMs.App.Msdial.Common;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Loader;
using CompMs.App.Msdial.Utility;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Media;

namespace CompMs.App.Msdial.Model.Chart
{
    internal sealed class LoadChromatogramsUsecase : BindableBase
    {
        private readonly ObservableCollection<ChromatogramPeakFeatureModel> _peaks;
        private readonly RawSpectra _rawSpectra;
        private readonly PeakPickBaseParameter _peakPickParameter;
        private readonly IWholeChromatogramLoader _ticLoader;
        private readonly IWholeChromatogramLoader _bpcLoader;
        private readonly IWholeChromatogramLoader _productTicLoader;
        private readonly IWholeChromatogramLoader<int> _productExperimentTicLoader;
        private readonly IWholeChromatogramLoader<(int, MzRange)> _productExperimentEicLoader;
        private readonly IWholeChromatogramLoader<(double, double)> _eicLoader;
        private readonly IWholeChromatogramLoader<(MzRange, MzRange)> _productEicLoader;
        private readonly bool? _isNominalMass;

        public LoadChromatogramsUsecase(RawSpectra rawSpectra, ChromatogramRange chromatogramRange, PeakPickBaseParameter parameter, IonMode ionMode, ObservableCollection<ChromatogramPeakFeatureModel> peaks, bool? isNominalMass = null)
        {
            _ticLoader = new TicLoader(rawSpectra, chromatogramRange, parameter);
            _bpcLoader = new BpcLoader(rawSpectra, chromatogramRange, parameter);
            _isNominalMass = isNominalMass;
            _eicLoader = new EicLoader(rawSpectra, parameter, ionMode, chromatogramRange);
            _productTicLoader = new MS2TicLoader(rawSpectra, chromatogramRange, parameter);
            _productEicLoader = new ProductIonChromatogramLoader(rawSpectra, ionMode, chromatogramRange);
            _productExperimentTicLoader = new MS2TicLoader(rawSpectra, chromatogramRange, parameter);
            _productExperimentEicLoader = new ProductIonChromatogramLoader(rawSpectra, ionMode, chromatogramRange);
            _peaks = peaks;
            _rawSpectra = rawSpectra;
            _peakPickParameter = parameter;
        }

        public bool InsertTic {
            get => _insertTic;
            set => SetProperty(ref _insertTic, value);
        }
        private bool _insertTic;
        public bool InsertBpc {
            get => _insertBpc;
            set => SetProperty(ref _insertBpc, value);
        }
        private bool _insertBpc;

        public bool InsertHighestEic {
            get => _insertHighestEic;
            set => SetProperty(ref _insertHighestEic, value);
        }
        private bool _insertHighestEic;

        public bool InsertMS2Tic {
            get => _insertMS2Tic;
            set => SetProperty(ref _insertMS2Tic, value);
        }
        private bool _insertMS2Tic;

        public ChromatogramsModel LoadMS2Tic() {
            var displayChromatogram = _productTicLoader.LoadChromatogram();
            displayChromatogram.Name = $"Total ion chromatogram, MS2";
            return new ChromatogramsModel(string.Empty, displayChromatogram, displayChromatogram.Name, "Time", "Abundance");
        }

        public ChromatogramsModel LoadMS2Tic(int experimentID) {
            var displayChromatogram = _productExperimentTicLoader.LoadChromatogram(experimentID);
            displayChromatogram.Name = $"Total ion chromatogram, ExperimentID: {experimentID}";
            return new ChromatogramsModel(string.Empty, displayChromatogram, displayChromatogram.Name, "Time", "Abundance");
        }

        public ChromatogramsModel LoadMS2Eic(MzRange product) {
            var range = MzRange.FromRange(0d, 1e10);
            var displayChromatogram = _productEicLoader.LoadChromatogram((range, product));
            displayChromatogram.Name = $"Fragment ion: {product.Mz:F5}±{Math.Round(product.Tolerance, 5)}";
            return new ChromatogramsModel(string.Empty, displayChromatogram, displayChromatogram.Name, "Time", "Abundance");
        }

        public ChromatogramsModel LoadMS2Eic(int experimentID, MzRange product) {
            var displayChromatogram = _productExperimentEicLoader.LoadChromatogram((experimentID, product));
            displayChromatogram.Name = $"ExperimentID: {experimentID}, fragment ion: {product.Mz:F5}±{Math.Round(product.Tolerance, 5)}";
            return new ChromatogramsModel(string.Empty, displayChromatogram, displayChromatogram.Name, "Time", "Abundance");
        }

        public ChromatogramsModel LoadMS2Eic(MzRange precursor, MzRange product) {
            var displayChromatogram = _productEicLoader.LoadChromatogram((precursor, product));
            displayChromatogram.Name = $"Precursor m/z: {precursor.Mz:F5}±{Math.Round(precursor.Tolerance, 5)}";
            if (product.Tolerance < 10000) {
                displayChromatogram.Name += $" fragment ion: {product.Mz:F5}±{Math.Round(product.Tolerance, 5)}";
            }
            return new ChromatogramsModel(string.Empty, displayChromatogram, displayChromatogram.Name, "Time", "Abundance");
        }

        public ChromatogramsModel LoadTic() {
            var displayChromatogram = _ticLoader.LoadChromatogram();
            displayChromatogram.Name = "Total ion chromatoram";
            return new ChromatogramsModel(string.Empty, displayChromatogram, displayChromatogram.Name, "Time", "Abundance");
        }

        public ChromatogramsModel LoadEic(MzRange mzRange) {
            var displayChromatogram = _eicLoader.LoadChromatogram((mzRange.Mz, mzRange.Tolerance));
            displayChromatogram.Name = $"m/z: {mzRange.Mz:F5}±{Math.Round(mzRange.Tolerance, 5)}";
            if (_isNominalMass == true) {
                var mass = MassDisplayFormat.Format(mzRange.Mz, _isNominalMass, "F5");
                displayChromatogram.DisplayName = $"m/z: {mass}±{Math.Round(mzRange.Tolerance, 5)}";
            }
            return new ChromatogramsModel(string.Empty, displayChromatogram, displayChromatogram.DisplayName, "Time", "Abundance");
        }

        public ChromatogramsModel Load(List<PeakFeatureSearchValue> displayEICs) {
            var builder = new ChromatogramsBuilder(_ticLoader, _bpcLoader, _eicLoader, _peaks, _peakPickParameter, _isNominalMass);
            if (InsertTic) {
                builder.AddTic();
            }
            if (InsertBpc) {
                builder.AddBpc();
            }
            if (InsertHighestEic) {
                builder.AddHighestEic();
            }
            if (InsertMS2Tic) {
                builder.AddMS2Tic(_productTicLoader);
                var counter = 0;
                foreach (var (level, ID) in _rawSpectra.ExperimentIDs) {
                    if (level == 2) {
                        builder.AddMS2Tic(_productExperimentTicLoader, ID, ChartBrushes.GetChartBrush(counter++));
                    }
                }
            }
            if (!displayEICs.IsEmptyOrNull()) {
                builder.AddEics(displayEICs);
            }
            builder.Build();
            return builder.ChromatogramsModel!;
        }

        class ChromatogramsBuilder {
            private readonly List<DisplayChromatogram> _displayChroms;
            private readonly List<string> _contents;
            private readonly IWholeChromatogramLoader _ticLoader;
            private readonly IWholeChromatogramLoader _bpcLoader;
            private readonly IWholeChromatogramLoader<(double, double)> _eicLoader;
            private readonly IReadOnlyList<ChromatogramPeakFeatureModel> _peaks;
            private readonly PeakPickBaseParameter _peakPickParameter;
            private readonly bool? _isNominalMass;

            public ChromatogramsBuilder(IWholeChromatogramLoader ticLoader, IWholeChromatogramLoader bpcLoader, IWholeChromatogramLoader<(double, double)> eicLoader, IReadOnlyList<ChromatogramPeakFeatureModel> peaks, PeakPickBaseParameter peakPickParameter, bool? isNominalMass)
            {
                _displayChroms = new List<DisplayChromatogram>();
                _contents = new List<string>();
                _ticLoader = ticLoader;
                _bpcLoader = bpcLoader;
                _eicLoader = eicLoader;
                _peaks = peaks;
                _peakPickParameter = peakPickParameter;
                _isNominalMass = isNominalMass;
            }

            public ChromatogramsModel? ChromatogramsModel { get; private set; }

            public void AddTic() {
                var tic = _ticLoader.LoadChromatogram();
                var pen = tic.LinePen = new Pen(Brushes.Black, 1.0);
                pen.Freeze();
                tic.Name = "TIC";
                _displayChroms.Add(tic);
                _contents.Add("TIC");
            }

            public void AddBpc() {
                var bpc = _bpcLoader.LoadChromatogram();
                var pen = bpc.LinePen = new Pen(Brushes.Red, 1.0);
                pen.Freeze();
                bpc.Name = "BPC";
                _displayChroms.Add(bpc);
                _contents.Add("BPC");
            }

            public void AddHighestEic() {
                var maxPeakMz = _peaks.DefaultIfEmpty().Argmax(peak => peak?.Intensity ?? -1d)?.Mass;
                if (maxPeakMz is null) {
                    return;
                }
                var eic = _eicLoader.LoadChromatogram((maxPeakMz.Value, _peakPickParameter.CentroidMs1Tolerance));
                var pen = eic.LinePen = new Pen(Brushes.Blue, 1.0);
                pen.Freeze();
                eic.Name = "EIC of m/z " + Math.Round(maxPeakMz.Value, 5).ToString();
                if (_isNominalMass == true) {
                    eic.DisplayName = "EIC of m/z " + MassDisplayFormat.Format(maxPeakMz.Value, _isNominalMass, "F5");
                }
                _displayChroms.Add(eic);
                _contents.Add("most abundant ion's EIC");
            }

            public void AddMS2Tic(IWholeChromatogramLoader productTicLoader) {
                var tic = productTicLoader.LoadChromatogram();
                var pen = tic.LinePen = new Pen(Brushes.DarkGray, 1.0);
                pen.Freeze();
                tic.Name = "MS2 TIC";
                _displayChroms.Add(tic);
                _contents.Add("MS2 TIC");
            }

            public void AddMS2Tic(IWholeChromatogramLoader<int> productTicLoader, int experimentID, Brush? brush = null) {
                var tic = productTicLoader.LoadChromatogram(experimentID);
                var pen = tic.LinePen = new Pen(brush ?? Brushes.Cyan, 1.0);
                pen.Freeze();
                tic.Name = $"MS2 TIC of experiment {experimentID}";
                _displayChroms.Add(tic);
                _contents.Add($"MS2 TIC of experiment {experimentID}");
            }

            public void AddEics(List<PeakFeatureSearchValue> displayEICs) {
                var counter = 0;
                foreach (var set in displayEICs) {
                    var eic = _eicLoader.LoadChromatogram((set.Mass, set.MassTolerance));
                    var prefix = string.IsNullOrEmpty(set.Title) ? string.Empty : set.Title + "; ";
                    eic.Name = $"{prefix}[{Math.Round(set.Mass - set.MassTolerance, 4)}-{Math.Round(set.Mass + set.MassTolerance, 4)}]";
                    if (_isNominalMass == true) {
                        var low = MassDisplayFormat.Format(set.Mass - set.MassTolerance, true, "F4");
                        var high = MassDisplayFormat.Format(set.Mass + set.MassTolerance, true, "F4");
                        eic.DisplayName = $"{prefix}[{low}-{high}]";
                    }
                    var pen = eic.LinePen = new Pen(ChartBrushes.GetChartBrush(counter), 1.0);
                    pen.Freeze();
                    counter++;
                    _displayChroms.Add(eic);
                }
                if (counter == 1) {
                    _contents.Add("selected EIC");
                }
                else if (counter > 1) {
                    _contents.Add("selected EICs");
                }
            }

            private string BuildTitle() {
                string title = string.Empty;
                if (_contents.Count == 1) {
                    title = _contents.First();
                }
                else if (_contents.Count > 1) {
                    title = $"{string.Join(", ", _contents.Take(_contents.Count - 1))} and {_contents.Last()}";
                }
                return title;
            }

            public void Build() {
                string title = BuildTitle();
                ChromatogramsModel = new ChromatogramsModel(title, _displayChroms, title, "Retention time [min]", "Absolute ion abundance");
            }
        }
    }
}
