using CompMs.App.Msdial.Model.Chart;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Information;
using CompMs.App.Msdial.Model.Loader;
using CompMs.App.Msdial.Model.Search;
using CompMs.App.Msdial.Utility;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.View.Chart;
using CompMs.App.Msdial.View.Converter;
using CompMs.App.Msdial.View.Gcms;
using CompMs.App.Msdial.View.PeakCuration;
using CompMs.App.Msdial.ViewModel.Chart;
using CompMs.App.Msdial.ViewModel.Search;
using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Interfaces;
using CompMs.Graphics.AxisManager.Generic;
using CompMs.Graphics.Chart;
using CompMs.Graphics.Core.Base;
using CompMs.Graphics.Design;
using CompMs.Graphics.UI;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Export;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace MsdialGuiAppTests.ViewModel.Gcms;

[TestClass]
public sealed class GcmsMassPresentationTests
{
    [DataTestMethod]
    [DataRow(73.04, "73")]
    [DataRow(73.05, "73")]
    [DataRow(73.15, "73.2")]
    [DataRow(73.96, "74")]
    [DataRow(-0.04, "0")]
    public void NominalMassUsesAtMostOneDecimalWithMidpointToEvenAndNoNegativeZero(double mass, string expected) {
        var bits = BitConverter.DoubleToInt64Bits(mass);
        Assert.AreEqual(expected, MassDisplayFormat.Format(mass, true, "F5", CultureInfo.InvariantCulture));
        Assert.AreEqual(bits, BitConverter.DoubleToInt64Bits(mass));
    }

    [TestMethod]
    public void NominalMassRespectsSuppliedCulture() {
        var de = CultureInfo.GetCultureInfo("de-DE");
        Assert.AreEqual("73,2", MassDisplayFormat.Format(73.15, true, "F5", de));
    }

    [TestMethod]
    public void AccurateAndUnknownOwnersKeepTheSpecifiedPrecision() {
        foreach (bool? nominal in new bool?[] { false, null }) {
            Assert.AreEqual("73.04321", MassDisplayFormat.Format(73.04321, nominal, "F5", CultureInfo.InvariantCulture));
        }
    }

    [STATestMethod]
    public void IndependentViewsCannotChangeEachOthersResolution() {
        var nominal = new StackPanel();
        var accurate = new StackPanel();
        var nominalChild = new TextBlock();
        var accurateChild = new TextBlock();
        nominal.Children.Add(nominalChild);
        accurate.Children.Add(accurateChild);
        MassPresentation.SetIsNominal(nominal, true);
        MassPresentation.SetIsNominal(accurate, false);
        Assert.AreEqual(true, MassPresentation.GetIsNominal(nominalChild));
        Assert.AreEqual(false, MassPresentation.GetIsNominal(accurateChild));
        MassPresentation.SetIsNominal(accurate, true);
        Assert.AreEqual(true, MassPresentation.GetIsNominal(nominalChild));
    }

    [STATestMethod]
    public void MassBindingUpdatesRenderedTextHandlesPrefixAndNullAndNeverWritesRoundingToSource() {
        var view = (StackPanel)XamlReader.Parse("""
            <StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                        xmlns:mass="clr-namespace:CompMs.App.Msdial.View.Converter;assembly=MSDIAL">
                <TextBlock Text="{mass:MassBinding Mass, Format=F5, Prefix='m/z: '}"/>
                <TextBox Text="{mass:MassBinding Mass, Format=F4}" IsReadOnly="True"/>
                <TextBlock Text="{mass:MassBinding NullableMass, Format=F4, Prefix='m/z: '}"/>
            </StackPanel>
            """);
        var source = new MassSource { Mass = 73.04321, NullableMass = null };
        view.DataContext = source;
        MassPresentation.SetIsNominal(view, true);
        LayoutElement(view, 300, 100);
        Assert.AreEqual("m/z: 73", ((TextBlock)view.Children[0]).Text);
        Assert.AreEqual("73", ((TextBox)view.Children[1]).Text);
        Assert.AreEqual(string.Empty, ((TextBlock)view.Children[2]).Text);
        MassPresentation.SetIsNominal(view, false);
        Assert.AreEqual("m/z: 73.04321", ((TextBlock)view.Children[0]).Text);
        Assert.AreEqual("73.0432", ((TextBox)view.Children[1]).Text);
        Assert.AreEqual(73.04321, source.Mass);
    }

