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
        ReplaceText = changes.Select(_ => $"Use {string.Join(" and ", Kept().Select(tolerance => tolerance.For(Instrument.Value)))}").ToReadOnlyReactivePropertySlim(string.Empty).AddTo(Disposables);
        ReplaceCommand = Message.Select(message => message.Length > 0).ToReactiveCommand().WithSubscribe(Replace).AddTo(Disposables);
    }

    public IReadOnlyList<InstrumentTolerance> Instruments => InstrumentTolerance.All;

    public ReactivePropertySlim<InstrumentTolerance> Instrument { get; }

    /// <summary>Which of the two tolerances is not the one of the chosen instrument; empty when none is.</summary>
    public ReadOnlyReactivePropertySlim<string> Message { get; }

    /// <summary>What <see cref="ReplaceCommand"/> does, with the numbers.</summary>
    public ReadOnlyReactivePropertySlim<string> ReplaceText { get; }

    /// <summary>Takes the values of the chosen instrument also where there is another value.</summary>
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
        var kept = Kept().ToArray();
        if (kept.Length == 0) {
            return string.Empty;
        }
        var usual = string.Join(" and ", kept.Select(tolerance => tolerance.For(Instrument.Value)));
        return $"{string.Join(" and ", kept.Select(tolerance => tolerance.Current))}. The usual value{(kept.Length == 1 ? " for this instrument is" : "s for this instrument are")} {usual}.";
    }

    /// <summary>
    /// One of the two boxes. It is written as text, as a person does, so that also a text that is no number can be replaced.
    /// </summary>
    private sealed class Tolerance(string name, ReactiveProperty<string> box, Func<InstrumentTolerance, float> select)
    {
        private InstrumentTolerance _filled = InstrumentTolerance.NotChosen;

        /// <summary>It holds the default or what the choice before has filled in.</summary>
        public bool IsFree => Has(InstrumentTolerance.NotChosen) || Has(_filled);

        public string Current => $"{name} is {box.Value}";

        public bool Has(InstrumentTolerance instrument) =>
            !box.HasErrors && float.TryParse(box.Value, out var value) && value == select(instrument);

        public string For(InstrumentTolerance instrument) => select(instrument).ToString();

        public void Fill(InstrumentTolerance instrument) {
            _filled = instrument;
            if (!Has(instrument)) {
                box.Value = For(instrument);
            }
        }
    }
}
