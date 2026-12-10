using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using FlaUIApplication = FlaUI.Core.Application;

namespace CompMs.App.Msdial.UiTests.Infrastructure
{
    /// <summary>
    /// One running MSDIAL.exe under UI Automation, with the checks that decide whether it crashed.
    ///
    /// MS-DIAL handles its own unhandled exceptions: it shows a dialog, writes a crash report and
    /// keeps running. So "the process is still alive" says nothing, and <see cref="AssertHealthy"/>
    /// looks for that dialog and that report as well. Call it after every step a test takes, so a
    /// failure names the step that caused it.
    /// </summary>
    internal sealed class MsdialSession : IDisposable
    {
        // The caption App.LogUnhandledException gives its MessageBox, typo included.
        private const string CrashDialogTitle = "Unexpected exception occured.";

        private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan ResponsiveTimeout = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan UnexpectedDialogGrace = TimeSpan.FromSeconds(3);

        private readonly TestContext _context;
        private readonly CrashReportWatcher _crashReports;
        // Kept alongside _application because only the Process object that started MS-DIAL can
        // report its exit code; FlaUI's Application does not hold on to it.
        private readonly Process _process;
        private readonly FlaUIApplication _application;
        private readonly UIA3Automation _automation;

        private MsdialSession(TestContext context, CrashReportWatcher crashReports, Process process, FlaUIApplication application, UIA3Automation automation, Window mainWindow) {
            _context = context;
            _crashReports = crashReports;
            _process = process;
            _application = application;
            _automation = automation;
            MainWindow = mainWindow;
        }

        public Window MainWindow { get; }

        public UIA3Automation Automation => _automation;

        public static MsdialSession Launch(TestContext context, string exePath) {
            var crashReports = CrashReportWatcher.Start();
            var startInfo = new ProcessStartInfo(exePath) {
                WorkingDirectory = Path.GetDirectoryName(exePath),
                UseShellExecute = false,
            };
            var process = Process.Start(startInfo);
            var application = FlaUIApplication.Attach(process.Id);
            var automation = new UIA3Automation {
                // MS-DIAL loads a large file or alignment on its UI thread, during which a UI
                // Automation call can wait longer than the default before it is answered.
                ConnectionTimeout = TimeSpan.FromMinutes(2),
                TransactionTimeout = TimeSpan.FromMinutes(2),
            };
            Window? mainWindow;
            try {
                mainWindow = application.GetMainWindow(automation, StartupTimeout);
            }
            catch (Exception) {
                mainWindow = null;
            }
            var session = new MsdialSession(context, crashReports, process, application, automation, mainWindow!);
            try {
                if (mainWindow is null) {
                    session.Fail("startup", new[] { $"No main window appeared within {StartupTimeout.TotalSeconds:0} s." });
                }
                session.WaitUntilResponsive("startup");
                return session;
            }
            catch {
                session.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Fails the test when MS-DIAL has crashed, hung or exited since it was launched.
        /// </summary>
        /// <param name="step">What the test just did, for the failure message.</param>
        public void AssertHealthy(string step) {
            var problems = FindProblems();
            if (problems.Count > 0) {
                Fail(step, problems);
            }
        }

        /// <summary>
        /// Polls <paramref name="find"/> until it returns something, checking all the while that
        /// MS-DIAL is healthy and that no dialog has opened that the test did not ask for. An
        /// unexpected dialog fails the test with its text: it is either an error MS-DIAL is
        /// reporting, or a question the test cannot answer and would otherwise wait out.
        /// </summary>
        /// <param name="step">What the test is waiting for, for the failure message.</param>
        /// <param name="allowDialog">Which open dialogs, by title, belong to this step.</param>
        public T WaitFor<T>(string step, Func<T?> find, TimeSpan timeout, Func<string, bool>? allowDialog = null) where T : class {
            var stopwatch = Stopwatch.StartNew();
            while (true) {
                AssertHealthy(step);
                var unexpected = UnexpectedDialogs(allowDialog);
                if (unexpected.Count > 0) {
                    // MS-DIAL flashes short-lived windows while it works (loading a library, for
                    // one); a dialog that asks or reports something stays until it is answered.
                    System.Threading.Thread.Sleep(UnexpectedDialogGrace);
                    unexpected = UnexpectedDialogs(allowDialog);
                }
                if (unexpected.Count > 0) {
                    Fail(step, unexpected.Select(dialog => $"An unexpected dialog '{SafeTitle(dialog)}' is open:{Environment.NewLine}{DescribeText(dialog)}").ToList());
                }
                T? found;
                try {
                    found = find();
                }
                catch (Exception) {
                    // The tree changes under us while MS-DIAL works; try again on the next round.
                    found = null;
                }
                if (found is not null) {
                    return found;
                }
                if (stopwatch.Elapsed > timeout) {
                    Fail(step, new[] { $"It did not happen within {timeout.TotalSeconds:0} s." });
                }
                System.Threading.Thread.Sleep(500);
            }
        }

        /// <summary>
        /// Waits for the dialog titled <paramref name="title"/>, while the dialogs in
        /// <paramref name="alsoOpen"/> may stay open beneath it.
        /// </summary>
        public Window WaitForDialog(string title, TimeSpan timeout, params string[] alsoOpen) {
            return WaitForDialog(title, timeout, open => alsoOpen.Contains(open));
        }

        /// <summary>
        /// Waits for the dialog titled <paramref name="title"/>, while the dialogs that
        /// <paramref name="alsoOpen"/> accepts may stay open beneath it.
        /// </summary>
        public Window WaitForDialog(string title, TimeSpan timeout, Func<string, bool> alsoOpen) {
            return WaitFor($"waiting for the '{title}' dialog",
                () => OpenDialogs().FirstOrDefault(dialog => SafeTitle(dialog) == title),
                timeout,
                open => open == title || alsoOpen(open));
        }

        /// <summary>
        /// The open window of MS-DIAL's whose title starts with <paramref name="titlePrefix"/>, or
        /// null. Windows MS-DIAL opens with an owner, such as the peak curation windows, are
        /// top-level windows of its process or sit under their owner in the tree; the main
        /// window's descendants are searched last.
        /// </summary>
        public Window? FindWindow(string titlePrefix) {
            bool matches(Window window) => SafeTitle(window)?.StartsWith(titlePrefix, StringComparison.Ordinal) ?? false;
            var dialog = OpenDialogs().FirstOrDefault(matches);
            if (dialog is not null) {
                return dialog;
            }
            try {
                return MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Window).And(cf.ByClassName("Popup").Not()))
                    .Select(element => element.AsWindow())
                    .FirstOrDefault(matches);
            }
            catch (Exception) {
                return null;
            }
        }

