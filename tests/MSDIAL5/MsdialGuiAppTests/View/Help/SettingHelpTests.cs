using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CompMs.App.Msdial.View.Help.Tests;

/// <summary>
/// The list of the settings that have a help mark, against the anchors of the tutorial's parameter pages. The copy of
/// those anchors is Resources/tutorial-parameter-slugs.tsv; it changes only together with the tutorial.
/// </summary>
[TestClass]
public class SettingHelpTests
{
    /// <summary>The page of the tutorial of each anchor.</summary>
    internal static IReadOnlyDictionary<string, string> TutorialPages { get; } = ReadTutorialPages();

    [TestMethod]
    public void EveryEntryLeadsToAnAnchorOfTheTutorial() {
        foreach (var topic in SettingHelp.Topics.Values) {
            Assert.IsTrue(TutorialPages.TryGetValue(topic.Slug, out var page), $"The tutorial has no anchor '{topic.Slug}'.");
            Assert.AreEqual(page, topic.Page, $"page of '{topic.Slug}'");
        }
    }

    [TestMethod]
    public void EveryEntryHasALabelAndOneSentence() {
        foreach (var topic in SettingHelp.Topics.Values) {
            StringAssert.Matches(topic.Slug, new Regex("^[a-z0-9]+(-[a-z0-9]+)*$"));
            Assert.AreNotEqual(string.Empty, topic.Label, topic.Slug);
            StringAssert.Matches(topic.Sentence, new Regex(@"^[A-Z].{10,190}\.$"), topic.Slug);
        }
    }

    [TestMethod]
    public void NoTwoMarksOfAPageHaveTheSameName() {
        // A screen reader reads only the name, so two settings with one label need two names.
        var names = SettingHelp.Topics.Values.Select(topic => $"{topic.Page}: {topic.Label.ToLowerInvariant()}").ToArray();
        CollectionAssert.AllItemsAreUnique(names);
    }

    [TestMethod]
    public void EveryPageOfTheProgramIsAPageOfTheTutorial() {
        // The start page of the reference has no anchors of settings; it says which settings a person usually needs.
        CollectionAssert.IsSubsetOf(SettingHelp.Pages.Values.Distinct().ToArray(), TutorialPages.Values.Append("index").Distinct().ToArray());
    }

    [TestMethod]
    public void TheAddressIsTheAnchorOnThePageOfTheTutorialSite() {
        Assert.AreEqual(
            "https://systemsomicslab.github.io/msdial5tutorial/parameters/peak-detection.html#minimum-peak-height",
            SettingHelp.GetAddress("peak-detection", "minimum-peak-height").AbsoluteUri);
        Assert.AreEqual(
            "https://systemsomicslab.github.io/msdial5tutorial/parameters/peak-detection.html",
            SettingHelp.GetAddress("peak-detection").AbsoluteUri);
    }

    private static Dictionary<string, string> ReadTutorialPages() {
        using var stream = typeof(SettingHelpTests).Assembly.GetManifestResourceStream("tutorial-parameter-slugs.tsv");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd()
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(line => line.Split('\t'))
            .ToDictionary(cells => cells[0], cells => cells[1]);
    }
}
