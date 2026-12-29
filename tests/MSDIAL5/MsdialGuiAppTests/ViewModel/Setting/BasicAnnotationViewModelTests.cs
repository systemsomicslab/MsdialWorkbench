using CompMs.App.Msdial.Model.Lcms;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.ViewModel.DataObj;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

/// <summary>What the page "Annotation" shows on top, and the page with every setting below it.</summary>
[TestClass]
public class BasicAnnotationViewModelTests
{
    [DataTestMethod]
    [DataRow(MachineCategory.LCMS, TargetOmics.Metabolomics)]
    [DataRow(MachineCategory.LCMS, TargetOmics.Lipidomics)]
    [DataRow(MachineCategory.LCIMMS, TargetOmics.Metabolomics)]
    [DataRow(MachineCategory.IFMS, TargetOmics.Lipidomics)]
    [DataRow(MachineCategory.IMMS, TargetOmics.Metabolomics)]
    [DataRow(MachineCategory.IDIMS, TargetOmics.Lipidomics)]
    [DataRow(MachineCategory.IIMMS, TargetOmics.Metabolomics)]
    [DataRow(MachineCategory.GCMS, TargetOmics.Metabolomics)]
    public void ThePageIsTheSecondOneAndInTheListOnce(MachineCategory category, TargetOmics omics) {
        using var method = CreateMethod(BasicSettingTestProject.Create(category, omics));
        var annotation = method.BasicAnnotation!;
        Assert.AreSame(method.SettingViewModels[1], annotation.Page);
        Assert.AreEqual(1, method.SettingViewModels.Count(page => page is IdentifySettingViewModel or GcmsIdentificationSettingViewModel));
        Assert.AreEqual(category != MachineCategory.GCMS, annotation.Page is IdentifySettingViewModel);
        Assert.AreEqual(category == MachineCategory.GCMS, ReferenceEquals(annotation.Library, annotation.Page));
        Assert.AreEqual(category != MachineCategory.GCMS && omics == TargetOmics.Metabolomics, annotation.Library is BasicLibraryViewModel);
        Assert.AreEqual(omics == TargetOmics.Lipidomics, annotation.Library is BasicLipidViewModel);
        var hasNoLipids = omics == TargetOmics.Lipidomics && ((IdentifySettingViewModel)annotation.Page).DataBaseViewModels.Count == 0;
        Assert.AreEqual(hasNoLipids, annotation.IsExpanded, "Only a missing lipid library is added below.");
    }

    [DataTestMethod]
    [DataRow(MachineCategory.LCMS, TargetOmics.Metabolomics, "several libraries and their priority, score cut offs, mass range, retention time for scoring")]
    [DataRow(MachineCategory.LCMS, TargetOmics.Lipidomics, "another library file, several libraries and their priority, score cut offs, mass range, retention time for scoring")]
    [DataRow(MachineCategory.LCIMMS, TargetOmics.Metabolomics, "several libraries and their priority, score cut offs, mass range, retention time for scoring, collision cross section")]
    [DataRow(MachineCategory.IFMS, TargetOmics.Metabolomics, "several libraries and their priority, score cut offs, mass range")]
    [DataRow(MachineCategory.IMMS, TargetOmics.Lipidomics, "another library file, several libraries and their priority, score cut offs, mass range, collision cross section")]
    [DataRow(MachineCategory.IDIMS, TargetOmics.Metabolomics, "several libraries and their priority, score cut offs, mass range")]
    [DataRow(MachineCategory.IIMMS, TargetOmics.Metabolomics, "several libraries and their priority, score cut offs, mass range, collision cross section")]
    [DataRow(MachineCategory.GCMS, TargetOmics.Metabolomics, "score cut offs, m/z range and tolerance, use of the retention for filtering, quant masses, number of hits")]
    public void TheFoldedPartIsDescribedForTheKindOfProject(MachineCategory category, TargetOmics omics, string parts) {
        using var method = CreateMethod(BasicSettingTestProject.Create(category, omics));
        Assert.AreEqual(parts, method.BasicAnnotation!.PartsBelow);
    }

