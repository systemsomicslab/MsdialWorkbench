using CompMs.App.Msdial.Model.Chart;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.CommonMVVM;
using Reactive.Bindings;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace CompMs.App.Msdial.ViewModel.Chart;

/// <summary>
/// The samples offered for the upper MS2 spectrum of an alignment spot: those with MS2 first, the representative sample
/// at their head, then those without MS2 in a group of their own.
/// </summary>
/// <remarks>
/// One item per sample is kept for the life of the list, and only its state changes with the spot. Until a spot's samples
/// are known, every sample is offered as having MS2. Where spectra are not MS2, as the EI spectra of GC-MS, the samples
/// are not split at all.
/// </remarks>
internal sealed class Ms2FileChoices : BindableBase, IDisposable
{
    public const string WithMs2Group = "MS2 acquired";
    public const string WithoutMs2Group = "No MS2";

    /// <param name="files">The samples, in the order of the analysis files.</param>
    /// <param name="selectedFile">The sample whose spectrum is drawn; <see cref="Selected"/> reads and sets it.</param>
    /// <param name="setRepresentative">Makes a sample the spot's representative; null where that is not offered.</param>
    /// <param name="splitByMs2">False where the spectra are not MS2, as in GC-MS: every sample is then offered, ungrouped.</param>
    public Ms2FileChoices(IEnumerable<AnalysisFileBeanModel> files, IReactiveProperty<AnalysisFileBeanModel?> selectedFile, Func<AnalysisFileBeanModel, Task>? setRepresentative = null, bool splitByMs2 = true) {
        if (files is null) {
            throw new ArgumentNullException(nameof(files));
        }
        _selectedFile = selectedFile ?? throw new ArgumentNullException(nameof(selectedFile));
        CanSetRepresentative = setRepresentative is not null;
        Items = files.Select((file, i) => new Ms2FileChoice(file, i, setRepresentative)).ToList();
        _byFile = Items.ToDictionary(item => item.File);
        _splitByMs2 = splitByMs2;
        var view = new ListCollectionView(Items.ToList());
        view.SortDescriptions.Add(new SortDescription(nameof(Ms2FileChoice.GroupOrder), ListSortDirection.Ascending));
        view.SortDescriptions.Add(new SortDescription(nameof(Ms2FileChoice.OrderInGroup), ListSortDirection.Ascending));
        view.IsLiveSorting = true;
        view.LiveSortingProperties.Add(nameof(Ms2FileChoice.GroupOrder));
        view.LiveSortingProperties.Add(nameof(Ms2FileChoice.OrderInGroup));
        if (splitByMs2) {
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Ms2FileChoice.Group)));
            view.IsLiveGrouping = true;
            view.LiveGroupingProperties.Add(nameof(Ms2FileChoice.Group));
        }
        View = view;
        _dispatcher = view.Dispatcher;
        _selectedFileChanged = _selectedFile.Subscribe(_ => OnPropertyChanged(nameof(Selected)));
    }

    private readonly IReactiveProperty<AnalysisFileBeanModel?> _selectedFile;
    private readonly Dictionary<AnalysisFileBeanModel, Ms2FileChoice> _byFile;
    private readonly Dispatcher _dispatcher;
    private readonly IDisposable _selectedFileChanged;
    private readonly bool _splitByMs2;
    private int _latest;
    private bool _reselectPosted;
    private bool _releasing;

    /// <summary>The sample whose spectrum is drawn, for the list's selection.</summary>
    /// <remarks>
    /// A list drops its selection when the chosen sample moves within it, as it does when the sample becomes the
    /// representative or changes group for another spot. That null is never passed on: the sample stays chosen, and the
    /// list is told to select it again once it has regrouped.
    /// </remarks>
    public Ms2FileChoice? Selected {
        get => !_releasing && _selectedFile.Value is AnalysisFileBeanModel file && _byFile.TryGetValue(file, out var choice) ? choice : null;
        set {
            if (value is null) {
                ReselectAfterRegrouping();
                return;
            }
            _selectedFile.Value = value.File;
        }
    }

    private void ReselectAfterRegrouping() {
        if (_reselectPosted) {
            return;
        }
        _reselectPosted = true;
        // Background is below DataBind, at which the view regroups live.
        _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => {
            _reselectPosted = false;
            // A list can keep the moved sample as its selection and yet draw nothing for it, as a combo box does when the
            // sample changed group: it is released and selected again, so that the list takes it as a new selection.
            _releasing = true;
            OnPropertyChanged(nameof(Selected));
            _releasing = false;
            OnPropertyChanged(nameof(Selected));
        }));
    }

    /// <summary>
    /// <see cref="Apply"/> from any thread: on the view's own thread it applies at once, from another it is applied there.
    /// A state told later wins over one told earlier that has not been applied yet.
    /// </summary>
    public void Tell(SpotMs2Acquisition? acquisition) {
        var told = Interlocked.Increment(ref _latest);
        if (_dispatcher.CheckAccess()) {
            Apply(acquisition);
            return;
        }
        _dispatcher.BeginInvoke(new Action(() => {
            if (told == Volatile.Read(ref _latest)) {
                Apply(acquisition);
            }
        }));
    }

    /// <summary>True where a sample can be made the spot's representative.</summary>
    public bool CanSetRepresentative { get; }

    /// <summary>The samples in the order of the analysis files.</summary>
    public IReadOnlyList<Ms2FileChoice> Items { get; }

    /// <summary>The samples as offered, grouped by <see cref="Ms2FileChoice.Group"/>. Use it on the thread that made this.</summary>
    public ICollectionView View { get; }

    /// <summary>
    /// Sets every sample's state for a spot. Every sample is offered as having MS2 when no spot is selected (null), and
    /// where the samples are not split by MS2. A spot whose samples all lack MS2 has them all set apart. Only a sample with
    /// MS2 is marked as the representative: without MS2 it has no spectrum to stand for the spot.
    /// </summary>
    public void Apply(SpotMs2Acquisition? acquisition) {
        var split = _splitByMs2 && acquisition is not null;
        var moved = false;
        foreach (var item in Items) {
            var id = item.File.AnalysisFileId;
            var hasMs2 = !split || acquisition!.HasMs2(id);
            moved |= item.Update(hasMs2, hasMs2 && acquisition?.RepresentativeFileId == id);
        }
        if (moved) {
            ReselectAfterRegrouping();
        }
    }

    public void Dispose() {
        _selectedFileChanged.Dispose();
    }
}