    [STATestMethod]
    public void TableCellsUseOwnerPrecisionWhileTheNumericSortSourceIsUnchanged() {
        var grid = (DataGrid)XamlReader.Parse("""
            <DataGrid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      xmlns:mass="clr-namespace:CompMs.App.Msdial.View.Converter;assembly=MSDIAL"
                      AutoGenerateColumns="False" CanUserAddRows="False">
                <DataGrid.Columns>
                    <DataGridTextColumn Header="Mass" Binding="{mass:MassBinding Mass, Format=F5}" SortMemberPath="Mass"/>
                </DataGrid.Columns>
            </DataGrid>
            """);
        var source = new MassSource { Mass = 73.04321 };
        grid.ItemsSource = new[] { source };
        MassPresentation.SetIsNominal(grid, true);
        LayoutElement(grid, 300, 150);
        var text = (TextBlock)grid.Columns[0].GetCellContent(source);
        Assert.AreEqual("73", text.Text);
        MassPresentation.SetIsNominal(grid, false);
        Assert.AreEqual("73.04321", text.Text);
        Assert.AreEqual(73.04321, source.Mass);
        Assert.AreEqual("Mass", grid.Columns[0].SortMemberPath);
    }

    [TestMethod]
    public void ThePeakTableShowsTheQuantMassAsTheAlignmentTableDoes() {
        RunWithAppResources((_, _) => {
            var view = new GcmsAnalysisPeakTableView { DataContext = new { IsNominalMass = (bool?)false } };
            WithOffscreenWindow(view, window => {
                var grid = Descendants<DataGrid>(view).Single();
                var row = new { QuantifiedChromatogramPeak = new { PeakFeature = new BaseChromatogramPeakFeature { Mass = 73.04321d } } };
                grid.ItemsSource = new[] { row };
                window.UpdateLayout();
                var column = grid.Columns.Single(c => Equals(c.Header, "Quant mass"));
                Assert.AreEqual("73.0432", ((TextBlock)column.GetCellContent(row)).Text);
                Assert.AreEqual("QuantifiedChromatogramPeak.PeakFeature.Mass", column.SortMemberPath);
                Assert.AreEqual(73.04321d, column.OnCopyingCellClipboardContent(row), "copying keeps the full value");

                view.DataContext = new { IsNominalMass = (bool?)true };
                window.UpdateLayout();
                Assert.AreEqual("73", ((TextBlock)column.GetCellContent(row)).Text);
                Assert.AreEqual(73.04321d, column.OnCopyingCellClipboardContent(row), "copying keeps the full value");
            });
        });
    }

    [STATestMethod]
    public void PlotLabelsOnlyUseNominalFormattingWhenTheSelectedPropertyIsMass() {
        var view = (StackPanel)XamlReader.Parse("""
            <StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                        xmlns:mass="clr-namespace:CompMs.App.Msdial.View.Converter;assembly=MSDIAL"
                        xmlns:chart="clr-namespace:CompMs.Graphics.Chart;assembly=ChartDrawing">
                <chart:Annotator Format="{mass:MassLabelFormat Accurate=N5, Property=LabelProperty}"/>
            </StackPanel>
            """);
        MassPresentation.SetIsNominal(view, true);
        var annotator = (Annotator)view.Children[0];
        foreach (var property in new[] { "Mass", "RT", "MassCenter", "Name", "QuantMass", "RI" }) {
            view.DataContext = new { LabelProperty = property };
            LayoutElement(view, 300, 100);
            Assert.AreEqual(property is "Mass" or "MassCenter" or "QuantMass" ? "0.#" : "N5", annotator.Format);
        }
    }