    [DataTestMethod]
    [DataRow(MachineCategory.LCMS, true)]
    [DataRow(MachineCategory.LCIMMS, true)]
    [DataRow(MachineCategory.IFMS, false)]
    [DataRow(MachineCategory.IMMS, false)]
    [DataRow(MachineCategory.IDIMS, false)]
    [DataRow(MachineCategory.IIMMS, false)]
    public void TheOnlyMethodIsShownWithItsOwnValues(MachineCategory category, bool hasRetentionTime) {
        var model = BasicSettingTestProject.Create(category);
        using var method = CreateMethod(model);
        var annotation = method.BasicAnnotation!;
        var libraries = (IdentifySettingModel)model.IdentifySettingModel!;
        Assert.IsNull(annotation.Search!.Value);

        AddSearch(libraries, "first.msp");
        var search = annotation.Search.Value!;
        var page = (IdentifySettingViewModel)annotation.Page;
        Assert.AreSame(page.AnnotatorViewModels.Single().ParameterViewModel, search.Parameter);
        Assert.AreEqual((true, hasRetentionTime), (search.HasMs2, search.HasRetentionTime));

        page.AnnotatorViewModels.Single().AnnotatorID.Value = "own name";
        Assert.AreSame(search, annotation.Search.Value, "Another name is not another method.");

        AddSearch(libraries, "second.msp");
        Assert.IsNull(annotation.Search.Value);
        Assert.IsTrue(annotation.HasSeveral!.Value);
        Assert.AreEqual((string.Empty, false), (annotation.MethodNames!.Value, annotation.IsShownTwice.Value), "The libraries are named, not their methods.");

        libraries.RemoveDataBase(libraries.DataBaseModels.First());
        Assert.IsFalse(annotation.HasSeveral.Value);
        Assert.AreSame(page.AnnotatorViewModels.Single().ParameterViewModel, annotation.Search.Value!.Parameter);

        libraries.RemoveDataBase(libraries.DataBaseModels.Single());
        Assert.IsNull(annotation.Search.Value);
        Assert.AreEqual(string.Empty, annotation.MethodNames.Value);
    }

    [TestMethod]
    public void AValueTypedOnTopIsTheOneOfTheRun() {
        var model = BasicSettingTestProject.Create(MachineCategory.LCMS);
        using var method = CreateMethod(model);
        var libraries = (IdentifySettingModel)model.IdentifySettingModel!;
        AddSearch(libraries, "library.msp");
        var rows = method.BasicAnnotation!.Search!.Value!.Parameter;
        (rows.Ms1Tolerance.Value, rows.Ms2Tolerance.Value, rows.RtTolerance.Value, rows.IsUseTimeForAnnotationFiltering.Value) = ("0.004", "0.03", "0.7", true);
        var search = ((LcmsMspAnnotatorSettingModel)libraries.AnnotatorModels.Single()).SearchParameter;
        Assert.AreEqual((0.004f, 0.03f, 0.7f, true), (search.Ms1Tolerance, search.Ms2Tolerance, search.RtTolerance, search.IsUseTimeForAnnotationFiltering));
    }

    [TestMethod]
    public void TheMethodOfATextLibraryHasNoMs2Tolerance() {
        var model = BasicSettingTestProject.Create(MachineCategory.LCMS);
        using var method = CreateMethod(model);
        AddSearch((IdentifySettingModel)model.IdentifySettingModel!, "list.txt");
        Assert.IsFalse(method.BasicAnnotation!.Search!.Value!.HasMs2);
    }

