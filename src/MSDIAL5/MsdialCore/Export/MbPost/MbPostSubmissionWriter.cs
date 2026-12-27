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

        private static readonly MbPostPresetCategory[] CategoryOrder =
        {
            MbPostPresetCategory.Sample, MbPostPresetCategory.Preparation, MbPostPresetCategory.AnalyticalCondition, MbPostPresetCategory.SoftwareSetting,
        };

        /// <summary>
        /// A page laid out like MB-POST's own steps (presets, project, files). Each value is a box that copies itself when clicked;
        /// red boxes are the ones to fill in on MB-POST, yellow ones are guesses to check.
        /// </summary>
        public static string ToHtml(MbPostSubmissionSheet sheet, DateTime createdAt) {
            var sb = new StringBuilder();
            sb.Append(@"<!DOCTYPE html>
<html lang=""en"">
<head>
<meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<title>MB-POST - ").Append(H(sheet.ProjectName)).Append(@"</title>
<style>
:root { --ink:#1d2a2b; --muted:#6b7778; --line:#dfe5e5; --soft:#f3f6f6; --teal:#255C60; --teal2:#00A79D;
  --need:#c0392b; --need-bg:#fdecea; --check-bg:#fff6d6; --check-line:#e8d27f; }
* { box-sizing:border-box; }
body { margin:0; font:14px/1.55 ""Segoe UI"", Meiryo, ""Noto Sans JP"", sans-serif; color:var(--ink); background:var(--soft); }
.top { position:sticky; top:0; z-index:2; display:flex; align-items:center; gap:12px; padding:14px 28px; background:var(--teal); color:#fff; }
.top .name { flex:1; min-width:0; }
.top small { opacity:.8; font-size:12px; }
.top h1 { margin:0; font-size:19px; font-weight:600; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
.btn { padding:7px 14px; border-radius:6px; text-decoration:none; white-space:nowrap; font-size:13px; color:#fff; border:1px solid rgba(255,255,255,.55); }
.btn.main { background:#fff; color:var(--teal); border-color:#fff; font-weight:600; }
.layout { display:grid; grid-template-columns:210px minmax(0,1fr); gap:28px; max-width:1180px; margin:0 auto; padding:24px 28px 64px; }
nav { position:sticky; top:84px; align-self:start; font-size:13px; }
nav a { display:flex; justify-content:space-between; align-items:center; padding:3px 8px; border-radius:4px; color:var(--muted); text-decoration:none; }
nav a.step { color:var(--ink); font-weight:600; margin-top:10px; }
nav a.in { padding-left:20px; }
nav a:hover { background:#e4ecec; }
.count { background:var(--need); color:#fff; border-radius:9px; font-size:11px; line-height:18px; padding:0 6px; font-weight:600; }
.key { margin:0 0 18px; font-size:12px; color:var(--muted); }
.sw { display:inline-block; width:11px; height:11px; border-radius:2px; vertical-align:-1px; margin:0 4px 0 12px; }
.sw.need { border:1px dashed var(--need); background:var(--need-bg); }
.sw.check { border:1px solid var(--check-line); background:var(--check-bg); }
.warn { background:var(--check-bg); border:1px solid var(--check-line); border-radius:8px; padding:8px 16px; margin-bottom:20px; }
.warn ul { margin:4px 0; padding-left:18px; }
section { margin-bottom:36px; }
[id] { scroll-margin-top:84px; }
h2 { display:flex; align-items:center; gap:10px; margin:0; font-size:18px; }
.num { display:inline-grid; place-items:center; width:26px; height:26px; border-radius:50%; background:var(--teal); color:#fff; font-size:14px; }
.where { margin:2px 0 12px 36px; font-size:12px; color:var(--muted); }
.card { background:#fff; border:1px solid var(--line); border-radius:8px; padding:14px 20px 16px; margin-bottom:14px; }
.card h3 { margin:0 0 10px; font-size:15px; display:flex; align-items:center; gap:8px; }
.tabs { display:flex; flex-wrap:wrap; gap:6px; margin-bottom:10px; }
.tab { font:inherit; font-size:13px; padding:3px 12px; border:1px solid var(--line); border-radius:16px; background:#fff; color:var(--ink); cursor:pointer; }
.tab.on { background:var(--teal); border-color:var(--teal); color:#fff; }
.tab .count { margin-left:6px; }
.panel { display:none; } .panel.on { display:block; }
.row { display:grid; grid-template-columns:190px minmax(0,1fr); gap:12px; padding:6px 0; }
.row + .row { border-top:1px solid var(--soft); }
.lbl { padding-top:5px; color:var(--muted); }
.req { color:var(--need); margin-left:2px; }
.copy { display:block; width:100%; text-align:left; font:inherit; color:var(--ink); background:var(--soft); border:1px solid var(--line); border-radius:5px; padding:5px 10px; cursor:copy; white-space:pre-wrap; word-break:break-word; }
.copy:hover { border-color:var(--teal2); }
.check .copy { background:var(--check-bg); border-color:var(--check-line); }
.copy.done, .check .copy.done { background:#e0f5f2; border-color:var(--teal2); }
.blank { border:1px dashed var(--need); background:var(--need-bg); color:var(--need); border-radius:5px; padding:5px 10px; }
.hint { margin-top:3px; font-size:12px; color:var(--muted); }
.rest { margin-top:8px; font-size:12px; color:var(--muted); }
.group { padding:10px 0; }
.group + .group { border-top:1px solid var(--line); }
.tags span { display:inline-block; margin:0 6px 4px 0; padding:1px 8px; font-size:12px; background:var(--soft); border:1px solid var(--line); border-radius:4px; }
.tags b { font-weight:600; }
ul.files { columns:2; column-gap:28px; margin:6px 0 0; padding-left:18px; font-size:13px; }
ul.files small { color:var(--muted); }
.folder { display:grid; grid-template-columns:auto minmax(0,1fr); gap:10px; align-items:center; margin-bottom:6px; }
table { border-collapse:collapse; width:100%; font-size:13px; }
th, td { padding:5px 8px; border-bottom:1px solid var(--line); text-align:left; }
th { color:var(--muted); font-weight:600; }
td.n { text-align:center; width:110px; }
.bad { color:var(--need); font-weight:600; }
p { margin:6px 0; }
footer { font-size:12px; color:var(--muted); }
@media (max-width:820px) { .layout { grid-template-columns:1fr; } nav { display:none; } .row { grid-template-columns:1fr; gap:2px; } ul.files { columns:1; } }
</style>
</head>
<body>
<div class=""top"">
<div class=""name""><small>MB-POST submission &middot; ").Append(sheet.RawFiles.Count).Append(" raw files &middot; ").Append(H(createdAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))).Append(@"</small>
<h1>").Append(H(sheet.ProjectName)).Append(@"</h1></div>
<a class=""btn"" href=""").Append(MbPostSubmissionSheetBuilder.ManualUrl).Append(@""" target=""_blank"">Manual</a>
<a class=""btn"" href=""").Append(MbPostSubmissionSheetBuilder.DemoUrl).Append(@""" target=""_blank"">Demo site</a>
<a class=""btn main"" href=""").Append(MbPostSubmissionSheetBuilder.SubmitUrl).Append(@""" target=""_blank"">Open MB-POST</a>
</div>
<div class=""layout"">
");
            AppendNav(sb, sheet);
            sb.Append("<main>\n<p class=\"key\">Click a value to copy it.<span class=\"sw need\"></span>Fill in on MB-POST<span class=\"sw check\"></span>Guessed, check it</p>\n");

            if (sheet.Warnings.Count > 0) {
                sb.Append("<div class=\"warn\"><b>Before uploading</b><ul>");
                foreach (var w in sheet.Warnings) {
                    sb.Append("<li>").Append(H(w)).Append("</li>");
                }
                sb.Append("</ul></div>\n");
            }

            sb.Append("<section id=\"presets\"><h2><span class=\"num\">1</span>Presets</h2><p class=\"where\">Submit &rsaquo; Preset experimental procedure &rsaquo; Add new preset</p>\n");
            foreach (var category in CategoryOrder) {
                var presets = sheet.Presets.Where(p => p.Category == category).ToList();
                if (presets.Count == 0) {
                    continue;
                }
                sb.Append("<div class=\"card\" id=\"").Append(CategoryId(category)).Append("\"><h3>").Append(H(CategoryLabel(category)));
                if (presets.Count > 1) {
                    sb.Append(" <small style=\"font-weight:400;color:var(--muted)\">").Append(presets.Count).Append(" presets</small>");
                }
                sb.Append("</h3>\n");
                if (presets.Count > 1) {
                    sb.Append("<div class=\"tabs\">");
                    for (var i = 0; i < presets.Count; i++) {
                        sb.Append("<button type=\"button\" class=\"tab").Append(i == 0 ? " on" : string.Empty).Append("\" data-p=\"").Append(CategoryId(category)).Append('-').Append(i).Append("\">")
                            .Append(H(presets[i].PresetName));
                        AppendCount(sb, NeedCount(presets[i].Fields));
                        sb.Append("</button>");
                    }
                    sb.Append("</div>\n");
                }
                for (var i = 0; i < presets.Count; i++) {
                    sb.Append("<div class=\"panel").Append(i == 0 ? " on" : string.Empty).Append("\" id=\"").Append(CategoryId(category)).Append('-').Append(i).Append("\">\n");
                    AppendFields(sb, presets[i].Fields);
                    sb.Append("</div>\n");
                }
                sb.Append("</div>\n");
            }
            sb.Append("</section>\n");

            sb.Append("<section id=\"project\"><h2><span class=\"num\">2</span>Project</h2><p class=\"where\">Submit &rsaquo; Project and files &rsaquo; Define project</p>\n<div class=\"card\">\n");
            AppendFields(sb, sheet.Project);
            sb.Append("</div></section>\n");

            sb.Append("<section id=\"files\"><h2><span class=\"num\">3</span>Files</h2><p class=\"where\">Submit &rsaquo; Project and files &rsaquo; Select files, then Upload files &rsaquo; Confirm and submit</p>\n");
            AppendRawFiles(sb, sheet);
            sb.Append(@"<div class=""card"" id=""identification""><h3>Identification result<span class=""req"">*</span></h3>
<p>In MS-DIAL, <b>Export &rsaquo; Alignment result</b> as <b>mzTab-M</b>, and upload that file.</p>
<p class=""hint"">Optional: a peak list (Export &rsaquo; Peak list result) goes to <b>Peak</b>.</p>
</div>
");
            AppendReplicates(sb, sheet);
            sb.Append("</section>\n<footer>Fields as in MB-POST's forms, December 2026. Data published on MB-POST are released under CC0 1.0.</footer>\n</main>\n</div>\n");
            sb.Append(@"<script>
document.addEventListener('click', function (e) {
  var tab = e.target.closest('.tab');
  if (tab) {
    var card = tab.closest('.card');
    card.querySelectorAll('.tab, .panel').forEach(function (x) { x.classList.remove('on'); });
    tab.classList.add('on');
    document.getElementById(tab.dataset.p).classList.add('on');
    return;
  }
  var b = e.target.closest('.copy');
  if (!b) return;
  var text = b.dataset.copy || b.textContent;
  var done = function () { b.classList.add('done'); setTimeout(function () { b.classList.remove('done'); }, 900); };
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

        private static void AppendNav(StringBuilder sb, MbPostSubmissionSheet sheet) {
            sb.Append("<nav>\n<a class=\"step\" href=\"#presets\">1 Presets</a>\n");
            foreach (var category in CategoryOrder) {
                var presets = sheet.Presets.Where(p => p.Category == category).ToList();
                if (presets.Count == 0) {
                    continue;
                }
                sb.Append("<a class=\"in\" href=\"#").Append(CategoryId(category)).Append("\">").Append(H(CategoryLabel(category)));
                if (presets.Count > 1) {
                    sb.Append(" &times;").Append(presets.Count);
                }
                AppendCount(sb, presets.Sum(p => NeedCount(p.Fields)));
                sb.Append("</a>\n");
            }
            sb.Append("<a class=\"step\" href=\"#project\">2 Project");
            AppendCount(sb, NeedCount(sheet.Project));
            sb.Append("</a>\n<a class=\"step\" href=\"#files\">3 Files</a>\n")
                .Append("<a class=\"in\" href=\"#raw\">Raw</a>\n<a class=\"in\" href=\"#identification\">Identification result</a>\n<a class=\"in\" href=\"#replicates\">Replicate</a>\n</nav>\n");
        }

        private static void AppendFields(StringBuilder sb, IReadOnlyList<MbPostField> fields) {
            var rest = new List<string>();
            foreach (var f in fields) {
                if (f.Value.Length == 0 && f.Status != MbPostFieldStatus.NeedsInput) {
                    rest.Add(f.Label);
                    continue;
                }
                var state = f.Status == MbPostFieldStatus.NeedsInput && f.Value.Length == 0 ? "need" : f.Status == MbPostFieldStatus.FromProject ? "ok" : "check";
                sb.Append("<div class=\"row ").Append(state).Append("\"><div class=\"lbl\">").Append(H(f.Label));
                if (f.Required) {
                    sb.Append("<span class=\"req\">*</span>");
                }
                sb.Append("</div><div>");
                if (f.Value.Length > 0) {
                    sb.Append("<button type=\"button\" class=\"copy\" title=\"Click to copy\">").Append(H(f.Value)).Append("</button>");
                }
                else {
                    sb.Append("<div class=\"blank\">Fill in on MB-POST</div>");
                }
                if (state != "ok" && f.Note.Length > 0) {
                    sb.Append("<div class=\"hint\">").Append(H(f.Note)).Append("</div>");
                }
                if (state == "need" && f.Choices.Count > 0 && f.Name != "species") {
                    sb.Append("<div class=\"hint\">Options: ").Append(H(string.Join(" / ", f.Choices))).Append("</div>");
                }
                sb.Append("</div></div>\n");
            }
            if (rest.Count > 0) {
                sb.Append("<div class=\"rest\">Optional, left empty: ").Append(H(string.Join(", ", rest))).Append("</div>\n");
            }
        }

        private static void AppendRawFiles(StringBuilder sb, MbPostSubmissionSheet sheet) {
            sb.Append("<div class=\"card\" id=\"raw\"><h3>Raw<span class=\"req\">*</span></h3>\n");
            var folders = sheet.RawFiles.Select(f => DirectoryOf(f.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var folder = folders.Count == 1 ? folders[0] : string.Empty;
            if (folder.Length > 0) {
                sb.Append("<div class=\"folder\"><span class=\"lbl\" style=\"padding:0\">Folder</span><button type=\"button\" class=\"copy\" title=\"Paste into the address bar of the file dialog\">")
                    .Append(H(folder)).Append("</button></div>\n");
            }
            var groups = sheet.RawFiles
                .GroupBy(f => (f.SamplePreset, f.PreparationPreset, f.AnalyticalConditionPreset, f.SoftwareSettingPreset))
                .ToList();
            sb.Append("<p>").Append(groups.Count == 1 ? "Select these presets, then drop the files." : $"Upload in {groups.Count} groups: select a group's presets, then drop its files.")
                .Append(" Full paths: <code>").Append(UploadListFileName).Append("</code></p>\n");
            foreach (var g in groups) {
                var files = g.ToList();
                sb.Append("<div class=\"group\"><div class=\"tags\">")
                    .Append("<span>Sample: <b>").Append(H(g.Key.SamplePreset)).Append("</b></span>")
                    .Append("<span>Preparation: <b>").Append(H(g.Key.PreparationPreset)).Append("</b></span>")
                    .Append("<span>Analytical condition: <b>").Append(H(g.Key.AnalyticalConditionPreset)).Append("</b></span>")
                    .Append("<span>Software setting: <b>").Append(H(g.Key.SoftwareSettingPreset)).Append("</b></span>")
                    .Append("</div><ul class=\"files\">");
                foreach (var f in files) {
                    sb.Append("<li>").Append(H(folder.Length > 0 ? UploadNameOf(f) : f.Path + (f.IsDirectory ? ".zip" : string.Empty)));
                    if (f.CompanionFiles.Count > 0) {
                        sb.Append(" <small>+ ").Append(H(string.Join(", ", f.CompanionFiles.Select(c => CompanionSuffix(c, f.Path))))).Append("</small>");
                    }
                    if (f.IsDirectory) {
                        sb.Append(" <span class=\"bad\">zip first</span>");
                    }
                    if (!f.Exists) {
                        sb.Append(" <span class=\"bad\">not found</span>");
                    }
                    sb.Append("</li>");
                }
                sb.Append("</ul></div>\n");
            }
            if (sheet.ExcludedFiles.Count > 0) {
                sb.Append("<p class=\"hint\">Left out (excluded in the project): ").Append(H(string.Join(", ", sheet.ExcludedFiles))).Append("</p>\n");
            }
            sb.Append("</div>\n");
        }

        private static void AppendReplicates(StringBuilder sb, MbPostSubmissionSheet sheet) {
            sb.Append(@"<div class=""card"" id=""replicates""><h3>Replicate<span class=""req"">*</span></h3>
<p>Click <b>Generate replicates file</b> on MB-POST, fill in these numbers, and upload the workbook (also in <code>").Append(ReplicatesFileName).Append(@"</code>).</p>
<p class=""hint"">Suggested: files of one sample class are biological replicates 1, 2, 3&hellip;; QC, blank and standard files are injection replicates. Change them if your samples were made otherwise.</p>
<table><thead><tr><th>Raw file</th><th>Sample preset</th><th class=""n"">Biological</th><th class=""n"">Technical</th><th class=""n"">Injection</th></tr></thead><tbody>
");
            foreach (var f in sheet.RawFiles) {
                sb.Append("<tr><td>").Append(H(UploadNameOf(f))).Append("</td><td>").Append(H(f.SamplePreset))
                    .Append("</td><td class=\"n\">").Append(f.BiologicalReplicate).Append("</td><td class=\"n\">").Append(f.TechnicalReplicate).Append("</td><td class=\"n\">").Append(f.InjectionReplicate).Append("</td></tr>\n");
            }
            sb.Append("</tbody></table></div>\n");
        }

        private static void AppendCount(StringBuilder sb, int count) {
            if (count > 0) {
                sb.Append("<span class=\"count\" title=\"Fields to fill in\">").Append(count).Append("</span>");
            }
        }

        private static int NeedCount(IReadOnlyList<MbPostField> fields) => fields.Count(f => f.Status == MbPostFieldStatus.NeedsInput && f.Value.Length == 0);

        private static string DirectoryOf(string path) {
            if (string.IsNullOrEmpty(path)) {
                return string.Empty;
            }
            return Path.GetDirectoryName(path.TrimEnd('\\', '/')) ?? string.Empty;
        }

        /// <summary>What a companion file adds to the raw file's name, e.g. ".wiff.scan" for "a.wiff.scan" next to "a.wiff2".</summary>
        private static string CompanionSuffix(string companion, string rawPath) {
            var stem = Path.GetFileNameWithoutExtension(rawPath.TrimEnd('\\', '/'));
            var name = Path.GetFileName(companion);
            return name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) ? name.Substring(stem.Length) : name;
        }

        private static string CategoryId(MbPostPresetCategory category) {
            return category switch
            {
                MbPostPresetCategory.Sample => "sample",
                MbPostPresetCategory.Preparation => "preparation",
                MbPostPresetCategory.AnalyticalCondition => "analytical",
                _ => "software",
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