    [TestMethod]
    public void CompiledPeakAndSpectrumInfoTemplatesResolvePrefixedPathsAndFollowOwnerResolution() {
        RunWithAppResources((appStyles, mainStyles) => {
            var spot = new AlignmentSpotProperty { MassCenter = 73.04321d };
            var peakHost = new ContentControl {
                ContentTemplate = (DataTemplate)mainStyles["PeakInfoTemplate"],
                Content = spot,
            };
            var peakFeature = new BaseChromatogramPeakFeature { Mass = 73.04321d };
            var spectrumHost = new ContentControl {
                ContentTemplate = (DataTemplate)mainStyles["SpectrumInfoTemplate"],
                Content = new { QuantifiedChromatogramPeak = new { PeakFeature = peakFeature } },
            };
            var container = new StackPanel { Children = { peakHost, spectrumHost } };
            MassPresentation.SetIsNominal(container, false);

            WithOffscreenWindow(container, window => {
                var accurateMassBox = FindLabeledTextBox(peakHost, "Accurate mass:");
                var quantMassBox = FindLabeledTextBox(spectrumHost, "Quant mass:");
                var accurateBinding = BindingOperations.GetMultiBindingExpression(accurateMassBox, TextBox.TextProperty);
                Assert.IsNotNull(accurateBinding);
                Assert.AreEqual(BindingStatus.Active, accurateBinding.Status);
                Assert.AreEqual("73.04321", accurateMassBox.Text);
                Assert.AreEqual("73.04321", quantMassBox.Text);

                MassPresentation.SetIsNominal(container, true);
                window.UpdateLayout();
                Assert.AreEqual("73", accurateMassBox.Text);
                Assert.AreEqual("73", quantMassBox.Text);
            });
        });
    }

    [TestMethod]
    public void CompiledSpectrumFeaturePlotToolTipInheritsResolutionWithoutCrashing() {
        RunWithAppResources((_, _) => {
            var view = new SpectrumFeaturePlotView();
            MassPresentation.SetIsNominal(view, true);
            var peak = new ChromatogramPeakFeatureModel(new ChromatogramPeakFeature {
                PeakFeature = new BaseChromatogramPeakFeature { Mass = 73.04321d },
            });

            WithOffscreenWindow(view, window => {
                var scatter = (ScatterControlSlim)view.FindName("peakSelector");
                scatter.SetValue(ScatterControlSlim.FocusedItemProperty, peak);
                var toolTip = (ToolTip)scatter.ToolTip!;
                toolTip.PlacementTarget = scatter;
                try {
                    toolTip.IsOpen = true;
                    toolTip.UpdateLayout();
                    Assert.AreEqual("m/z: 73", GetToolTipMassText(toolTip));

                    MassPresentation.SetIsNominal(view, false);
                    toolTip.UpdateLayout();
                    Assert.AreEqual("m/z: 73.0432", GetToolTipMassText(toolTip));
                }
                finally {
                    toolTip.IsOpen = false;
                }
            });
        });
    }

    [TestMethod]
    public void CompiledRawPurifiedViewFormatsAnnotatorsAndToolTips() {
        RunWithAppResources((_, _) => {
            using var source = new BehaviorSubject<MsSpectrum>(new MsSpectrum(new[] { new SpectrumPeak(73.04321d, 1000d) }));
            using var reference = new BehaviorSubject<MsSpectrum>(new MsSpectrum(new[] { new SpectrumPeak(73.04321d, 1000d) }));
            using var upperObs = new ObservableMsSpectrum(source, null, null);
            using var lowerObs = new ObservableMsSpectrum(reference, null, null);
            using var upper = CreateSpectrumModel(upperObs, nameof(SpectrumPeak.Mass));
            using var lower = CreateSpectrumModel(lowerObs, nameof(SpectrumPeak.Comment));
            using var rawPurifiedModel = new RawPurifiedSpectrumsModel(upper, lower);
            using var rawPurifiedVm = new RawPurifiedSpectrumsViewModel(rawPurifiedModel, new MessageBroker());

            var rawPurifiedView = new RawPurifiedView { DataContext = rawPurifiedVm };
            MassPresentation.SetIsNominal(rawPurifiedView, true);
            WithOffscreenWindow(rawPurifiedView, window => {
                var annotators = Descendants<Annotator>(rawPurifiedView).ToArray();
                Assert.AreEqual(2, annotators.Length);
                Assert.AreEqual("0.#", annotators[0].Format);
                Assert.AreEqual("N5", annotators[1].Format);

                var rawControl = Descendants<LineSpectrumControlSlim>(rawPurifiedView).First();
                rawControl.SetValue(LineSpectrumControlSlim.FocusedItemProperty, new SpectrumPeak(73.04321d, 1000d));
                var toolTip = (ToolTip)rawControl.ToolTip!;
                toolTip.PlacementTarget = rawControl;
                try {
                    toolTip.IsOpen = true;
                    toolTip.UpdateLayout();
                    var values = ((Panel)toolTip.Content).Children.OfType<TextBlock>().Select(tb => tb.Text).ToArray();
                    CollectionAssert.Contains(values, "73");

                    MassPresentation.SetIsNominal(rawPurifiedView, false);
                    window.UpdateLayout();
                    Assert.AreEqual("N5", annotators[0].Format);
                    values = ((Panel)toolTip.Content).Children.OfType<TextBlock>().Select(tb => tb.Text).ToArray();
                    CollectionAssert.Contains(values, "73.04321");
                }
                finally {
                    toolTip.IsOpen = false;
                }
            });
        });
    }

