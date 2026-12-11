using CompMs.Common;
using CompMs.Common.Utility;
using CompMs.App.MsdialConsole.Process;
using CompMs.App.MsdialConsole.Properties;
using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Invocation;
using System.Linq;
using System.Threading.Tasks;

namespace CompMs.App.MsdialConsole;
class Program {
    public static Task<int> Main(string[] args) {
        // Before anything reads a number: on a PC whose regional format uses a decimal comma, the
        // libraries, the IUPAC table and every output would otherwise be read or written with it.
        ProcessCulture.UseInvariantCulture();

        // gcms
        // args = new string[] {
        //     "gcms"
        //     , "-i"
        //     , @"D:\msdial_test\Msdial\out\GCMS"
        //     , "-o"
        //     , @"D:\msdial_test\Msdial\out\GCMS"
        //     , "-m"
        //     , @"D:\msdial_test\Msdial\out\GCMS\Msdial-GCMS-Param.txt"
        //     , "-p"
        // };

        // lcms
        //args = new string[]
        //{
        //    "lcms"
        //    , "-i"
        //    , @"E:\0_SourceCode\MsdialWorkbenchDemo\console_fastlc_demo"
        //    , "-o"
        //    , @"E:\0_SourceCode\MsdialWorkbenchDemo\console_fastlc_demo"
        //    , "-m"
        //    , @"E:\0_SourceCode\MsdialWorkbenchDemo\console_fastlc_demo\lib\msdial_console_param4lipidomics.txt"
        //    , "-p"
        //};

        // lcms csv file import
        //args = new string[]
        //{
        //    "lcms"
        //    , "-i"
        //    , @"D:\0_SourceCode\MsdialWorkbenchDemo\mzml_gnps\consoleapp_demo_csvimportfiles.csv"
        //    , "-o"
        //    , @"D:\0_SourceCode\MsdialWorkbenchDemo\mzml_gnps"
        //    , "-m"
        //    , @"D:\0_SourceCode\MsdialWorkbenchDemo\mzml_gnps\msdial_console_param4metabolomics.txt"
        //    , "-p"
        //};

        // dims
        // args = new string[]
        // {
        //     "dims"
        //     , "-i"
        //     , @"\\mtbdt\Mtb_info\data\msdial_test\MSMSALL_Positive"
        //     , "-o"
        //     , @"\\mtbdt\Mtb_info\data\msdial_test\MSMSALL_Positive"
        //     , "-m"
        //     , @"\\mtbdt\Mtb_info\data\msdial_test\MSMSALL_Positive\dims_param.txt"
        //     , "-p"
        // };

        // imms
        // args = new string[]
        // {
        //     "imms"
        //     , "-i"
        //     , @"D:\msdial_test\Msdial\out\infusion_neg_timsON_pasef_ibf"
        //     , "-o"
        //     , @"D:\msdial_test\Msdial\out\infusion_neg_timsON_pasef_ibf"
        //     , "-m"
        //     , @"D:\msdial_test\Msdial\out\infusion_neg_timsON_pasef_ibf\Msdial-imms-Param.txt"
        //     , "-p"
        // };

        // lcimms
        //args = new string[] {
        //    "lcimms"
        //    , "-i"
        //    , @"D:\msdial_test\Msdial\out\IonMobilityDemoFiles\IonMobilityDemoFiles\IBF"
        //    , "-o"
        //    , @"D:\msdial_test\Msdial\out\IonMobilityDemoFiles\IonMobilityDemoFiles\IBF"
        //    , "-m"
        //    , @"D:\msdial_test\Msdial\out\IonMobilityDemoFiles\IonMobilityDemoFiles\IBF\lcimms_param.txt"
        //    , "-p"
        //};

        // moleculer networking
        //args = new string[] {
        //    "msn"
        //    , "-i"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\data\ogawa_20240123\input_msn_neg"
        //    , "-o"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\data\ogawa_20240123\output_msn_neg"
        //    , "-m"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\data\ogawa_20240123\msn_param_20240127.txt"
        //    , "-ionmode"
        //    , "Negative"
        //    , "-overwrite"
        //    , "false"
        //};


        //args = new string[] {
        //    "msn"
        //    , "-i"
        //    , @"\\165.93.102.222\Public\MetaboBankPeakPick\ogawa_20240123\msn_msp_neg\MSMS-Public_experimentspectra-neg-VS19.msp"
        //    , "-o"
        //    , @"\\165.93.102.222\Public\MetaboBankPeakPick\ogawa_20240123\msn_msp_neg\MSMS-Public_experimentspectra-neg-VS19_v2.edge"
        //    , "-m"
        //    , @"\\165.93.102.222\Public\MetaboBankPeakPick\ogawa_20240123\msn_param_20240401.txt"
        //    , "-ionmode"
        //    , "Negative"
        //};

        //args = new string[] {
        //    "msn"
        //    , "-i"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\msn\aging_lipidome\data\brain_test_neg.msp"
        //    , "-t"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\msn\aging_lipidome\data\aging_lipidome_neg_for_model.msp"
        //    , "-o"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\msn\aging_lipidome\data\brain2model.edge"
        //    , "-m"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\msn\aging_lipidome\msn_param_for_mapping.txt"
        //    , "-ionmode"
        //    , "Negative"
        //};

        //args = new string[] {
        //    "msn"
        //    , "-i"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\msn\msp\neg\casmi2022_neg.msp"
        //    , "-t"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\msn\msp\neg\MSMS-Public_experimentspectra-neg-VS19-curated.msp"
        //    , "-o"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\msn\msp\neg\casmi2model.edge"
        //    , "-m"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\msn\msp\neg\msn_param_for_mapping.txt"
        //    , "-ionmode"
        //    , "Negative"
        //};

        //args = new string[] {
        //    "msn"
        //    , "-i"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\msn\aging_lipidome\data\aging_lipidome_neg.msp"
        //    , "-o"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\msn\aging_lipidome\data\aging_lipidome_neg.edge"
        //    , "-m"
        //    , @"E:\6_Projects\PROJECT_MsMachineLearning\msn\aging_lipidome\msn_param_20240403.txt"
        //    , "-ionmode"
        //    , "Negative"
        //};

        //MoleculerSpectrumNetworkingTest.MergeNodeFiles(@"E:\6_Projects\PROJECT_MsMachineLearning\data\MTBKS157\peakpick\neg", @"E:\6_Projects\PROJECT_MsMachineLearning\msn\cytoscape_test\node.txt");
        //MoleculerSpectrumNetworkingTest.MergeEdgeFiles(@"E:\6_Projects\PROJECT_MsMachineLearning\msn\result-2309271138", @"E:\6_Projects\PROJECT_MsMachineLearning\msn\cytoscape_test\edge.txt");
        //EadAnnotationTest.Run(
        //    @"E:\6_Projects\PAPERWORK_MSDIAL5\04_MSDIAL5_validation_eieio\LightSplash\result\annotation\pairfile.txt",
        //    @"E:\6_Projects\PAPERWORK_MSDIAL5\04_MSDIAL5_validation_eieio\LightSplash\result\annotation\annofile.txt",
        //    @"E:\6_Projects\PAPERWORK_MSDIAL5\04_MSDIAL5_validation_eieio\LightSplash\result\annotation\peaknamefile.txt",
        //    @"E:\6_Projects\PAPERWORK_MSDIAL5\04_MSDIAL5_validation_eieio\LightSplash\result\annotation\resultexport.txt");

        //EadAnnotationTest.Run(
        //    @"E:\6_Projects\PAPERWORK_MSDIAL5\04_MSDIAL5_validation_eieio\StandardMix\KE14_output\pairfile.txt",
        //    @"E:\6_Projects\PAPERWORK_MSDIAL5\04_MSDIAL5_validation_eieio\StandardMix\KE14_output\annofile.txt",
        //    @"E:\6_Projects\PAPERWORK_MSDIAL5\04_MSDIAL5_validation_eieio\StandardMix\KE14_output\peaknamefile.txt",
        //    @"E:\6_Projects\PAPERWORK_MSDIAL5\04_MSDIAL5_validation_eieio\StandardMix\KE14_output\resultexport.txt");

        //MainProcess.CreateMsp4Model(
        //    @"E:\6_Projects\PROJECT_MsMachineLearning\msn\aging_lipidome\data\aging_lipidome_neg.msp",
        //    @"E:\6_Projects\PROJECT_MsMachineLearning\msn\aging_lipidome\data\aging_lipidome_neg_filtered.edge",
        //     @"E:\6_Projects\PROJECT_MsMachineLearning\msn\aging_lipidome\data\aging_lipidome_neg_for_model.msp");

        var root = new RootCommand($"MSDIAL Console Application {MsdialBuildIdentity.DisplayVersion}");
        if (root.Options.OfType<VersionOption>().SingleOrDefault() is { } versionOption) {
            versionOption.Action = new VersionAction();
        }

        MainProcess.SetGcmsCommand(root);
        MainProcess.SetLcmsCommand(root);
        MainProcess.SetLcimmsCommand(root);
        MainProcess.SetDimsCommand(root);
        MainProcess.SetImmsCommand(root);
        MainProcess.SetMsnCommand(root);
        MainProcess.SetNormalizeCommand(root);
        MainProcess.SetEicCommand(root);
        MainProcess.SetRtCorrectionCommand(root);
        MainProcess.SetImageGenerationCommand(root);
        MainProcess.SetTemplateCommand(root);
        MainProcess.SetValidateCommand(root);
        if (root.Options.OfType<HelpOption>().SingleOrDefault() is { Action: SynchronousCommandLineAction help } helpOption) {
            helpOption.Action = new HelpWithNotesAction(help);
        }
        var parseResult = root.Parse(args);
        return MainProcess.InvokeAsync(parseResult);
    }