    /// <summary>One library can be searched in two ways, and a second library can have no method yet. Neither fits into the rows.</summary>
    [TestMethod]
    public void ThePartWithEverySettingOpensForMoreThanOneLibraryOrMethod() {
        var model = BasicSettingTestProject.Create(MachineCategory.LCMS);
        using var method = CreateMethod(model);
        var annotation = method.BasicAnnotation!;
        var libraries = (IdentifySettingModel)model.IdentifySettingModel!;
        var library = AddSearch(libraries, "first.msp");
        Assert.AreEqual((false, false), (annotation.HasSeveral!.Value, annotation.IsExpanded));
        libraries.AddAnnotator(library);
        Assert.AreEqual((true, true), (annotation.HasSeveral.Value, annotation.IsExpanded));
        Assert.AreEqual(string.Join(", ", libraries.AnnotatorModels.Select(annotator => annotator.AnnotatorID)), annotation.MethodNames!.Value);

        annotation.IsExpanded = false;
        libraries.RemoveAnnotator(libraries.AnnotatorModels.Last());
        Assert.AreEqual((false, false), (annotation.HasSeveral.Value, annotation.IsExpanded));
        libraries.AddDataBase().DataBasePath = "second.msp";
        Assert.AreEqual((true, true), (annotation.HasSeveral.Value, annotation.IsExpanded));
    }

    /// <summary>The run reads only the libraries that have a method.</summary>
    [TestMethod]
    public void ALibraryWithoutAMethodIsNotSearched() => WithFile(".msp", path => {
        var model = BasicSettingTestProject.Create(MachineCategory.LCMS);
        using var method = CreateMethod(model);
        var annotation = method.BasicAnnotation!;
        var libraries = (IdentifySettingModel)model.IdentifySettingModel!;
        // The page starts to look for new libraries a tenth of a second after it is made, and gives each one a method.
        Thread.Sleep(300);
        libraries.AddDataBase().DataBasePath = path;
        Assert.IsTrue(SpinWait.SpinUntil(() => libraries.AnnotatorModels.Count > 0, TimeSpan.FromSeconds(10)));
        Assert.IsFalse(SpinWait.SpinUntil(() => annotation.IsNotSearched!.Value, TimeSpan.FromSeconds(1)));
        Assert.IsFalse(annotation.IsExpanded);
        libraries.RemoveAnnotator(libraries.AnnotatorModels.Single());
        Assert.IsTrue(SpinWait.SpinUntil(() => annotation.IsNotSearched!.Value, TimeSpan.FromSeconds(10)));
        // The page opens the settings after it has changed the value, on another thread than the one of this test.
        Assert.IsTrue(SpinWait.SpinUntil(() => annotation.IsExpanded, TimeSpan.FromSeconds(10)));
        libraries.AddAnnotator(libraries.DataBaseModels.Single());
        Assert.IsTrue(SpinWait.SpinUntil(() => !annotation.IsNotSearched!.Value, TimeSpan.FromSeconds(10)));
    });

    [TestMethod]
    public void AWrongToleranceIsAnsweredWithANumber() {
        using var search = new MsRefSearchParameterBaseViewModel(new());
        foreach (var (box, number) in new[] { (search.Ms1Tolerance, "0.01"), (search.Ms2Tolerance, "0.05"), (search.RtTolerance, "0.5"), (search.RiTolerance, "20") }) {
            box.Value = "wide";
            Assert.AreEqual($"Type a number, for example {number}.", box.GetErrors(nameof(box.Value)).Cast<string>().Single());
            box.Value = number;
            Assert.IsFalse(box.HasErrors, "The example is a value that the box takes.");
        }
        search.Ms1Tolerance.Value = "0";
        Assert.AreEqual("Type a number larger than 0.", search.Ms1Tolerance.GetErrors(null).Cast<string>().Single());
    }