        /// <summary>
        /// Waits for a window whose title starts with <paramref name="titlePrefix"/>, while the
        /// windows whose titles start with one of <paramref name="alsoOpen"/> may stay open.
        /// Unlike <see cref="WaitForDialog(string, TimeSpan, string[])"/> it matches the start of
        /// the title, for windows whose titles go on with instructions or the item they show.
        /// Steps after this one must allow the window too while it stays open.
        /// </summary>
        public Window WaitForWindow(string titlePrefix, TimeSpan timeout, params string[] alsoOpen) {
            return WaitForWindow(titlePrefix, timeout, title => alsoOpen.Any(prefix => title.StartsWith(prefix, StringComparison.Ordinal)));
        }

        public Window WaitForWindow(string titlePrefix, TimeSpan timeout, Func<string, bool> alsoOpen) {
            return WaitFor($"waiting for the window '{titlePrefix}...'",
                () => FindWindow(titlePrefix),
                timeout,
                open => open.StartsWith(titlePrefix, StringComparison.Ordinal) || alsoOpen(open));
        }

        /// <summary>
        /// The item named <paramref name="name"/> of the context menu or drop-down that is open.
        /// WPF shows those in popups, windows of their own that sit at the top of the tree or, for
        /// a context menu, under the window it belongs to.
        /// </summary>
        public MenuItem MenuItemNamed(string name, params string[] allowedDialogs) {
            return WaitFor($"finding the '{name}' menu item",
                () => _application.GetAllTopLevelWindows(_automation)
                    .SelectMany(window => new[] { window }.Concat(window.FindAllChildren(cf => cf.ByControlType(ControlType.Window)).Select(child => child.AsWindow())))
                    .Where(IsPopup)
                    .Select(popup => popup.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.MenuItem))))
                    .FirstOrDefault(item => item is not null)?.AsMenuItem(),
                Controls.FindTimeout,
                allowedDialogs.Contains);
        }

        /// <summary>
        /// Saves a picture of <paramref name="element"/>, a window or a control, beside the test
        /// results and attaches it to the result.
        /// </summary>
        /// <returns>The path of the picture.</returns>
        public string SaveCapture(AutomationElement element, string name) {
            var directory = _context.TestResultsDirectory ?? Path.GetTempPath();
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"{_context.TestName}-{Sanitize(name)}-{DateTime.Now:HHmmss}.png");
            Capture.Element(element).ToFile(path);
            _context.AddResultFile(path);
            return path;
        }

        /// <summary>The text a dialog shows, as a failure message would quote it.</summary>
        public string ReadText(Window window) {
            return DescribeText(window);
        }

        private List<Window> UnexpectedDialogs(Func<string, bool>? allowDialog) {
            return OpenDialogs()
                .Where(dialog => !IsProgressNotice(dialog))
                .Where(dialog => !(allowDialog?.Invoke(SafeTitle(dialog) ?? string.Empty) ?? false))
                .ToList();
        }

        // ShortMessageWindow ("Message": "Loading project...", "Saving the project as...") only says
        // what MS-DIAL is busy with and closes itself; it never asks anything.
        private static bool IsProgressNotice(Window window) {
            try {
                return window.AutomationId == "MessageWindow";
            }
            catch (Exception) {
                return false;
            }
        }

        public bool IsDialogOpen(string title) {
            return OpenDialogs().Any(dialog => SafeTitle(dialog) == title);
        }

        /// <summary>
        /// Gives MS-DIAL a moment to react to the last action while still watching for a crash, so
        /// one that happens shortly after an action is blamed on it rather than on the next step.
        /// </summary>
        public void Settle(string step, params string[] allowedDialogs) {
            Settle(step, allowedDialogs.Contains);
        }

        public void Settle(string step, Func<string, bool> allowDialog) {
            var stopwatch = Stopwatch.StartNew();
            WaitFor(step, () => stopwatch.Elapsed > SettleTime ? string.Empty : null, SettleTime + ResponsiveTimeout, allowDialog);
        }

        /// <summary>
        /// Fails the test as if MS-DIAL were unhealthy, attaching the same evidence.
        /// </summary>
        public void Fail(string step, string problem) {
            Fail(step, new[] { problem });
        }

        /// <summary>
        /// Closes the main window the way a user would and fails if MS-DIAL does not exit cleanly.
        /// </summary>
        public void Close() {
            AssertHealthy("before closing");
            MainWindow.Close();
            if (!_process.WaitForExit((int)ExitTimeout.TotalMilliseconds)) {
                Fail("closing", new[] { $"MS-DIAL was still running {ExitTimeout.TotalSeconds:0} s after its main window was closed." }.Concat(FindProblems()).ToList());
            }
            var problems = new List<string>();
            if (_process.ExitCode != 0) {
                problems.Add($"MS-DIAL exited with code {_process.ExitCode}.");
            }
            problems.AddRange(DescribeNewCrashReports());
            if (problems.Count > 0) {
                Fail("closing", problems);
            }
        }

        public void Dispose() {
            if (!_process.HasExited) {
                _process.Kill();
            }
            _automation.Dispose();
            _application.Dispose();
            _process.Dispose();
        }

        private void WaitUntilResponsive(string step) {
            try {
                FlaUI.Core.Input.Wait.UntilResponsive(MainWindow, ResponsiveTimeout);
            }
            catch (Exception) {
                // FindProblems reports the hang below.
            }
            AssertHealthy(step);
        }

        private List<string> FindProblems() {
            var problems = new List<string>();
            _process.Refresh();
            if (_process.HasExited) {
                problems.Add($"MS-DIAL exited with code {_process.ExitCode}.");
            }
            else {
                if (!_process.Responding) {
                    problems.Add("MS-DIAL is not responding.");
                }
                problems.AddRange(DescribeCrashDialogs());
            }
            problems.AddRange(DescribeNewCrashReports());
            return problems;
        }

        private IEnumerable<string> DescribeCrashDialogs() {
            return OpenDialogs()
                .Where(dialog => SafeTitle(dialog) == CrashDialogTitle)
                .Select(dialog => "The unexpected-exception dialog is open:" + Environment.NewLine + DescribeText(dialog));
        }

        /// <summary>
        /// Every window of MS-DIAL's other than the main window. A dialog shown while another
        /// window is active is owned by it and sits under it in the tree rather than at the top,
        /// so owned windows are followed down a few levels (a file dialog over the project wizard
        /// over the main window, for one).
        /// </summary>
        private List<Window> OpenDialogs() {
            var dialogs = new List<Window>();
            Window[] topLevel;
            try {
                topLevel = _application.GetAllTopLevelWindows(_automation);
            }
            catch (Exception) {
                return dialogs;
            }
            var pending = new Queue<(Window Window, int Depth)>(topLevel.Where(window => !IsPopup(window)).Select(window => (window, 0)));
            while (pending.Count > 0) {
                var (window, depth) = pending.Dequeue();
                if (!window.Equals(MainWindow) && !dialogs.Contains(window)) {
                    dialogs.Add(window);
                }
                if (depth < 4) {
                    foreach (var owned in SafeModalWindows(window)) {
                        pending.Enqueue((owned, depth + 1));
                    }
                }
            }
            return dialogs;
        }

        private IEnumerable<string> DescribeNewCrashReports() {
            return _crashReports.NewReports().Select(path => $"A crash report was written: {path}");
        }

        private void Fail(string step, IReadOnlyList<string> problems) {
            AttachEvidence(step);
            var message = new StringBuilder()
                .AppendLine($"MS-DIAL is not healthy after '{step}':");
            foreach (var problem in problems) {
                message.AppendLine("- " + problem);
            }
            Assert.Fail(message.ToString());
        }

        private void AttachEvidence(string step) {
            try {
                var directory = _context.TestResultsDirectory ?? Path.GetTempPath();
                var screenshot = Path.Combine(directory, $"{_context.TestName}-{Sanitize(step)}-{DateTime.Now:HHmmss}.png");
                Capture.Screen().ToFile(screenshot);
                _context.AddResultFile(screenshot);
            }
            catch (Exception exception) {
                _context.WriteLine($"Could not take a screenshot: {exception.Message}");
            }
            try {
                var directory = _context.TestResultsDirectory ?? Path.GetTempPath();
                var tree = Path.Combine(directory, $"{_context.TestName}-{Sanitize(step)}-{DateTime.Now:HHmmss}-uia.txt");
                var windows = _process.HasExited ? Array.Empty<Window>() : _application.GetAllTopLevelWindows(_automation);
                File.WriteAllText(tree, string.Join(Environment.NewLine, windows.Select(window => UiTree.Dump(window))));
                _context.AddResultFile(tree);
            }
            catch (Exception exception) {
                _context.WriteLine($"Could not dump the UI Automation tree: {exception.Message}");
            }
            foreach (var report in _crashReports.NewReports()) {
                _context.AddResultFile(report);
            }
        }

        // Owned windows show under their owner in the tree, modal ones (ShowDialog) and the ones
        // MS-DIAL opens with Show alike, such as the molecular networking export. WPF popups
        // (tooltips, drop-downs, context menus) are windows too but no dialogs, so they are left out.
        private static Window[] SafeModalWindows(Window window) {
            try {
                return window.FindAllChildren(cf => cf.ByControlType(ControlType.Window).And(cf.ByClassName("Popup").Not()))
                    .Select(child => child.AsWindow())
                    .ToArray();
            }
            catch (Exception) {
                return Array.Empty<Window>();
            }
        }

        private static bool IsPopup(Window window) {
            try {
                return window.ClassName == "Popup";
            }
            catch (Exception) {
                return false;
            }
        }

        private static string? SafeTitle(Window window) {
            try {
                return window.Title;
            }
            catch (Exception) {
                return null;
            }
        }

        private static string DescribeText(Window window) {
            try {
                // Win32 message boxes put their text in Text elements; WPF ones may use a read-only
                // TextBox, whose text is its value rather than its name.
                var texts = window.FindAllDescendants(condition => condition.ByControlType(ControlType.Text).Or(condition.ByControlType(ControlType.Edit)))
                    .Select(text => text.ControlType == ControlType.Edit ? text.AsTextBox().Text : text.Name)
                    .Where(name => !string.IsNullOrWhiteSpace(name));
                return string.Join(Environment.NewLine, texts);
            }
            catch (Exception) {
                return "(the dialog text could not be read)";
            }
        }

        private static string Sanitize(string value) {
            var invalid = Path.GetInvalidFileNameChars();
            return new string(value.Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray());
        }
    }
}