    [TestMethod]
    public void CompiledGcmsAlignmentSpotTableFormatsQuantMassAndPreservesNumericSortMemberPath() {
        RunWithAppResources((_, _) => {
            var spot = new AlignmentSpotPropertyModel(new AlignmentSpotProperty { MassCenter = 73.04321d });
            var view = new GcmsAlignmentSpotTableView {
                DataContext = new { PeakSpotsView = new[] { spot }, IsRiValid = false },
            };
            MassPresentation.SetIsNominal(view, true);

            WithOffscreenWindow(view, window => {
                var grid = (DataGrid)view.FindName("PeakSpotView");
                var quantMassColumn = (DataGridTextColumn)grid.Columns[1];
                Assert.AreEqual("MassCenter", quantMassColumn.SortMemberPath);

                var cell = (TextBlock)quantMassColumn.GetCellContent(spot);
                Assert.AreEqual("73", cell.Text);

                MassPresentation.SetIsNominal(view, false);
                window.UpdateLayout();
                Assert.AreEqual("73.0432", cell.Text);
                Assert.AreEqual(73.04321d, spot.MassCenter);
            });
        });
    }

    [TestMethod]
    public void CompiledEiChromatogramsViewRendersDisplayNameWhilePreservingRawName() {
        RunWithAppResources((_, _) => {
            var chrom = new Chromatogram(new[] { new ValuePeak(0, 1.0d, 73.04321d, 100d) }, ChromXType.RT, ChromXUnit.Min);
            var displayChrom = new DisplayChromatogram(chrom, name: "73.04", displayName: "73");
            var view = new EiChromatogramsView {
                DataContext = new {
                    DeconvolutedChromatogramsViewModel = new {
                        Value = new {
                            DisplayChromatograms = new[] { displayChrom },
                            HorizontalProperty = nameof(PeakItem.Time),
                            VerticalProperty = nameof(PeakItem.Intensity),
                        },
                    },
                },
            };

            WithOffscreenWindow(view, _ => {
                var legendTexts = Descendants<TextBlock>(view).Select(tb => tb.Text).ToArray();
                CollectionAssert.Contains(legendTexts, "73");
                Assert.AreEqual("73.04", displayChrom.Name);
            });
        });
    }

    [TestMethod]
    public void QuantMassEditorRemainsEditableAndPreservesFullPrecision() {
        const double mass = 73.04321d;
        RunWithAppResources((_, _) => {
            var source = new MassSource { Mass = mass };
            WithQuantMassEditor(source, editor => {
                Assert.IsFalse(editor.IsReadOnly);
                Assert.AreEqual(mass.ToString(CultureInfo.CurrentCulture), editor.Text);
                var editedMass = mass + 0.000001d;
                editor.Text = editedMass.ToString("R", CultureInfo.CurrentCulture);
                editor.GetBindingExpression(TextBox.TextProperty).UpdateSource();
                Assert.AreEqual(BitConverter.DoubleToInt64Bits(editedMass), BitConverter.DoubleToInt64Bits(source.Mass));
                editor.Text = mass.ToString("R", CultureInfo.CurrentCulture);
                editor.GetBindingExpression(TextBox.TextProperty).UpdateSource();
                Assert.AreEqual(BitConverter.DoubleToInt64Bits(mass), BitConverter.DoubleToInt64Bits(source.Mass));
            });
        });
    }

    [TestMethod]
    public void QuantMassEditorDoesNotRewriteHighPrecisionSourceWithoutAnEdit() {
        const double mass = 73.04321000000002d;
        RunWithAppResources((_, _) => {
            var source = new MassSource { Mass = mass };
            var originalBits = BitConverter.DoubleToInt64Bits(source.Mass);
            WithQuantMassEditor(source, editor => {
                Assert.IsFalse(editor.IsReadOnly);
                Assert.AreEqual(mass.ToString(CultureInfo.CurrentCulture), editor.Text);
                Assert.AreEqual(originalBits, BitConverter.DoubleToInt64Bits(source.Mass));
            });
        });
    }