    [TestMethod]
    public void AnErrorOnTopAndAnErrorBelowAreToldApart() => WithFile(".msp", path => {
        var model = BasicSettingTestProject.Create(MachineCategory.LCMS);
        using var method = CreateMethod(model);
        var annotation = method.BasicAnnotation!;
        AddSearch((IdentifySettingModel)model.IdentifySettingModel!, path);
        (bool, bool) Errors() => (annotation.ObserveHasErrors.Value, annotation.HasErrorBelow.Value);
        Assert.AreEqual((false, false), Errors());
        var parameter = annotation.Search!.Value!.Parameter;
        foreach (var box in new[] { parameter.Ms1Tolerance, parameter.Ms2Tolerance, parameter.RtTolerance }) {
            var before = box.Value;
            box.Value = "wide";
            Assert.AreEqual((true, false), Errors());
            Assert.IsTrue(method.ObserveHasErrors.Value);
            box.Value = before;
            Assert.AreEqual((false, false), Errors());
        }
        parameter.MassRangeEnd.Value = "high";
        Assert.AreEqual((true, true), Errors());
        parameter.Ms1Tolerance.Value = "wide";
        Assert.AreEqual((true, false), Errors(), "The one on top is corrected first.");
        parameter.Ms1Tolerance.Value = "0.01";
        parameter.MassRangeEnd.Value = "2000";
        Assert.AreEqual((false, false), Errors());

        var row = (BasicLibraryViewModel)annotation.Library;
        row.Library.Value!.DataBasePath.Value = "missing.msp";
        Assert.AreEqual((true, false), Errors());
    });

    /// <summary>The collision cross section is only in the part with every setting.</summary>
    [TestMethod]
    public void AnErrorOfABoxThatIsNotOnTopIsBelow() => WithFile(".msp", path => {
        var model = BasicSettingTestProject.Create(MachineCategory.IMMS);
        using var method = CreateMethod(model);
        AddSearch((IdentifySettingModel)model.IdentifySettingModel!, path);
        var annotation = method.BasicAnnotation!;
        annotation.Search!.Value!.Parameter.CcsTolerance.Value = "wide";
        Assert.AreEqual((true, true), (annotation.ObserveHasErrors.Value, annotation.HasErrorBelow.Value));
    });