    internal class VersionAction : SynchronousCommandLineAction
    {
        /// <summary>
        /// The version on the first line, the commit on the second.
        /// </summary>
        /// <remarks>
        /// TWO LINES BECAUSE SOMETHING ALREADY PARSES THIS. MS-DIAL Interactive learns which build
        /// it ran by executing `--version` and matching /(?:^|\s)(\d+\.\d+(?:\.\d+)+)(?:\s|$)/,
        /// which is how "5.5.241113" reached its publication report -- and why that report said
        /// 5.5.241113 for two years: it had no knowledge of its own, only what this printed.
        ///
        /// "5.5.260915+cd5ff71c" does NOT match that pattern, because the '+' is neither whitespace
        /// nor end of input. It would have fallen through to a second launch of the executable and a
        /// looser match on the help banner -- still correct, but at the cost of a process and of the
        /// commit, which never reaches the report at all.
        ///
        /// Printing the version alone on line one satisfies the existing pattern exactly (the
        /// newline is the whitespace it wants) and the commit on line two is there for anything that
        /// reads the whole output. Nobody downstream has to change, and what they capture becomes
        /// true rather than stale.
        /// </remarks>
        public override int Invoke(ParseResult parseResult) {
            System.Console.WriteLine(MsdialBuildIdentity.DisplayVersion);
            if (MsdialBuildIdentity.IsCommitKnown) {
                System.Console.WriteLine($"commit {MsdialBuildIdentity.FullCommitId}");
            }
            return 0;
        }
    }

    /// <summary>
    /// The standard help, followed by the notes a command carries (<see cref="MainProcess.HelpNotesFor"/>).
    /// </summary>
    /// <remarks>
    /// A command without notes gets exactly the standard help.
    /// </remarks>
    internal sealed class HelpWithNotesAction : SynchronousCommandLineAction
    {
        private readonly SynchronousCommandLineAction _help;

        public HelpWithNotesAction(SynchronousCommandLineAction help) {
            _help = help;
        }

        // As the standard help does: "lcms --help" must not fail on the required options it leaves out.
        public override bool ClearsParseErrors => true;

        public override int Invoke(ParseResult parseResult) {
            var exitCode = _help.Invoke(parseResult);
            var notes = MainProcess.HelpNotesFor(parseResult.CommandResult.Command);
            if (notes is not null) {
                parseResult.InvocationConfiguration.Output.Write(notes);
            }
            return exitCode;
        }
    }
}