    [TestMethod]
    public void QuantMassPointFormatsTargetAndReferenceByResolution() {
        Assert.AreEqual("73", new QuantMassPoint(73.04321d, null, nominal: true).Point);
        Assert.AreEqual(73.04d.ToString("F2", CultureInfo.CurrentCulture), new QuantMassPoint(73.04321d, null, nominal: false).Point);

        var nominalWithRef = new QuantMassPoint(73.04321d, 73.15d, nominal: true).Point;
        var expectedNominalRef = "73|ref=" + 73.2d.ToString("0.#", CultureInfo.CurrentCulture);
        Assert.AreEqual(expectedNominalRef, nominalWithRef);

        var accurateWithRef = new QuantMassPoint(73.04321d, 73.15d, nominal: false).Point;
        Assert.AreEqual($"{73.04321d:F2}|ref={73.15d:F2}", accurateWithRef);
    }

    [TestMethod]
    public void SpectrumFeaturePlotModelTitleFollowsNominalResolution() {
        var scan = new MSDecResult {
            ScanID = 4,
            ChromXs = new ChromXs(1.5d, ChromXType.RT, ChromXUnit.Min),
        };
        var qcp = new QuantifiedChromatogramPeak(
            new BaseChromatogramPeakFeature { Mass = 73.04321d, ChromXsTop = new ChromXs(1.5d, ChromXType.RT, ChromXUnit.Min) },
            new ChromatogramPeakShape(),
            1, 0, 2);
        using var feature = new Ms1BasedSpectrumFeature(new SpectrumFeature(new AnnotatedMSDecResult(scan, new MsScanMatchResultContainer()), qcp));
        var features = new Ms1BasedSpectrumFeatureCollection(new SpectrumFeatureCollection([feature.GetCurrentSpectrumFeature()]));
        var brushes = new BrushMapDataSelector<ChromatogramPeakFeatureModel>(new BrushMapData<ChromatogramPeakFeatureModel>(new ConstantBrushMapper(Brushes.Blue), "Default"));
        using var label = new ReadOnlyReactivePropertySlim<string?>(Observable.Return<string?>(null));

        using var nominalPlot = new SpectrumFeaturePlotModel(features, new ObservableCollection<ChromatogramPeakFeatureModel>(), brushes, label, isNominalMass: true);
        using var accuratePlot = new SpectrumFeaturePlotModel(features, new ObservableCollection<ChromatogramPeakFeatureModel>(), brushes, label, isNominalMass: false);
        features.SelectedSpectrum.Value = features.Items[0];

        StringAssert.EndsWith(nominalPlot.Title.Value, "Quant mass: m/z 73");
        StringAssert.EndsWith(accuratePlot.Title.Value, "Quant mass: m/z 73.04321");
    }

