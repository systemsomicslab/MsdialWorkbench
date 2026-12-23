using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility;
using CompMs.CommonMVVM;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting;

/// <summary>
/// Fills the MS1 and MS2 tolerance of the data collection page with the values that fit an instrument, and changes
/// nothing else. It replaces the default and what it has filled in itself. Any other value was typed, loaded or stored;
/// that value stays, and <see cref="Message"/> says so. The choice itself is not stored.
/// </summary>
internal sealed class InstrumentToleranceViewModel : ViewModelBase
{
    private readonly Tolerance[] _tolerances;

    public InstrumentToleranceViewModel(ReactiveProperty<string> ms1Tolerance, ReactiveProperty<string> ms2Tolerance) {
        _tolerances = [
            new Tolerance("MS1 tolerance", ms1Tolerance, instrument => instrument.Ms1),
            new Tolerance("MS2 tolerance", ms2Tolerance, instrument => instrument.Ms2),
        ];
        Instrument = new ReactivePropertySlim<InstrumentTolerance>(InstrumentTolerance.NotChosen).AddTo(Disposables);
        Instrument.Skip(1).Subscribe(Fill).AddTo(Disposables);

        var changes = new[] { Instrument.ToUnit(), ms1Tolerance.ToUnit(), ms2Tolerance.ToUnit(), }.Merge();
        Message = changes.Select(_ => Describe()).ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        HasKeptValue = changes.Select(_ => Kept().Any()).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        ReplaceCommand = HasKeptValue.ToReactiveCommand().WithSubscribe(Replace).AddTo(Disposables);
    }

    public IReadOnlyList<InstrumentTolerance> Instruments => InstrumentTolerance.All;

    public ReactivePropertySlim<InstrumentTolerance> Instrument { get; }

    /// <summary>What the chosen instrument did to the two tolerances; empty when none is chosen.</summary>
    public ReadOnlyReactivePropertySlim<string> Message { get; }

    /// <summary>One of the tolerances is not the one of the chosen instrument.</summary>
    public ReadOnlyReactivePropertySlim<bool> HasKeptValue { get; }

    /// <summary>Takes the values of the chosen instrument also where another value was kept.</summary>
    public ReactiveCommand ReplaceCommand { get; }

    private bool IsChosen => Instrument.Value != InstrumentTolerance.NotChosen;

    private void Fill(InstrumentTolerance instrument) {
        foreach (var tolerance in _tolerances.Where(tolerance => tolerance.IsFree)) {
            tolerance.Fill(instrument);
        }
    }

    private void Replace() {
        foreach (var tolerance in _tolerances) {
            tolerance.Fill(Instrument.Value);
        }
    }

    private IEnumerable<Tolerance> Kept() => IsChosen ? _tolerances.Where(tolerance => !tolerance.Has(Instrument.Value)) : [];

    private string Describe() {
        if (!IsChosen) {
            return string.Empty;
        }
        var instrument = Instrument.Value;
        var kept = Kept().ToArray();
        return kept.Length == 0
            ? $"Filled in below: {string.Join(", ", _tolerances.Select(tolerance => tolerance.For(instrument)))}."
            : $"Kept as it was: {string.Join(", ", kept.Select(tolerance => tolerance.Current))}. For this instrument: {string.Join(", ", kept.Select(tolerance => tolerance.For(instrument)))}.";
    }

    /// <summary>
    /// One of the two boxes. It is written as text, as a person does, so that also a text that is no number can be replaced.
    /// </summary>
    private sealed class Tolerance(string name, ReactiveProperty<string> box, Func<InstrumentTolerance, float> select)
    {
        private InstrumentTolerance _filled = InstrumentTolerance.NotChosen;

        /// <summary>It holds the default or what the choice before has filled in.</summary>
        public bool IsFree => Has(InstrumentTolerance.NotChosen) || Has(_filled);

        public string Current => $"{name} {box.Value}";

        public bool Has(InstrumentTolerance instrument) =>
            !box.HasErrors && float.TryParse(box.Value, out var value) && value == select(instrument);

        public string For(InstrumentTolerance instrument) => $"{name} {select(instrument)}";

        public void Fill(InstrumentTolerance instrument) {
            _filled = instrument;
            if (!Has(instrument)) {
                box.Value = select(instrument).ToString();
            }
        }
    }
}
