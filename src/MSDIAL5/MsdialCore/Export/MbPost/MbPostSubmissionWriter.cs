using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace CompMs.MsdialCore.Export.MbPost
{
    /// <summary>
    /// Writes an <see cref="MbPostSubmissionSheet"/> as a page to copy from while filling the MB-POST forms, and as tables of the raw data files.
    /// </summary>
    public static class MbPostSubmissionWriter
    {
        public const string HtmlFileName = "MBPOST_submission.html";
        public const string RawFilesFileName = "MBPOST_raw_files.tsv";
        public const string ReplicatesFileName = "MBPOST_replicates.tsv";
        public const string UploadListFileName = "MBPOST_upload_list.txt";

        /// <summary>Writes every file into <paramref name="folder"/> and returns the path of the page.</summary>
        public static string WriteAll(MbPostSubmissionSheet sheet, string folder, DateTime createdAt) {
            Directory.CreateDirectory(folder);
            var html = Path.Combine(folder, HtmlFileName);
            File.WriteAllText(html, ToHtml(sheet, createdAt), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, RawFilesFileName), ToRawFileTable(sheet), new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(folder, ReplicatesFileName), ToReplicateTable(sheet), new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(folder, UploadListFileName), ToUploadList(sheet), new UTF8Encoding(false));
            return html;
        }

        public static string ToRawFileTable(MbPostSubmissionSheet sheet) {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join("\t", "File name", "Path", "Found", "Class", "Type", "Analytical order",
                "Sample preset", "Preparation preset", "Analytical condition preset", "Software setting preset", "Companion files"));
            foreach (var f in sheet.RawFiles) {
                sb.AppendLine(string.Join("\t", Tsv(f.AnalysisFileName), Tsv(f.Path), f.Exists ? "yes" : "no", Tsv(f.FileClass), f.FileType, f.AnalyticalOrder.ToString(CultureInfo.InvariantCulture),
                    Tsv(f.SamplePreset), Tsv(f.PreparationPreset), Tsv(f.AnalyticalConditionPreset), Tsv(f.SoftwareSettingPreset), Tsv(string.Join("; ", f.CompanionFiles.Select(Path.GetFileName)))));
            }
            return sb.ToString();
        }

        /// <summary>
        /// The replicate numbers in the columns of the template MB-POST generates ("Generate replicates file"), to copy row by row after matching file names.
        /// </summary>
        public static string ToReplicateTable(MbPostSubmissionSheet sheet) {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join("\t", "Raw file", "Sample preset", "Biological replicate", "Technical replicate", "Injection replicate"));
            foreach (var f in sheet.RawFiles) {
                sb.AppendLine(string.Join("\t", Tsv(UploadNameOf(f)), Tsv(f.SamplePreset),
                    f.BiologicalReplicate.ToString(CultureInfo.InvariantCulture), f.TechnicalReplicate.ToString(CultureInfo.InvariantCulture), f.InjectionReplicate.ToString(CultureInfo.InvariantCulture)));
            }
            return sb.ToString();
        }

        /// <summary>The full paths of every file to drop on MB-POST's "Raw" box, companion files included.</summary>
        public static string ToUploadList(MbPostSubmissionSheet sheet) {
            var sb = new StringBuilder();
            foreach (var f in sheet.RawFiles) {
                sb.AppendLine(f.IsDirectory ? f.Path + "  (folder: zip it and upload " + UploadNameOf(f) + ")" : f.Path);
                foreach (var c in f.CompanionFiles) {
                    sb.AppendLine(c);
                }
            }
            return sb.ToString();
        }

        private static string UploadNameOf(MbPostRawFile f) {
            var name = string.IsNullOrEmpty(f.Path) ? f.AnalysisFileName : Path.GetFileName(f.Path.TrimEnd('\\', '/'));
            return f.IsDirectory ? name + ".zip" : name;
        }

        public static string ToHtml(MbPostSubmissionSheet sheet, DateTime createdAt) {
            var sb = new StringBuilder();
            var required = sheet.Project.Concat(sheet.Presets.SelectMany(p => p.Fields)).Count(f => f.Status == MbPostFieldStatus.NeedsInput);
            sb.Append(@"<!DOCTYPE html>
<html lang=""en"">
<head>
<meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<title>MB-POST submission sheet - ").Append(H(sheet.ProjectName)).Append(@"</title>
<style>
:root { --ink:#1f2328; --muted:#59636e; --line:#d1d9e0; --bg:#f6f8fa; --accent:#0969da;
  --ok:#1a7f37; --ok-bg:#dafbe1; --warn:#9a6700; --warn-bg:#fff8c5; --need:#cf222e; --need-bg:#ffebe9; }
* { box-sizing: border-box; }
body { margin:0; font:14px/1.5 -apple-system, ""Segoe UI"", ""Noto Sans"", Meiryo, sans-serif; color:var(--ink); background:#fff; }
header { padding:24px 32px 16px; border-bottom:1px solid var(--line); background:var(--bg); }
header h1 { margin:0 0 4px; font-size:22px; }
header p { margin:2px 0; color:var(--muted); }
main { padding:8px 32px 48px; max-width:1200px; }
h2 { margin:32px 0 8px; font-size:18px; border-bottom:1px solid var(--line); padding-bottom:4px; }
h3 { margin:20px 0 6px; font-size:15px; }
a { color:var(--accent); }
.links a { display:inline-block; margin:8px 8px 0 0; padding:6px 12px; border:1px solid var(--accent); border-radius:6px; text-decoration:none; }
.links a.primary { background:var(--accent); color:#fff; }
ol.steps li { margin:4px 0; }
.legend span { margin-right:12px; }
.warn-box { border:1px solid #d4a72c; background:var(--warn-bg); border-radius:6px; padding:8px 16px; margin:12px 0; }
.warn-box li { margin:2px 0; }
table { border-collapse:collapse; width:100%; margin:6px 0 12px; }
th, td { border:1px solid var(--line); padding:6px 8px; vertical-align:top; text-align:left; }
th { background:var(--bg); font-weight:600; }
td.label { width:22%; font-weight:600; }
td.label .req { color:var(--need); margin-left:2px; }
td.value { width:38%; }
td.value .v { white-space:pre-wrap; word-break:break-word; }
td.value .empty { color:var(--muted); font-style:italic; }
td.note { color:var(--muted); }
td.note .choices { display:block; margin-top:4px; font-size:12px; }
.badge { display:inline-block; font-size:11px; font-weight:600; padding:1px 6px; border-radius:10px; white-space:nowrap; }
.s-FromProject { color:var(--ok); background:var(--ok-bg); }
.s-Suggested { color:var(--warn); background:var(--warn-bg); }
.s-NeedsInput { color:var(--need); background:var(--need-bg); }
.s-Optional { color:var(--muted); background:var(--bg); }
tr.NeedsInput td.label { box-shadow: inset 3px 0 0 var(--need); }
button.copy { float:right; margin-left:8px; font-size:12px; padding:1px 8px; border:1px solid var(--line); border-radius:4px; background:#fff; cursor:pointer; }
button.copy:hover { border-color:var(--accent); color:var(--accent); }
button.copy.done { color:var(--ok); border-color:var(--ok); }
table.files td, table.files th { font-size:12px; }
table.files td.path { word-break:break-all; }
.missing { color:var(--need); font-weight:600; }
code { background:var(--bg); padding:0 4px; border-radius:4px; }
</style>
</head>
<body>
<header>
<h1>MB-POST submission sheet</h1>
<p>Project: <strong>").Append(H(sheet.ProjectName)).Append(@"</strong> &middot; created by MS-DIAL on ").Append(H(createdAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))).Append(@"</p>
<p>The values below are what MS-DIAL knows about this project, laid out in the order of the MB-POST forms. Copy each value into the form; enter the red ones yourself.</p>
<div class=""links"">
<a class=""primary"" href=""").Append(MbPostSubmissionSheetBuilder.SubmitUrl).Append(@""" target=""_blank"">Open MB-POST Submit</a>
<a href=""").Append(MbPostSubmissionSheetBuilder.DemoUrl).Append(@""" target=""_blank"">Demo site (practice)</a>
<a href=""").Append(MbPostSubmissionSheetBuilder.ManualUrl).Append(@""" target=""_blank"">MB-POST manual</a>
</div>
</header>
<main>
<h2>Steps</h2>
<ol class=""steps"">
<li>Sign up and log in at MB-POST (the account must be verified by email).</li>
<li><strong>Submit &gt; Preset experimental procedure</strong>: register the presets in <a href=""#presets"">Presets</a> (Sample, Preparation, Analytical condition, Software setting).</li>
<li><strong>Submit &gt; Project and files &gt; Define project</strong>: fill in <a href=""#project"">Project</a>.</li>
<li><strong>Select files &gt; Raw</strong>: select the presets of each group of files and drop the files listed in <a href=""#raw"">Raw data files</a> (<code>").Append(UploadListFileName).Append(@"</code> lists their paths).</li>
<li><strong>Identification result</strong> (required): export the alignment result from MS-DIAL (Export &gt; Alignment result; mzTab-M is recommended by MB-POST) and upload it. A peak list (Export &gt; Peak list result) can go to <strong>Peak</strong>.</li>
<li><strong>Replicate</strong> (required): click &quot;Generate replicates file&quot; in MB-POST, then copy the numbers from <a href=""#replicates"">Replicates</a> (<code>").Append(ReplicatesFileName).Append(@"</code>) row by row, matching the file names, and upload the workbook.</li>
<li><strong>Upload files</strong>, then <strong>Confirm and submit</strong>. Choose &quot;Unfixed&quot; announcement for a paper under review; set the date from Mypage once it is accepted.</li>
</ol>
<p class=""legend""><span class=""badge s-FromProject"">from project</span> taken from the MS-DIAL project
<span class=""badge s-Suggested"">check</span> a likely value; confirm it
<span class=""badge s-NeedsInput"">enter</span> required by MB-POST, not known to MS-DIAL (").Append(required).Append(@" fields)
<span class=""badge s-Optional"">optional</span></p>
");
            if (sheet.Warnings.Count > 0) {
                sb.Append(@"<div class=""warn-box""><strong>Before you upload</strong><ul>");
                foreach (var w in sheet.Warnings) {
                    sb.Append("<li>").Append(H(w)).Append("</li>");
                }
                sb.Append("</ul></div>\n");
            }

            sb.Append(@"<h2 id=""presets"">Presets <small>(Submit &gt; Preset experimental procedure)</small></h2>
<p>Presets belong to your MB-POST account and can be reused across projects. Register each preset below with &quot;Add new preset&quot; in its tab.</p>
");
            foreach (var category in new[] { MbPostPresetCategory.Sample, MbPostPresetCategory.Preparation, MbPostPresetCategory.AnalyticalCondition, MbPostPresetCategory.SoftwareSetting }) {
                var presets = sheet.Presets.Where(p => p.Category == category).ToList();
                foreach (var preset in presets) {
                    sb.Append("<h3>").Append(H(CategoryLabel(category))).Append(": ").Append(H(preset.PresetName)).Append("</h3>\n");
                    AppendFields(sb, preset.Fields);
                }
            }

            sb.Append(@"<h2 id=""project"">Project <small>(Submit &gt; Project and files &gt; Define project)</small></h2>
");
            AppendFields(sb, sheet.Project);

            sb.Append(@"<h2 id=""raw"">Raw data files <small>(Select files &gt; Raw)</small></h2>
<p>").Append(sheet.RawFiles.Count).Append(@" file(s) of the samples included in the project. Select the four presets of a row, then drop its files; rows with the same presets can be dropped together. The same table is in <code>").Append(RawFilesFileName).Append(@"</code>.</p>
<table class=""files""><thead><tr><th>#</th><th>File</th><th>Class / type</th><th>Sample preset</th><th>Analytical condition preset</th><th>Preparation / Software</th><th>Path</th></tr></thead><tbody>
");
            var i = 0;
            foreach (var f in sheet.RawFiles) {
                i++;
                sb.Append("<tr><td>").Append(i).Append("</td><td>").Append(H(UploadNameOf(f)));
                if (f.CompanionFiles.Count > 0) {
                    sb.Append("<br><small>+ ").Append(H(string.Join(", ", f.CompanionFiles.Select(Path.GetFileName)))).Append("</small>");
                }
                if (f.IsDirectory) {
                    sb.Append("<br><small class=\"missing\">folder: zip before upload</small>");
                }
                sb.Append("</td><td>").Append(H(f.FileClass)).Append(" / ").Append(H(f.FileType))
                    .Append("</td><td>").Append(H(f.SamplePreset))
                    .Append("</td><td>").Append(H(f.AnalyticalConditionPreset))
                    .Append("</td><td>").Append(H(f.PreparationPreset)).Append(" / ").Append(H(f.SoftwareSettingPreset))
                    .Append("</td><td class=\"path\">").Append(H(f.Path));
                if (!f.Exists) {
                    sb.Append(" <span class=\"missing\">(not found)</span>");
                }
                sb.Append("</td></tr>\n");
            }
            sb.Append("</tbody></table>\n");
            if (sheet.ExcludedFiles.Count > 0) {
                sb.Append("<p>Not listed because the project excludes them: ").Append(H(string.Join(", ", sheet.ExcludedFiles))).Append(".</p>\n");
            }

            sb.Append(@"<h2 id=""replicates"">Replicates <small>(Select files &gt; Replicate)</small></h2>
<p>Suggested numbers: samples of one class are counted as biological replicates (1, 2, 3, ...); QC, standard and blank files of one class as injection replicates of one container. Change them where this is not how the samples were made (e.g. aliquots extracted separately are technical replicates). A number restarts from 1 whenever a number to its left changes. Do not copy preset IDs into MB-POST's workbook.</p>
<table class=""files""><thead><tr><th>Raw file</th><th>Sample preset</th><th>Biological replicate</th><th>Technical replicate</th><th>Injection replicate</th></tr></thead><tbody>
");
            foreach (var f in sheet.RawFiles) {
                sb.Append("<tr><td>").Append(H(UploadNameOf(f))).Append("</td><td>").Append(H(f.SamplePreset))
                    .Append("</td><td>").Append(f.BiologicalReplicate).Append("</td><td>").Append(f.TechnicalReplicate).Append("</td><td>").Append(f.InjectionReplicate).Append("</td></tr>\n");
            }
            sb.Append("</tbody></table>\n");

            sb.Append(@"<p><small>Form items follow MB-POST's form definition as of 2026-12. All data published on MB-POST are released under CC0 1.0.</small></p>
</main>
<script>
document.addEventListener('click', function (e) {
  var b = e.target.closest('button.copy');
  if (!b) return;
  var text = b.parentElement.querySelector('.v').textContent;
  var done = function () { b.textContent = 'Copied'; b.classList.add('done'); setTimeout(function () { b.textContent = 'Copy'; b.classList.remove('done'); }, 1200); };
  if (navigator.clipboard && window.isSecureContext) {
    navigator.clipboard.writeText(text).then(done, function () { fallback(text); done(); });
  } else { fallback(text); done(); }
});
function fallback(text) {
  var t = document.createElement('textarea'); t.value = text; document.body.appendChild(t); t.select();
  try { document.execCommand('copy'); } finally { document.body.removeChild(t); }
}
</script>
</body>
</html>
");
            return sb.ToString();
        }

        private static void AppendFields(StringBuilder sb, IReadOnlyList<MbPostField> fields) {
            sb.Append("<table><thead><tr><th>Field</th><th>Value</th><th>Status</th><th>Note</th></tr></thead><tbody>\n");
            foreach (var f in fields) {
                sb.Append("<tr class=\"").Append(f.Status).Append("\"><td class=\"label\">").Append(H(f.Label));
                if (f.Required) {
                    sb.Append("<span class=\"req\">*</span>");
                }
                sb.Append("</td><td class=\"value\">");
                if (f.Value.Length > 0) {
                    sb.Append("<button class=\"copy\" type=\"button\">Copy</button><span class=\"v\">").Append(H(f.Value)).Append("</span>");
                }
                else {
                    sb.Append("<span class=\"empty\">").Append(f.Status == MbPostFieldStatus.NeedsInput ? "(enter in MB-POST)" : "-").Append("</span>");
                }
                sb.Append("</td><td><span class=\"badge s-").Append(f.Status).Append("\">").Append(StatusLabel(f.Status)).Append("</span></td><td class=\"note\">").Append(H(f.Note));
                if (f.Choices.Count > 0) {
                    sb.Append("<span class=\"choices\">Choices: ").Append(H(string.Join(" | ", f.Choices))).Append("</span>");
                }
                sb.Append("</td></tr>\n");
            }
            sb.Append("</tbody></table>\n");
        }

        private static string StatusLabel(MbPostFieldStatus status) {
            return status switch
            {
                MbPostFieldStatus.FromProject => "from project",
                MbPostFieldStatus.Suggested => "check",
                MbPostFieldStatus.NeedsInput => "enter",
                _ => "optional",
            };
        }

        private static string CategoryLabel(MbPostPresetCategory category) {
            return category switch
            {
                MbPostPresetCategory.Sample => "Sample",
                MbPostPresetCategory.Preparation => "Preparation",
                MbPostPresetCategory.AnalyticalCondition => "Analytical condition",
                _ => "Software setting",
            };
        }

        private static string H(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

        private static string Tsv(string? text) => (text ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
}