    [TestMethod]
    public async Task EicLoadersFormatDescriptionMassAccordingToResolution() {
        var provider = new StubDataProvider(new RawSpectrum {
            ScanNumber = 1,
            ScanStartTime = 1.0d,
            ScanPolarity = ScanPolarity.Positive,
            Spectrum = [new RawPeakElement { Mz = 73.04321d, Intensity = 100d }],
        });
        var file = new AnalysisFileBean { AnalysisFileId = 0, AnalysisFileName = "sample" };
        var peakPick = new PeakPickBaseParameter { CentroidMs1Tolerance = 0.01f, SmoothingLevel = 1 };

        IChromatogramLoader<ChromatogramPeakFeatureModel> nominalEicLoader = new EicLoader(file, provider, peakPick, IonMode.Positive, ChromXType.RT, ChromXUnit.Min, 0d, 10d, isNominalMass: true);
        IChromatogramLoader<ChromatogramPeakFeatureModel> accurateEicLoader = new EicLoader(file, provider, peakPick, IonMode.Positive, ChromXType.RT, ChromXUnit.Min, 0d, 10d, isNominalMass: false);
        var peakModel = new ChromatogramPeakFeatureModel(new ChromatogramPeakFeature {
            PeakFeature = new BaseChromatogramPeakFeature {
                Mass = 73.04321d,
                ChromXsLeft = new ChromXs(0.5d, ChromXType.RT, ChromXUnit.Min),
                ChromXsTop = new ChromXs(1.0d, ChromXType.RT, ChromXUnit.Min),
                ChromXsRight = new ChromXs(1.5d, ChromXType.RT, ChromXUnit.Min),
            },
        });

        var nominalPeakChrom = await nominalEicLoader.LoadChromatogramAsync(peakModel, CancellationToken.None);
        var accuratePeakChrom = await accurateEicLoader.LoadChromatogramAsync(peakModel, CancellationToken.None);
        StringAssert.StartsWith(nominalPeakChrom.Description, "EIC chromatogram of 73 ");
        StringAssert.StartsWith(accuratePeakChrom.Description, $"EIC chromatogram of {73.04321d:N4} ");

        IChromatogramLoader<Ms1BasedSpectrumFeature?> nominalQuantLoader = new QuantMassEicLoader(file, provider, peakPick, IonMode.Positive, ChromXType.RT, ChromXUnit.Min, 0d, 10d, isNominalMass: true);
        IChromatogramLoader<Ms1BasedSpectrumFeature?> accurateQuantLoader = new QuantMassEicLoader(file, provider, peakPick, IonMode.Positive, ChromXType.RT, ChromXUnit.Min, 0d, 10d, isNominalMass: false);
        var spectrumFeature = new Ms1BasedSpectrumFeature(new SpectrumFeature(
            new AnnotatedMSDecResult(new MSDecResult(), new MsScanMatchResultContainer()),
            new QuantifiedChromatogramPeak(peakModel.InnerModel.PeakFeature, new ChromatogramPeakShape(), 0, 0, 0)));

        var nominalQuantChrom = await nominalQuantLoader.LoadChromatogramAsync(spectrumFeature, CancellationToken.None);
        var accurateQuantChrom = await accurateQuantLoader.LoadChromatogramAsync(spectrumFeature, CancellationToken.None);
        StringAssert.StartsWith(nominalQuantChrom.Description, "EIC of 73 ");
        StringAssert.StartsWith(accurateQuantChrom.Description, $"EIC of {73.04321d:N4} ");
    }

    [TestMethod]
    public void LoadChromatogramsUsecaseFormatsDisplayNameWhileKeepingExportNameUnchanged() {
        var rawSpectra = new RawSpectra(Array.Empty<RawSpectrum>(), IonMode.Positive, AcquisitionType.DDA);
        var range = new ChromatogramRange(0d, 10d, ChromXType.RT, ChromXUnit.Min);
        var peakPick = new PeakPickBaseParameter { CentroidMs1Tolerance = 0.5f, SmoothingLevel = 1 };
        var peaks = new ObservableCollection<ChromatogramPeakFeatureModel> {
            new ChromatogramPeakFeatureModel(new ChromatogramPeakFeature {
                PeakFeature = new BaseChromatogramPeakFeature { Mass = 73.04321d, PeakHeightTop = 500d },
            }),
        };

        var nominalUsecase = new LoadChromatogramsUsecase(rawSpectra, range, peakPick, IonMode.Positive, peaks, isNominalMass: true) {
            InsertHighestEic = true,
        };
        var accurateUsecase = new LoadChromatogramsUsecase(rawSpectra, range, peakPick, IonMode.Positive, peaks, isNominalMass: false) {
            InsertHighestEic = true,
        };

        var nominalEic = nominalUsecase.LoadEic(new MzRange(73.04321d, 0.5d)).DisplayChromatograms.Single();
        var accurateEic = accurateUsecase.LoadEic(new MzRange(73.04321d, 0.5d)).DisplayChromatograms.Single();
        Assert.AreEqual(accurateEic.Name, nominalEic.Name);
        Assert.AreEqual("m/z: 73±0.5", nominalEic.DisplayName);
        Assert.AreEqual(accurateEic.Name, accurateEic.DisplayName);

        var queries = new List<PeakFeatureSearchValue> {
            new PeakFeatureSearchValue { Title = "TMS", Mass = 73.04321d, MassTolerance = 0.5d },
        };
        var nominalBatch = nominalUsecase.Load(queries).DisplayChromatograms;
        var accurateBatch = accurateUsecase.Load(queries).DisplayChromatograms;

        Assert.AreEqual(accurateBatch[0].Name, nominalBatch[0].Name);
        Assert.AreEqual("EIC of m/z 73", nominalBatch[0].DisplayName);

        Assert.AreEqual(accurateBatch[1].Name, nominalBatch[1].Name);
        Assert.AreEqual("TMS; [72.5-73.5]", nominalBatch[1].DisplayName);
        Assert.AreEqual(accurateBatch[1].Name, accurateBatch[1].DisplayName);
    }

