# External, read-only verifier. Pass the clipboard snapshot taken before closing the probe.
param(
    [Parameter(Mandatory)][string]$Log,
    [Parameter(Mandatory)][AllowEmptyString()][string]$Actual
)
$ErrorActionPreference = 'Stop'
$a = [IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'A.txt'))
$b = [IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'B.txt'))
$expected = @(
    $a[18].Substring(8)
    $a[19..25]
    $b[0..6]
    $b[7].Substring(0, 19)
) -join "`n"
if ($expected.Length -ne 297) { throw 'Check the two UTF-8 fixtures.' }

function Compare-ProbeText([string]$Label, [string]$Text) {
    $lf = $Text.Replace("`r`n", "`n").Replace("`r", "`n")
    $eols = foreach ($m in [regex]::Matches($Text, "\r\n|\r|\n")) {
        $m.Value.Replace("`r", 'CR').Replace("`n", 'LF')
    }
    $raw = [string]::Equals($Text, $expected, [StringComparison]::Ordinal)
    $equal = [string]::Equals($lf, $expected, [StringComparison]::Ordinal)
    "$Label rawUnits=$($Text.Length) rawEqual=$raw lfUnits=$($lf.Length) lfEqual=$equal eol=$($eols -join ',')"
    if (!$equal) {
        $i = 0
        while ($i -lt [Math]::Min($lf.Length, $expected.Length) -and [int]$lf[$i] -eq [int]$expected[$i]) {
            $i++
        }
        "$Label first different UTF-16 offset after LF conversion = $i"
    }
}

$trace = [IO.File]::ReadAllLines($Log)
$trace -notmatch '^selection64='
$rows = @($trace -match '^selection64=')
if ($rows.Count -eq 1) {
    $bytes = [Convert]::FromBase64String($rows[0].Substring('selection64='.Length))
    Compare-ProbeText 'Selection' ([Text.Encoding]::Unicode.GetString($bytes))
} else {
    "Invalid gesture evidence. Expected one selection snapshot, got $($rows.Count)."
}
if ($Actual -in 'untouched-forward', 'untouched-reverse') {
    'Clipboard still contains the external sentinel.'
}
Compare-ProbeText 'Clipboard' $Actual
