using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Riken.Metabolomics.MsfinderCommon.Utility;

namespace Riken.Metabolomics.MsfinderConsoleApp.Process {

    public sealed class MainProcess {
        private MainProcess() { }

        public static int Run(string[] args) {
            if (args.Length == 1 && (args[0] == "--version" || args[0] == "-v")) {
                Console.WriteLine(version());
                return 0;
            }
            if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h" || args[0] == "help")) {
                Console.WriteLine(usage());
                return 0;
            }
            if (args.Length == 5) return annotatorRun(args);
            if (args.Length == 0) return argsError();
            if (args.Length != 7) return argsError();


            var inputFolder = string.Empty;
            var methodFile = string.Empty;
            var outputFolder = string.Empty;
            for (int i = 1; i < args.Length - 1; i++) {
                if (args[i] == "-i") inputFolder = args[i + 1];
                else if (args[i] == "-m") methodFile = args[i + 1];
                else if (args[i] == "-o") outputFolder = args[i + 1];
            }
            if (inputFolder == string.Empty || methodFile == string.Empty || outputFolder == string.Empty)
                return argsError();

            var analysisType = args[0];
            if (analysisType != "predict" && analysisType != "mssearch" && analysisType != "diagrules") {
                Console.Error.WriteLine("'" + analysisType + "' does not take -i, -o and -m; predict, mssearch and diagrules do.");
                return -1;
            }
            if (!isMethodFileAccepted(methodFile)) return -1;
            switch (analysisType) {
                case "predict":
                    return predictProcess(inputFolder, methodFile, outputFolder);
                case "mssearch":
                    return mssearchProcess(inputFolder, methodFile, outputFolder);
                default:
                    return new DiagrulesProcess().Run(inputFolder, methodFile, outputFolder);
            }
        }

       
       
        private static int annotatorRun(string[] args) {
            if (args[0] != "generate" && args[0] != "annotate") {
                return argsError();
            }
            var method = args[0];
            if (method == "generate") {
                return generateProcess(args);
            }
            else if (method == "annotate") {
                return annotateProcess(args);
            }
            else {
                return -1;
            }
        }

        private static int generateProcess(string[] args) {
            var filepath = string.Empty;
            var output = string.Empty;
            for (int i = 1; i < args.Length - 1; i++) {
                if (args[i] == "-i") filepath = args[i + 1];
                else if (args[i] == "-o") output = args[i + 1];
            }
            if (filepath == string.Empty || output == string.Empty)
                return argsGeneratorError();
            return new FragmentGeneratorProcess().Run(filepath, output);
        }

       
        private static int annotateProcess(string[] args) {
            var inputFolder = string.Empty;
            var methodFile = string.Empty;
            for (int i = 1; i < args.Length - 1; i++) {
                if (args[i] == "-i") inputFolder = args[i + 1];
                else if (args[i] == "-m") methodFile = args[i + 1];
            }
            if (inputFolder == string.Empty || methodFile == string.Empty)
                return argsAnnotatorError();
            if (!isMethodFileAccepted(methodFile)) return -1;
            return new AnnotateProcess().Run(inputFolder, methodFile);
        }


        private static int mssearchProcess(string inputFolder,  string methodFile, string outputfolder) {
            return new MsSearchProcess().Run(inputFolder, methodFile, outputfolder);
        }

        private static int predictProcess(string inputFolder, string methodFile, string outputfolder) {
            return new PredictProcess().Run(inputFolder, methodFile, outputfolder);
        }

        /// <summary>
        /// Lists what is wrong with the method file and returns false, so that a typing error in it does not
        /// leave a default in place unnoticed.
        /// </summary>
        private static bool isMethodFileAccepted(string methodFile) {
            var problems = MethodFileCheck.Problems(methodFile);
            foreach (var problem in problems) {
                Console.Error.WriteLine("Method file: " + problem);
            }
            return problems.Count == 0;
        }

        /// <summary>The version the GUI shows and the source commit.</summary>
        private static string version() {
            var assembly = typeof(MainProcess).Assembly;
            var number = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(n => n.Key == "MsfinderVersion")?.Value;
            var commit = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+').Skip(1).FirstOrDefault();
            return (number ?? "MS-FINDER") + " console" + (commit is null ? string.Empty : ", commit " + commit);
        }

        private static string usage() {
            return string.Join(Environment.NewLine, new[] {
                version(),
                "",
                "  MsfinderConsoleApp.exe predict   -i <input> -o <output folder> -m <method file>",
                "      molecular formula and structure prediction",
                "  MsfinderConsoleApp.exe mssearch  -i <input> -o <output folder> -m <method file>",
                "      search in the spectral library; the output folder must exist",
                "  MsfinderConsoleApp.exe annotate  -i <input> -m <method file>",
                "      fragment annotation of spectra whose structure is known",
                "  MsfinderConsoleApp.exe generate  -i <file with one SMILES per line> -o <output file>",
                "      in silico fragments",
                "  MsfinderConsoleApp.exe diagrules -i <msp file or folder> -o <output folder> -m <method file>",
                "      evaluation of the diagnostic-ion rules (experimental)",
                "  MsfinderConsoleApp.exe --version | --help",
                "",
                "  <input>        a folder with .mat or .msp files, one spectrum per file, or a text file that lists such folders",
                "  <method file>  Key=Value lines, the format of the MSFINDER.INI that MSFINDER.exe writes",
                "",
                "Exit code: 1 when predict, mssearch, annotate or generate finished, 0 when diagrules finished.",
                "Every other code is a failure: -1 when the program stopped with a message.",
            });
        }

        /// <summary>
        /// Shows console application usage help
        /// </summary>
        /// <returns>error code -1</returns>
        private static int argsError() {
            Console.Error.WriteLine(usage());

            return -1;
        }

        private static int argsAnnotatorError() {
            var error = @"Fragment annotator in Msfinder Console App requires the following args:" + "\r\n" +
                      @"          MsfinderConsoleApp.exe annotate -i <input folder> -m <method file>" + "\r\n" +
                      @"                      Where: <input folder/input file> is the folder containing the mat/msp files to be processed," + "\r\n" +
                      @"                             or it should be the file path containing the folder pathes which contain the mat/msp files (required)" + "\r\n" +
                      @"                             <method file>	is a file holding processing properties	(required)";
            Console.Error.WriteLine(error);

            return -1;
        }

        private static int argsGeneratorError() {
            var error = @"Fragment generator in Msfinder Console App requires the following args:" + "\r\n" +
                        @"          MsfinderConsoleApp.exe generate -i <input file> -o <output file>" + "\r\n" +
                        @"                      Where: <input file> is the file containing SMILES codes in each line," + "\r\n" +
                        @"                             <output file>  is the file to save results	(required)";
            Console.Error.WriteLine(error);

            return -1;
        }

    }
}