    [TestMethod]
    public void AlignmentMs2SpectrumListHeaderFollowsNominalResolution() {
        var files = new AnalysisFileBeanModelCollection(new[] { new AnalysisFileBean { AnalysisFileId = 0, AnalysisFileName = "QC_01" } });
        var target = new ReactivePropertySlim<AlignmentSpotPropertyModel?>(new AlignmentSpotPropertyModel(new AlignmentSpotProperty {
            MasterAlignmentID = 12,
            MassCenter = 73.04321d,
        }));
        var loader = new AlignmentSpotSpectraLoader(files, new NoReferenceLoader(), new CompoundSearcherCollection([]), files);
        var hue = new ChartHueItem(nameof(SpectrumPeak.SpectrumComment), new ConstantBrushMapper(Brushes.Blue));

        using var nominalModel = CreateAlignmentSpectrumModel(target, files, loader, hue, isNominalMass: true);
        using var accurateModel = CreateAlignmentSpectrumModel(target, files, loader, hue, isNominalMass: false);
        using var nominalList = nominalModel.CreateMs2SpectrumListModel();
        using var accurateList = accurateModel.CreateMs2SpectrumListModel();

        Assert.AreEqual("Alignment spot ID 12, m/z 73", nominalList.Header.Value);
        Assert.AreEqual("Alignment spot ID 12, m/z 73.0432", accurateList.Header.Value);
    }

    [TestMethod]
    public void ChromSpotFocusFormatsNominalMassWithOneDecimalWhilePreservingFullPrecisionNavigation() {
        using var axis = new ContinuousAxisManager<double>(0d, 1000d);
        using var source = new Subject<double>();
        using var nominalFocus = new ChromSpotFocus(axis, 20d, source, "0.#", "m/z", isItalic: true);
        using var accurateFocus = new ChromSpotFocus(axis, 20d, source, "F3", "m/z", isItalic: true);
        using var nominalVm = new SpotFocusViewModel(nominalFocus);
        using var accurateVm = new SpotFocusViewModel(accurateFocus);

        source.OnNext(73.04321d);
        Assert.AreEqual("73", nominalVm.Value.Value);
        Assert.AreEqual(73.04321d.ToString("F3", CultureInfo.CurrentCulture), accurateVm.Value.Value);

        source.OnNext(73.16d);
        Assert.AreEqual(73.16d.ToString("0.#", CultureInfo.CurrentCulture), nominalVm.Value.Value);

        nominalVm.Value.Value = 73.04321d.ToString(CultureInfo.CurrentCulture);
        Assert.IsTrue(nominalVm.FocusCommand.CanExecute());
        nominalVm.FocusCommand.Execute();
        Assert.AreEqual(53.04321d, axis.Range.Minimum.Value, 1e-9);
        Assert.AreEqual(93.04321d, axis.Range.Maximum.Value, 1e-9);
    }

    [TestMethod]
    public void SampleTableViewerModelDerivesIsNominalMassFromGcmsParameter() {
        var files = new List<AnalysisFileBean>();
        var fileProperties = new FilePropertiesModel(new ProjectBaseParameter());
        var chromatograms = Observable.Return<AlignedChromatograms?>(null);

        using var nominal = new SampleTableViewerInAlignmentModelLegacy(
            chromatograms, files, new MsdialGcmsParameter { AccuracyType = AccuracyType.IsNominal }, fileProperties);
        using var accurate = new SampleTableViewerInAlignmentModelLegacy(
            chromatograms, files, new MsdialGcmsParameter { AccuracyType = AccuracyType.IsAccurate }, fileProperties);
        using var nonGcms = new SampleTableViewerInAlignmentModelLegacy(
            chromatograms, files, new ParameterBase(), fileProperties);

        Assert.AreEqual(true, nominal.IsNominalMass);
        Assert.AreEqual(false, accurate.IsNominalMass);
        Assert.IsNull(nonGcms.IsNominalMass);
    }