    [TestMethod]
    public void GcmsWithRiNeedsTheIndexFiles() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.GCMS));
        var annotation = method.BasicAnnotation!;
        var identification = (GcmsIdentificationSettingViewModel)annotation.Library;
        Assert.IsTrue(identification.UseRI.Value);
        Assert.AreEqual((true, false), (annotation.ObserveHasErrors.Value, annotation.HasErrorBelow.Value));
        identification.UseRT.Value = true;
        Assert.AreEqual((false, false), (annotation.ObserveHasErrors.Value, annotation.HasErrorBelow.Value));
        Assert.IsFalse(method.ObserveHasErrors.Value);
    }

    [TestMethod]
    public void GcmsHasTheToleranceOfItsRetentionOnTop() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.GCMS));
        var annotation = method.BasicAnnotation!;
        var identification = (GcmsIdentificationSettingViewModel)annotation.Library;
        identification.UseRT.Value = true;
        var search = identification.SearchParameter;
        foreach (var (box, isBelow) in new[] { (search.RtTolerance, false), (search.RiTolerance, true), (search.TotalScoreCutoff, true) }) {
            var before = box.Value;
            box.Value = "wide";
            Assert.AreEqual((true, isBelow), (annotation.ObserveHasErrors.Value, annotation.HasErrorBelow.Value));
            box.Value = before;
            Assert.AreEqual((false, false), (annotation.ObserveHasErrors.Value, annotation.HasErrorBelow.Value));
        }
    }

    [TestMethod]
    public void AParameterFileFillsTheRowsOnTop() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.GCMS));
        var identification = (GcmsIdentificationSettingViewModel)method.BasicAnnotation!.Library;
        var saved = new MsdialGcmsParameter { RetentionType = RetentionType.RT };
        saved.RefSpecMatchBaseParam.MspSearchParam.RtTolerance = 0.7f;
        method.Model.IdentifySettingModel!.LoadParameter(saved);
        Assert.AreEqual((true, "0.7", false), (identification.UseRT.Value, identification.SearchParameter.RtTolerance.Value, method.ObserveHasErrors.Value));
    }

    [DataTestMethod]
    [DataRow(ProcessOption.IdentificationPlusAlignment)]
    [DataRow(ProcessOption.Alignment)]
    public void TheButtonOfTheProgramOpensThisPage(ProcessOption option) {
        foreach (var category in new[] { MachineCategory.LCMS, MachineCategory.IFMS, MachineCategory.GCMS }) {
            using var method = CreateMethod(BasicSettingTestProject.Create(category, option: option));
            Assert.AreSame(method.BasicAnnotation!.Page, method.GetIdentificationSetting());
            Assert.AreEqual(option == ProcessOption.Alignment, method.BasicAnnotation.IsReadOnly);
        }
    }

    [TestMethod]
    public void ALibraryIsChosenAndRemovedInItsRow() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.LCMS));
        var identification = method.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
        string? chosen = null;
        var broker = new MessageBroker();
        broker.Subscribe<OpenFileRequest>(request => {
            Assert.AreEqual("MSP file(*.msp)|*.msp?|Text library(*.txt)|*.txt|All(*)|*", request.Filter);
            if (chosen is not null) {
                request.Run(chosen);
            }
        });
        using var row = new BasicLibraryViewModel(identification, broker);
        Assert.AreEqual(("None", null, false, false), (row.Name.Value, row.FilePath.Value, row.IsOnlyNamed.Value, row.RemoveCommand.CanExecute()));

        row.BrowseCommand.Execute();
        Assert.AreEqual(0, identification.DataBaseViewModels.Count, "A cancelled dialog leaves no empty library, which would be an error.");
        Assert.IsFalse(identification.ObserveHasErrors.Value);

        WithFile(".msp", path => {
            chosen = path;
            row.BrowseCommand.Execute();
            Assert.AreSame(identification.DataBaseViewModels.Single(), row.Library.Value);
            Assert.AreEqual((path, DataBaseSource.Msp), (row.Library.Value!.DataBasePath.Value, row.Library.Value.DBSource.Value));
            Assert.AreEqual((Path.GetFileName(path), path, false, true), (row.Name.Value, row.FilePath.Value, row.IsOnlyNamed.Value, row.RemoveCommand.CanExecute()));
            Assert.IsFalse(row.ObserveHasErrors.Value);

            row.Library.Value.DataBasePath.Value = path + ".missing";
            Assert.AreEqual((true, false, true), (row.IsFileMissing.Value, row.IsTypeUnknown.Value, row.ObserveHasErrors.Value));
            Assert.IsTrue(method.BasicAnnotation!.ObserveHasErrors.Value);
        });
        row.RemoveCommand.Execute();
        Assert.AreEqual(0, identification.DataBaseViewModels.Count);
        Assert.AreEqual("None", row.Name.Value);
        Assert.IsFalse(row.ObserveHasErrors.Value);
    }

    /// <summary>The search settings are made for the kind of the first library, and have its name.</summary>
    [TestMethod]
    public void AnotherLibraryHasItsOwnSearchSettings() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.LCMS));
        var identification = method.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
        string? chosen = null;
        var broker = new MessageBroker();
        broker.Subscribe<OpenFileRequest>(request => request.Run(chosen!));
        using var row = new BasicLibraryViewModel(identification, broker);
        var (msp, text) = (typeof(LcmsMspAnnotatorSettingModel), typeof(LcmsTextDBAnnotatorSettingModel));
        foreach (var (extension, annotator) in new[] { (".msp", msp), (".txt", text), (".msp", msp), (".msp", msp) }) {
            WithFile(extension, path => {
                chosen = path;
                // The program makes them a moment after the library is added, but not in the first moment of the page.
                Assert.IsTrue(SpinWait.SpinUntil(() => {
                    row.BrowseCommand.Execute();
                    return SpinWait.SpinUntil(() => identification.AnnotatorViewModels.Count > 0, TimeSpan.FromSeconds(2));
                }, TimeSpan.FromSeconds(20)));
                Assert.AreEqual(path, ((DataBaseSettingViewModel)identification.DataBaseViewModels.Single()).DataBasePath.Value);
                var settings = identification.AnnotatorViewModels.Single();
                Assert.IsInstanceOfType(settings.Model, annotator);
                StringAssert.StartsWith(settings.AnnotatorID.Value, Path.GetFileNameWithoutExtension(path));
            });
        }
    }

    [DataTestMethod]
    [DataRow(".library")]
    public void ALibraryOfAnUnknownKindIsAnErrorOfTheRow(string extension) {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.LCMS));
        var identification = method.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
        var row = (BasicLibraryViewModel)method.BasicAnnotation!.Library;
        WithFile(extension, path => {
            identification.AddDataBase(path);
            Assert.AreEqual((false, true, true), (row.IsFileMissing.Value, row.IsTypeUnknown.Value, row.ObserveHasErrors.Value));
            Assert.IsTrue(method.BasicAnnotation.ObserveHasErrors.Value);
            Assert.IsTrue(SpinWait.SpinUntil(() => method.BasicAnnotation.IsExpanded, TimeSpan.FromSeconds(10)), "The kind is chosen in the part with every setting.");
            ((DataBaseSettingViewModel)identification.DataBaseViewModels.Single()).DBSource.Value = DataBaseSource.Msp;
            Assert.AreEqual((false, false), (row.IsTypeUnknown.Value, method.BasicAnnotation.ObserveHasErrors.Value));
        });
    }

    [TestMethod]
    public void MoreThanOneLibraryIsOnlyNamed() {
        var model = BasicSettingTestProject.Create(MachineCategory.LCMS);
        using var method = CreateMethod(model);
        var row = (BasicLibraryViewModel)method.BasicAnnotation!.Library;
        foreach (var name in new[] { "first.msp", "second.msp" }) {
            ((IdentifySettingModel)model.IdentifySettingModel!).AddDataBase().DataBasePath = name;
        }
        Assert.IsNull(row.Library.Value);
        Assert.AreEqual(("first, second", null, true, false), (row.Name.Value, row.FilePath.Value, row.IsOnlyNamed.Value, row.RemoveCommand.CanExecute()));
        Assert.IsTrue(row.HasSeveral.Value);
        ((IdentifySettingModel)model.IdentifySettingModel!).AddDataBase();
        Assert.AreEqual("first, second", row.Name.Value, "A library without a name is left out.");
        Assert.IsFalse(row.ObserveHasErrors.Value, "The part with every setting shows their errors.");
    }

    [TestMethod]
    public void TheLipidRowSaysWhatIsChosen() {
        var model = BasicSettingTestProject.Create(MachineCategory.LCMS, TargetOmics.Lipidomics);
        using var method = CreateMethod(model);
        var row = (BasicLipidViewModel)method.BasicAnnotation!.Library;
        var libraries = (IdentifySettingModel)model.IdentifySettingModel!;
        foreach (var library in libraries.DataBaseModels.ToArray()) {
            libraries.RemoveDataBase(library);
        }
        Assert.IsNull(row.Library.Value);
        Assert.AreEqual(("No lipid library file (LBM) is set.", "Add the file below, in \"All annotation settings\", with +."), (row.Summary.Value, row.Hint.Value));
        Assert.AreEqual((true, null, string.Empty), (row.IsSetBelow.Value, row.FilePath.Value, row.FileHint.Value));

        libraries.AddDataBase().DataBasePath = "library.lbm2";
        Assert.IsNotNull(row.Library.Value);
        Assert.AreEqual((false, "library.lbm2", "Library file: library.lbm2. Another one can be chosen below."), (row.IsSetBelow.Value, row.FilePath.Value, row.FileHint.Value));
        StringAssert.Matches(row.Summary.Value, new(@"^\d+ of \d+ classes, CH3COONH4$"));
        var numbers = row.Summary.Value.Split(' ');
        Assert.IsTrue(int.Parse(numbers[0]) > 0 && int.Parse(numbers[0]) <= int.Parse(numbers[2]), row.Summary.Value);
    }

    private static MethodSettingViewModel CreateMethod(MethodSettingModel model) => new(model, Observable.Return(true));

    /// <summary>Adds a library and its annotation method.</summary>
    private static DataBaseSettingModel AddSearch(IdentifySettingModel model, string path) {
        var library = model.AddDataBase();
        library.DataBasePath = path;
        model.AddAnnotator(library);
        return library;
    }

    private static void WithFile(string extension, Action<string> use) {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + extension);
        try {
            File.WriteAllText(path, string.Empty);
            use(path);
        }
        finally {
            File.Delete(path);
        }
    }
}
