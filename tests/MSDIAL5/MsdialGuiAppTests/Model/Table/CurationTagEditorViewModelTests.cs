using CompMs.App.Msdial.ViewModel.Table;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace CompMs.App.Msdial.Model.Table.Tests;

[TestClass]
public sealed class CurationTagEditorViewModelTests {
    [TestMethod]
    public void EditingStandardCustomAndAutomaticTagsKeepsSelectionAndUpdatesAnotherEditor() {
        var registry = new PeakSpotTagRegistry();
        var custom = registry.Create("Needs standard", "S");
        var peak = new PeakSpotTagCollection();
        peak.Select(PeakSpotTag.CONFIRMED, "Agent/curator/2");
        peak.Select(PeakSpotTag.LIPID_RT_CHECK_PASSED, "MsdialLipidRtCheck/1.1");
        peak.Select(custom.Tag, "Agent/curator/2");
        using var editor = new CurationTagEditorViewModel(registry);
        using var otherEditor = new CurationTagEditorViewModel(registry);

        var edits = new[] {
            (PeakSpotTag.CONFIRMED, "Human review", "H", "Confirmed", "Agent/curator/2"),
            (custom.Tag, "Standard requested", "Q", (string?)null, "Agent/curator/2"),
            (PeakSpotTag.LIPID_RT_CHECK_PASSED, "RT accepted", "\u2713", "Lipid RT check passed", "MsdialLipidRtCheck/1.1"),
        };
        foreach (var (tag, label, glyph, canonicalName, source) in edits) {
            editor.SelectedOption = editor.Options.Single(option => option.Id == tag.Id);
            otherEditor.SelectedOption = otherEditor.Options.Single(option => option.Id == tag.Id);
            var selection = editor.SelectedOption;

            editor.Label = label;
            editor.Glyph = glyph;
            Assert.IsTrue(editor.Save());

            Assert.AreSame(selection, editor.SelectedOption);
            Assert.AreEqual(label, otherEditor.SelectedOption.Label);
            Assert.AreEqual(label, otherEditor.Label);
            Assert.AreEqual(glyph, otherEditor.Glyph);
            Assert.AreEqual(canonicalName, editor.CanonicalName);
            var updated = registry.Find(tag.Id)!;
            Assert.AreEqual(tag.IsAutomatic, updated.IsAutomatic);
            Assert.IsTrue(peak.IsSelected(updated.Tag));
            Assert.AreEqual(source, peak.GetSource(updated.Tag));
        }
    }

    [TestMethod]
    public void InvalidDisplayEditsLeaveTheCurrentDefinitionInPlace() {
        var registry = new PeakSpotTagRegistry();
        using var editor = new CurationTagEditorViewModel(registry);
        editor.SelectedOption = editor.Options.Single(option => option.Id == PeakSpotTag.CONFIRMED.Id);

        editor.Label = "  ";
        Assert.IsFalse(editor.Save());

        editor.Label = "Human review";
        editor.Glyph = "AB";
        Assert.IsFalse(editor.Save());
        StringAssert.Contains(editor.ErrorMessage, "one character");
        var original = registry.Find(PeakSpotTag.CONFIRMED.Id)!;
        Assert.AreEqual("Confirmed", original.Label);
        Assert.AreEqual("+", original.Glyph);

        editor.Glyph = "  e\u0301  ";
        Assert.IsTrue(editor.Save());
        Assert.AreEqual("e\u0301", registry.Find(PeakSpotTag.CONFIRMED.Id)!.Glyph);
        Assert.AreEqual(string.Empty, editor.ErrorMessage);
    }
}