/// <summary>A sample in <see cref="Ms2FileChoices"/>.</summary>
internal sealed class Ms2FileChoice : BindableBase
{
    private readonly int _fileOrder;
    private readonly DelegateCommand _setAsRepresentative;

    public Ms2FileChoice(AnalysisFileBeanModel file, int fileOrder, Func<AnalysisFileBeanModel, Task>? setRepresentative = null) {
        File = file ?? throw new ArgumentNullException(nameof(file));
        _fileOrder = fileOrder;
        // A sample without MS2 has no spectrum to stand for the spot.
        _setAsRepresentative = new DelegateCommand(
            () => setRepresentative?.Invoke(File),
            () => setRepresentative is not null && HasMs2 && !IsRepresentative);
    }

    public AnalysisFileBeanModel File { get; }

    /// <summary>Makes this sample the selected spot's representative.</summary>
    public ICommand SetAsRepresentativeCommand => _setAsRepresentative;

    /// <summary>True when the selected spot's peak in this sample holds an MS2 scan.</summary>
    public bool HasMs2 { get; private set; } = true;

    /// <summary>True for the selected spot's representative sample.</summary>
    public bool IsRepresentative { get; private set; }

    public string Group => HasMs2 ? Ms2FileChoices.WithMs2Group : Ms2FileChoices.WithoutMs2Group;

    public int GroupOrder => HasMs2 ? 0 : 1;

    // The representative sample heads its group; the others keep the order of the analysis files.
    public int OrderInGroup => IsRepresentative ? -1 : _fileOrder;

    /// <returns>True when the sample moves in the list.</returns>
    internal bool Update(bool hasMs2, bool isRepresentative) {
        var groupChanged = HasMs2 != hasMs2;
        var orderChanged = IsRepresentative != isRepresentative;
        HasMs2 = hasMs2;
        IsRepresentative = isRepresentative;
        if (groupChanged) {
            OnPropertyChanged(nameof(HasMs2));
            OnPropertyChanged(nameof(Group));
            OnPropertyChanged(nameof(GroupOrder));
        }
        if (orderChanged) {
            OnPropertyChanged(nameof(IsRepresentative));
            OnPropertyChanged(nameof(OrderInGroup));
        }
        if (groupChanged || orderChanged) {
            _setAsRepresentative.RaiseCanExecuteChanged();
        }
        return groupChanged || orderChanged;
    }
}
