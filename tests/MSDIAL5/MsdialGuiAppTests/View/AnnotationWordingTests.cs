using CompMs.App.Msdial.View.Help;
using CompMs.App.Msdial.View.Setting;
using CompMs.Graphics.UI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Text;
using System.Text.RegularExpressions;

namespace CompMs.App.Msdial.View.Tests;

/// <summary>
/// Omics gives annotations: an identification is a structure that was solved completely. So the program says "annotation"
/// to its users. Names that other programs read, and names in the code, are as before.
/// </summary>
[TestClass]
public class AnnotationWordingTests
{
    /// <summary>What a view may still say: the search of peptides is called an identification in proteomics.</summary>
    private static readonly string[] _allowedInViews = ["FASTA database and MS/MS identification setting"];

    /// <summary>What the code may still say: the name of a page of the tutorial, in the links of the help.</summary>
    private static readonly string[] _allowedInCode = ["identification"];

    [TestMethod]
    public void NoViewCallsAnAnnotationAnIdentification() {
        var allowed = _allowedInViews.Concat(SettingHelp.Topics.Keys).Where(IsAboutIdentification).OrderByDescending(text => text.Length).ToArray();
        var found = Views().SelectMany(view => view.Texts.Select(text => allowed.Aggregate(text, (rest, part) => rest.Replace(part, string.Empty))).Where(IsAboutIdentification).Select(text => $"{view.Name}: {text}"));
        Assert.AreEqual(string.Empty, string.Join(Environment.NewLine, found));
    }

    /// <summary>The search of the test before finds the texts of a view wherever they are written.</summary>
    [DataTestMethod]
    [DataRow("Reanalysis for peak annotation.")] // an element
    [DataRow("mTIC: TIC of annotated metabolites (reference matched)")] // an attribute
    [DataRow("Annotation:")] // in a dictionary of resources
    [DataRow("FASTA database and MS/MS identification setting")]
    [DataRow("Progress of each step: peak detection, annotation, and alignment")] // in the library of the controls
    public void TheTextsOfTheViewsAreFound(string text) => Assert.IsTrue(Views().Any(view => view.Texts.Any(found => found.Contains(text))));

    [TestMethod]
    public void NoTextInTheCodeCallsAnAnnotationAnIdentification() {
        var found = TextsOfTheCode(typeof(ProjectSettingDialog).Assembly).Where(IsAboutIdentification).Distinct().ToArray();
        CollectionAssert.AreEquivalent(_allowedInCode, found, string.Join(Environment.NewLine, found));
    }

    [TestMethod]
    public void NoHelpCallsAnAnnotationAnIdentification() =>
        Assert.AreEqual(string.Empty, string.Join(Environment.NewLine, SettingHelp.Topics.Values.SelectMany(topic => new[] { topic.Label, topic.Sentence }).Where(IsAboutIdentification)));

    /// <summary>The word by itself: it is also a part of names in the code, such as IdentifySettingView.</summary>
    private static bool IsAboutIdentification(string text) => Regex.IsMatch(text, "(?<![A-Za-z])identif(y|ying|ied|ies|ications?)(?![A-Za-z])", RegexOptions.IgnoreCase);

    /// <summary>The compiled views of the program and of its library of controls, each with everything in it that can be read.</summary>
    private static IEnumerable<(string Name, string[] Texts)> Views() {
        foreach (var assembly in new[] { typeof(ProjectSettingDialog).Assembly, typeof(LabeledContent).Assembly }) {
            using var stream = assembly.GetManifestResourceStream($"{assembly.GetName().Name}.g.resources")!;
            using var resources = new ResourceReader(stream);
            foreach (var entry in resources.Cast<DictionaryEntry>().Where(entry => ((string)entry.Key).EndsWith(".baml"))) {
                using var content = new MemoryStream();
                ((Stream)entry.Value!).CopyTo(content);
                // The length of a text is written before it, and can look like its first letter.
                var texts = Regex.Matches(Encoding.UTF8.GetString(content.ToArray()), @"[\t\n\r\x20-\x7e]{2,}").Cast<Match>().Select(match => match.Value);
                yield return ((string)entry.Key, texts.SelectMany(text => new[] { text, text.Substring(1) }).ToArray());
            }
        }
    }

    /// <summary>The texts of an assembly are in its file as UTF-16, some at even and some at odd places.</summary>
    private static IEnumerable<string> TextsOfTheCode(Assembly assembly) {
        var bytes = File.ReadAllBytes(assembly.Location);
        return new[] { 0, 1 }.SelectMany(start => Regex.Matches(Encoding.Unicode.GetString(bytes, start, (bytes.Length - start) / 2 * 2), @"[\t\n\r\x20-\x7e]{2,}").Cast<Match>()).Select(match => match.Value);
    }
}