    private static void RunWithAppResources(Action<ResourceDictionary, ResourceDictionary> action) {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var theme = new ResourceDictionary {
                ["MainThemeColor"] = Brushes.LightBlue,
                ["SubThemeColor"] = Brushes.DarkGreen,
                ["AccentColor"] = Brushes.DeepPink,
            };
            Application.Current.Resources.MergedDictionaries.Add(theme);
            var mainStyles = new ResourceDictionary {
                Source = new Uri("pack://application:,,,/MSDIAL;component/View/MainWindowStyle.xaml"),
            };
            Application.Current.Resources.MergedDictionaries.Add(mainStyles);
            try {
                action(theme, mainStyles);
            }
            finally {
                Application.Current.Resources.MergedDictionaries.Remove(mainStyles);
                Application.Current.Resources.MergedDictionaries.Remove(theme);
            }
        });
        TestApplication.WaitForBackgroundWork();
    }

    private static void WithOffscreenWindow(FrameworkElement content, Action<Window> action) {
        var window = new Window {
            Width = 800,
            Height = 600,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            ShowActivated = false,
            Left = -10000,
            Top = -10000,
            Content = content,
        };
        try {
            window.Show();
            window.UpdateLayout();
            action(window);
        }
        finally {
            window.Close();
        }
    }

    private static void WithQuantMassEditor(MassSource source, Action<TextBox> action) {
        var view = new QuantmassBrowserView {
            DataContext = new { Spots = new[] { source } },
        };
        WithOffscreenWindow(view, _ => {
            var grid = (DataGrid)((Grid)view.Content).Children[0];
            var cell = grid.Columns[4].GetCellContent(source);
            var editor = Descendants<TextBox>(cell).Single();
            action(editor);
        });
    }

    private static TextBox FindLabeledTextBox(DependencyObject root, string label) {
        var labeled = Descendants<LabeledContent>(root).Single(c => Equals(c.PrependLabel, label));
        return Descendants<TextBox>(labeled).Single();
    }

    private static string GetToolTipMassText(ToolTip toolTip) =>
        ((Panel)toolTip.Content).Children.OfType<TextBlock>().Single(tb => tb.Text.StartsWith("m/z:", StringComparison.Ordinal)).Text;

    private static void LayoutElement(FrameworkElement element, double width, double height) {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) {
                yield return match;
            }
            foreach (var nested in Descendants<T>(child)) {
                yield return nested;
            }
        }
    }

    private static SingleSpectrumModel CreateSpectrumModel(ObservableMsSpectrum observable, string annotationLabelProperty) => new SingleSpectrumModel(
        observable,
        observable.CreateAxisPropertySelectors(new PropertySelector<SpectrumPeak, double>(peak => peak.Mass), "m/z", "m/z"),
        observable.CreateAxisPropertySelectors2(new PropertySelector<SpectrumPeak, double>(peak => peak.Intensity), "abundance"),
        new ChartHueItem(nameof(SpectrumPeak.SpectrumComment), new ConstantBrushMapper<object>(Brushes.Blue)),
        new GraphLabels("Spectrum", "m/z", "Intensity", annotationLabelProperty, nameof(SpectrumPeak.Intensity)));

    private static AlignmentMs2SpectrumModel CreateAlignmentSpectrumModel(
        IReadOnlyReactiveProperty<AlignmentSpotPropertyModel?> target,
        AnalysisFileBeanModelCollection files,
        AlignmentSpotSpectraLoader loader,
        ChartHueItem hue,
        bool? isNominalMass) => new AlignmentMs2SpectrumModel(
            target,
            Observable.Return<MsScanMatchResult?>(null),
            files,
            new PropertySelector<SpectrumPeak, double>(peak => peak.Mass),
            new PropertySelector<SpectrumPeak, double>(peak => peak.Intensity),
            hue,
            hue,
            new GraphLabels("Representative vs. Reference", "m/z", "Relative abundance", nameof(SpectrumPeak.Mass), nameof(SpectrumPeak.Intensity)),
            Observable.Never<ISpectraExporter>(),
            Observable.Never<ISpectraExporter>(),
            null,
            loader,
            isNominalMass);

    private sealed class StubDataProvider(params RawSpectrum[] spectra) : IDataProvider
    {
        private readonly ReadOnlyCollection<RawSpectrum> _spectra = new(spectra);
        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => _spectra;
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => _spectra;
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => _spectra;
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.FromResult(_spectra);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.FromResult(_spectra);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.FromResult(_spectra);
    }

    private sealed class NoReferenceLoader : IMsSpectrumLoader<MsScanMatchResult>
    {
        public IObservable<IMSScanProperty?> LoadScanAsObservable(MsScanMatchResult target) => Observable.Return<IMSScanProperty?>(null);
    }

    public sealed class MassSource {
        public double Mass { get; set; }
        public double? NullableMass { get; set; }
        public double QuantMass { get => Mass; set => Mass = value; }
    }
}
