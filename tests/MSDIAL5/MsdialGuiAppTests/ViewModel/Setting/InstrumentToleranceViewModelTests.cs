using CompMs.App.Msdial.Model.Setting;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using System;
using System.Globalization;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

[TestClass]
public class InstrumentToleranceViewModelTests
{
    [TestMethod]
    public void NotChosenHasTheDefaultsAndTheListIsShort() {
        var parameter = new PeakPickBaseParameter();
        CollectionAssert.AreEqual(
            new[] { ("Not chosen", parameter.CentroidMs1Tolerance, parameter.CentroidMs2Tolerance), ("Q-TOF", .01f, .025f), ("Orbitrap or FT-ICR", .005f, .01f) },
            Array.ConvertAll([.. InstrumentTolerance.All], instrument => (instrument.Name, instrument.Ms1, instrument.Ms2)));
    }

    [TestMethod]
    public void NothingChangesUntilAnInstrumentIsChosen() {
        var (ms1, ms2, instrument) = Create("0.010", "25");
        Assert.AreSame(InstrumentTolerance.NotChosen, instrument.Instrument.Value);
        Assert.AreEqual(("0.010", "25"), (ms1.Value, ms2.Value));
        Assert.AreEqual((string.Empty, false), (instrument.Message.Value, instrument.HasKeptValue.Value));
    }

    [TestMethod]
    public void AnInstrumentFillsTheDefaultsAndGoesBackToThem() {
        var (ms1, ms2, instrument) = Create("0.01", "0.025");
        instrument.Instrument.Value = InstrumentTolerance.OrbitrapOrFtIcr;
        Assert.AreEqual(("0.005", "0.01"), (ms1.Value, ms2.Value));
        Assert.AreEqual("Filled in below: MS1 tolerance 0.005, MS2 tolerance 0.01.", instrument.Message.Value);
        instrument.Instrument.Value = InstrumentTolerance.QTof;
        Assert.AreEqual(("0.01", "0.025"), (ms1.Value, ms2.Value));
        instrument.Instrument.Value = InstrumentTolerance.OrbitrapOrFtIcr;
        instrument.Instrument.Value = InstrumentTolerance.NotChosen;
        Assert.AreEqual(("0.01", "0.025"), (ms1.Value, ms2.Value));
        Assert.AreEqual(string.Empty, instrument.Message.Value);
    }

    [TestMethod]
    public void ATypedValueIsKeptAndThePageSaysSo() {
        var (ms1, ms2, instrument) = Create("0.02", "0.025");
        instrument.Instrument.Value = InstrumentTolerance.OrbitrapOrFtIcr;
        Assert.AreEqual(("0.02", "0.01"), (ms1.Value, ms2.Value));
        Assert.AreEqual("Kept as it was: MS1 tolerance 0.02. For this instrument: MS1 tolerance 0.005.", instrument.Message.Value);
        Assert.IsTrue(instrument.HasKeptValue.Value && instrument.ReplaceCommand.CanExecute());

        instrument.Instrument.Value = InstrumentTolerance.NotChosen;
        Assert.AreEqual(("0.02", "0.025"), (ms1.Value, ms2.Value), "Only what was filled in goes back.");

        instrument.Instrument.Value = InstrumentTolerance.OrbitrapOrFtIcr;
        instrument.ReplaceCommand.Execute();
        Assert.AreEqual(("0.005", "0.01"), (ms1.Value, ms2.Value));
        Assert.IsFalse(instrument.HasKeptValue.Value || instrument.ReplaceCommand.CanExecute());
    }

    [TestMethod]
    public void AValueTypedAfterTheChoiceStaysWhenTheChoiceChanges() {
        var (ms1, ms2, instrument) = Create("0.01", "0.025");
        instrument.Instrument.Value = InstrumentTolerance.OrbitrapOrFtIcr;
        ms2.Value = "0.02";
        Assert.AreEqual("Kept as it was: MS2 tolerance 0.02. For this instrument: MS2 tolerance 0.01.", instrument.Message.Value);
        instrument.Instrument.Value = InstrumentTolerance.QTof;
        Assert.AreEqual(("0.01", "0.02"), (ms1.Value, ms2.Value));
    }

    [TestMethod]
    public void ATextThatIsNoNumberIsKeptAndCanBeReplaced() {
        var (ms1, ms2, instrument) = Create("wide", "0.025");
        instrument.Instrument.Value = InstrumentTolerance.OrbitrapOrFtIcr;
        Assert.AreEqual(("wide", "0.01"), (ms1.Value, ms2.Value));
        Assert.IsTrue(instrument.HasKeptValue.Value);
        instrument.ReplaceCommand.Execute();
        Assert.AreEqual("0.005", ms1.Value);
    }

    /// <summary>The boxes read and show numbers in the format of the computer.</summary>
    [TestMethod]
    public void TheNumbersAreWrittenAsTheBoxesReadThem() {
        var culture = CultureInfo.CurrentCulture;
        try {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var (ms1, ms2, instrument) = Create("0,01", "0,025");
            instrument.Instrument.Value = InstrumentTolerance.OrbitrapOrFtIcr;
            Assert.AreEqual(("0,005", "0,01"), (ms1.Value, ms2.Value));
        }
        finally {
            CultureInfo.CurrentCulture = culture;
        }
    }

    private static (ReactiveProperty<string>, ReactiveProperty<string>, InstrumentToleranceViewModel) Create(string ms1, string ms2) {
        var (first, second) = (new ReactiveProperty<string>(ms1), new ReactiveProperty<string>(ms2));
        return (first, second, new InstrumentToleranceViewModel(first, second));
    }
}
