using CompMs.App.Msdial.Model.Core;
using CompMs.App.Msdial.Properties;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.App.Msdial.ViewModel.Table;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialIntegrate.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.ObjectModel;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Setting.Tests;

[TestClass]
public sealed class CurationTagDefaultsTests {
    [STATestMethod]
    public void NewlyPreparedAnalysisAndAlignmentResultsSaveWithTheProjectDefinitions() {
        var settings = SettingsUsing(new DefaultsSettingsProvider());
        var defaults = new PeakSpotTagRegistry();
        var custom = defaults.Create("Check reference", "R");
        settings.SaveCurationTagDefaults(defaults);

        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        try {
            using var broker = new MessageBroker();
            var project = CreateProject(directory, "New analysis", broker, settings);
            var dataset = project.DatasetSettingModel;
            dataset.DatasetFileSettingModel.SetFiles([Path.Combine(directory, "sample1.mzML"), Path.Combine(directory, "sample2.mzML")]);
            dataset.DatasetParameterSettingModel.Prepare();
            var method = dataset.MethodSettingModel!;
            Assert.IsTrue(method.AlignmentParameterSettingModel!.TryCommit());
            Assert.AreEqual(0, project.Datasets.Count);

            project.Parameter.CurationTags.UpdateDisplay(custom.Id, "Reference requested", "?");
            foreach (var file in method.Storage.AnalysisFiles) {
                file.SaveChromatogramPeakFeatures([new ChromatogramPeakFeature()]);
                var peak = MsdialPeakSerializer.LoadChromatogramPeakFeatures(file.PeakAreaBeanInformationFilePath).Single();
                Assert.AreEqual("Reference requested", peak.TagCollection.FindResultDefinition(custom.Id)?.Label);
            }
            var alignmentFile = method.Storage.AlignmentFiles.Single();
            var result = new AlignmentResultContainer {
                AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty> { new AlignmentSpotProperty() },
            };
            result.Save(alignmentFile);
            var spot = AlignmentResultContainer.Load(new AlignmentFileBean { FilePath = alignmentFile.FilePath }).AlignmentSpotProperties.Single();
            Assert.AreEqual("Reference requested", spot.TagCollection.FindResultDefinition(custom.Id)?.Label);
        }
        finally {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void CustomDefaultsCanBeSavedAndReadByAnotherSettingsInstance() {
        var provider = new DefaultsSettingsProvider();
        var defaults = new PeakSpotTagRegistry();
        var custom = defaults.Create("Needs a second look", "?");
        defaults.UpdateDisplay(PeakSpotTag.CONFIRMED.Id, "Reviewed", "+");

        SettingsUsing(provider).SaveCurationTagDefaults(defaults);
        var reopened = SettingsUsing(provider).LoadCurationTagDefaults();

        Assert.AreEqual("Needs a second look", reopened.Find(custom.Id)?.Label);
        Assert.AreEqual("?", reopened.Find(custom.Id)?.Glyph);
        Assert.AreEqual("Reviewed", reopened.Find(PeakSpotTag.CONFIRMED.Id)?.Label);
    }

    [TestMethod]
    public async Task CreatedProjectsKeepTheirTagDefinitionsWhenDefaultsChangeAndTheProjectReopens() {
        var provider = new DefaultsSettingsProvider();
        var settings = SettingsUsing(provider);
        var defaults = new PeakSpotTagRegistry();
        var custom = defaults.Create("Needs a second look", "?");
        settings.SaveCurationTagDefaults(defaults);

        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        try {
            using var broker = new MessageBroker();
            var project = CreateProject(directory, "First", broker, settings);
            Assert.AreEqual("Needs a second look", project.Parameter.CurationTags.Find(custom.Id)?.Label);

            using var editor = new CurationTagEditorViewModel(project.Parameter.CurationTags);
            editor.SelectedOption = editor.Options.Single(option => option.Id == custom.Id);
            editor.Label = "Project review";
            editor.Glyph = "P";
            Assert.IsTrue(editor.Save());

            editor.SelectedOption = editor.Options.Single(option => option.Id == PeakSpotTag.CONFIRMED.Id);
            editor.Label = "Reviewed";
            editor.Glyph = "Y";
            Assert.IsTrue(editor.Save());
            await project.SaveAsync();
            Assert.AreEqual("Needs a second look", settings.LoadCurationTagDefaults().Find(custom.Id)?.Label);

            defaults.UpdateDisplay(custom.Id, "Review again", "R");
            var otherUser = SettingsUsing(new DefaultsSettingsProvider());
            otherUser.SaveCurationTagDefaults(defaults);
            var newProject = CreateProject(directory, "Second", broker, otherUser);
            Assert.AreEqual("Review again", newProject.Parameter.CurationTags.Find(custom.Id)?.Label);

            using var file = File.OpenRead(project.Parameter.FilePath);
            using var streams = ZipStreamManager.OpenGet(file);
            var reopened = await ProjectModel.ReadDatasetsAsync(streams, new MsdialIntegrateSerializer(), _ => null!, directory, (_, _) => Task.FromResult<string?>(null), broker);
            Assert.AreEqual("Project review", reopened.ProjectParameter.CurationTags.Find(custom.Id)?.Label);
            Assert.AreEqual("P", reopened.ProjectParameter.CurationTags.Find(custom.Id)?.Glyph);
            var confirmed = reopened.ProjectParameter.CurationTags.Find(PeakSpotTag.CONFIRMED.Id);
            Assert.AreEqual("Reviewed", confirmed?.Label);
            Assert.AreEqual("Y", confirmed?.Glyph);
            Assert.AreEqual("Confirmed", confirmed?.CanonicalName);
        }
        finally {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void EditorPersistsNamedTagsAndKeepsStandardIdentity() {
        var provider = new DefaultsSettingsProvider();
        var settings = SettingsUsing(provider);
        var editor = new CurationTagDefaultsViewModel(settings);
        var confirmed = editor.Tags.Single(tag => tag.Id == PeakSpotTag.CONFIRMED.Id);
        confirmed.Label = "Reviewed";
        var added = editor.AddTag();

        Assert.IsFalse(editor.Save());
        Assert.AreEqual("Confirmed", settings.LoadCurationTagDefaults().Find(PeakSpotTag.CONFIRMED.Id)?.Label);

        added.Label = "Follow up";
        added.Glyph = "?";
        Assert.IsTrue(editor.Save());
        var reopened = SettingsUsing(provider).LoadCurationTagDefaults();
        var renamed = reopened.Find(PeakSpotTag.CONFIRMED.Id);
        Assert.AreEqual("Reviewed", renamed?.Label);
        Assert.AreEqual("Confirmed", renamed?.CanonicalName);
        Assert.AreEqual("?", reopened.Definitions.Single(tag => tag.Label == "Follow up").Glyph);
    }

    private static ProjectModel CreateProject(string directory, string title, IMessageBroker broker, Settings settings) {
        ProjectModel? project = null;
        var creation = new ProjectParameterSettingModel(value => project = value, broker, settings) {
            ProjectFolderPath = directory,
            ProjectTitle = title,
        };
        creation.Build();
        Assert.IsNotNull(project);
        return project;
    }

    private static Settings SettingsUsing(DefaultsSettingsProvider provider) {
        var settings = new Settings();
        settings.Providers.Add(provider);
        settings.Properties[nameof(Settings.CurationTagDefaults)].Provider = provider;
        return settings;
    }

    private sealed class DefaultsSettingsProvider : SettingsProvider {
        private object? _serializedValue;

        public DefaultsSettingsProvider() {
            Initialize(nameof(DefaultsSettingsProvider), null);
        }

        public override string ApplicationName { get; set; } = nameof(CurationTagDefaultsTests);

        public override SettingsPropertyValueCollection GetPropertyValues(SettingsContext context, SettingsPropertyCollection properties) {
            var property = properties.Cast<SettingsProperty>().Single();
            return new SettingsPropertyValueCollection {
                new SettingsPropertyValue(property) { SerializedValue = _serializedValue },
            };
        }

        public override void SetPropertyValues(SettingsContext context, SettingsPropertyValueCollection values) {
            _serializedValue = values.Cast<SettingsPropertyValue>().Single().SerializedValue;
        }
    }
}
