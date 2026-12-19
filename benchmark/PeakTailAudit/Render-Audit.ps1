param(
    [Parameter(Mandatory = $true)][string]$AuditJson,
    [Parameter(Mandatory = $true)][string]$OutputHtml
)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $OutputHtml) { throw 'Choose a new output HTML; existing reports are not overwritten.' }
$audit = Get-Content -LiteralPath $AuditJson -Raw | ConvertFrom-Json
$culture = [Globalization.CultureInfo]::InvariantCulture
function Number([double]$value) { $value.ToString('0.###', $culture) }
function Escape([string]$value) { [Net.WebUtility]::HtmlEncode($value) }
$html = [Text.StringBuilder]::new()
[void]$html.Append('<!doctype html><meta charset="utf-8"><title>Orbitrap Lys peak-tail audit</title><style>body{font:16px Arial;margin:32px;color:#193449}section{border:1px solid #ccc;padding:18px;margin:20px 0}svg{width:100%;max-width:1100px}table{border-collapse:collapse}th,td{padding:8px;border:1px solid #ccc}code{background:#eee}p{max-width:1000px;line-height:1.5}</style><h1>Lys EIC: optional tail cleanup</h1><p>MS1 EIC m/z 147.1128 &plusmn; 0.005 Da, RT 3&ndash;7 min. These are bounded EIC detections, not full-run feature counts, compound identifications or the original 46-sample alignment. Raw points are grey; linear weighted moving average is blue. Green circles are retained detections; red crosses are rejected tail protrusions. The intensity axis is explicitly logarithmic to show both the large main peak and weak tail. No intensity normalization.</p><p>The detector is unchanged. Cleanup is opt-in and leaves retained peak edges/areas unchanged. Manual and user-defined RT-correction anchor detection bypass cleanup. The chemical identity of a retained or rejected peak cannot be established from its chromatographic shape alone.</p><table><tr><th>Sample</th><th>Smoothing</th><th>Minimum points</th><th>Before</th><th>After</th></tr>')
foreach ($item in $audit) {
    [void]$html.Append("<tr><td>$(Escape $item.sample)</td><td>$($item.smoothing_level)</td><td>$($item.minimum_datapoints)</td><td>$($item.before)</td><td>$($item.after)</td></tr>")
}
[void]$html.Append('</table>')
foreach ($item in ($audit | Where-Object { $_.minimum_datapoints -eq 5 })) {
    $points = $item.points
    $xmin = ($points.rt | Measure-Object -Minimum).Minimum
    $xmax = ($points.rt | Measure-Object -Maximum).Maximum
    $logmax = [Math]::Ceiling([Math]::Log10(1 + ($points.raw | Measure-Object -Maximum).Maximum))
    function X([double]$rt) { 95 + 900 * ($rt - $xmin) / ($xmax - $xmin) }
    function Y([double]$intensity) { 335 - 260 * [Math]::Log10(1 + [Math]::Max(0.0, $intensity)) / $logmax }
    [void]$html.Append("<section><h2>$(Escape $item.sample) &middot; smoothing $($item.smoothing_level)</h2><svg viewBox='0 0 1100 410' role='img' aria-label='Original and smoothed Lys EIC with retained and rejected detections'><rect x='95' y='75' width='900' height='260' fill='white' stroke='#999'/>")
    foreach ($decade in 0..$logmax) {
        $intensity = if ($decade -eq 0) { 0.0 } else { [Math]::Pow(10, $decade) }
        $y = Number (Y $intensity)
        [void]$html.Append("<line x1='95' x2='995' y1='$y' y2='$y' stroke='#eee'/><text x='85' y='$(Number ((Y $intensity) + 5))' text-anchor='end' font-size='15'>$(if ($decade -eq 0) { '0' } else { "1e$decade" })</text>")
    }
    foreach ($tick in 0..4) {
        $rt = $xmin + ($xmax - $xmin) * $tick / 4
        [void]$html.Append("<text x='$(Number (X $rt))' y='360' text-anchor='middle' font-size='16'>$(Number $rt)</text>")
    }
    foreach ($series in @(@('raw', '#999'), @('smooth', '#155caa'))) {
        $polyline = ($points | ForEach-Object { "$(Number (X $_.rt)),$(Number (Y $_.($series[0])))" }) -join ' '
        [void]$html.Append("<polyline points='$polyline' fill='none' stroke='$($series[1])' stroke-width='1.8'/>")
    }
    foreach ($peak in $item.peaks) {
        $nearest = $points | Sort-Object { [Math]::Abs($_.rt - $peak.apex_rt) } | Select-Object -First 1
        $x = Number (X $peak.apex_rt)
        $y = Number (Y $nearest.smooth)
        if ($peak.kept) {
            [void]$html.Append("<circle cx='$x' cy='$y' r='6' fill='#007c60'><title>Retained at $(Number $peak.apex_rt) min</title></circle>")
        } else {
            $xx = X $peak.apex_rt
            $yy = Y $nearest.smooth
            [void]$html.Append("<path d='M$(Number ($xx-6)),$(Number ($yy-6)) L$(Number ($xx+6)),$(Number ($yy+6)) M$(Number ($xx-6)),$(Number ($yy+6)) L$(Number ($xx+6)),$(Number ($yy-6))' stroke='#c43232' stroke-width='3'><title>Rejected at $(Number $peak.apex_rt) min</title></path>")
        }
    }
    [void]$html.Append("<text x='545' y='397' text-anchor='middle' font-size='18'>Original retention time (min)</text><text transform='translate(22 205) rotate(-90)' text-anchor='middle' font-size='18'>Intensity (logarithmic scale)</text></svg><p>Minimum height: 50,000; minimum data points: 5. Before: $($item.before); after: $($item.after).</p></section>")
}
[IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputHtml), $html.ToString(), [Text.UTF8Encoding]::new($false))
