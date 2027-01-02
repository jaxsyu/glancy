[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Manifest,
    [string]$InstallDirectory = (Join-Path $env:LOCALAPPDATA 'Programs/Glancy'),
    [ValidateSet('.md','.markdown')][string[]]$Preview = @(),
    [switch]$AfterUninstall,
    [ValidateSet('.md','.markdown','.pdf')][string[]]$ExistingEmptyType = @()
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT -or
    -not [Environment]::Is64BitProcess) { throw 'Use 64-bit Windows PowerShell.' }

# Inspect only Glancy paths. Never write associations, enable previews,
# call BeginList or create a shortcut in order to inspect a running install.
function Read-Entry([string]$Key, [string]$Name = '') {
    $subkey = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Key, $false)
    if ($null -eq $subkey) { return $null }
    try {
        return $subkey.GetValue($Name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
    } finally { $subkey.Close() }
}

function Assert-Entry([string]$Key, [string]$Name, [string]$Data, [bool]$Present) {
    $actual = Read-Entry $Key $Name
    $matches = ($null -ne $actual -and $actual -ceq $Data)
    if ($matches -ne $Present) { throw "Unexpected per-user registration for $Key, $Name" }
}

$hashes = @{}
foreach ($line in [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $Manifest).Path)) {
    if ($line -cnotmatch '^([0-9a-f]{64})  ([a-zA-Z0-9_.+/-]+)$') { throw 'Invalid release manifest.' }
    $name = $Matches[2]
    if ($name.StartsWith('/') -or $name.Contains('..') -or $hashes.ContainsKey($name)) {
        throw 'Invalid or duplicate release path.'
    }
    $hashes[$name] = $Matches[1]
}
if (-not $hashes.ContainsKey('Glancy.exe') -or -not $hashes.ContainsKey('Glancy.PreviewHandler.dll')) {
    throw 'Missing release files in the manifest.'
}
$root = [IO.Path]::GetFullPath($InstallDirectory).TrimEnd('\')
$exe = Join-Path $root 'Glancy.exe'
$installed = -not $AfterUninstall
$bytes = [long]0
foreach ($name in $hashes.Keys) {
    $file = Join-Path $root $name
    if ($AfterUninstall) {
        if (Test-Path -LiteralPath $file) { throw "File left after uninstall: $name" }
        continue
    }
    $item = Get-Item -LiteralPath $file -Force
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link for $name" }
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $hashes[$name]) {
        throw "Installed file differs: $name"
    }
    $bytes += $item.Length
}
$extra = [long]0
if ($installed) {
    foreach ($file in Get-ChildItem -LiteralPath $root -File -Recurse -Force) {
        $name = $file.FullName.Substring($root.Length + 1).Replace('\','/')
        if ($hashes.ContainsKey($name)) { continue }
        if ($name -notmatch '^unins[0-9]{3}\.(exe|dat|msg)$') { throw 'Unrecognized file in installation directory.' }
        $extra += $file.Length
    }
}
$oldClsid = '{D2C35586-06C9-4119-B375-D90F59138718}'
$clsid = '{76E8655F-B544-4AC7-A2DC-31879C77F8C1}'
$handler = 'shellex\{8895B1C6-B41F-4C1C-A562-0D564250836F}'
$classes = 'Software\Classes'
$capabilities = 'Software\Glancy\Capabilities'
$open = '"' + $exe + '" "%1"'
$anyPreview = $installed -and $Preview.Count -gt 0
Assert-Entry 'Software\Glancy\ReaderRegistration' 'Root' $root $installed
Assert-Entry 'Software\RegisteredApplications' 'Glancy' $capabilities $installed
Assert-Entry "$classes\Applications\Glancy.exe\shell\open\command" '' $open $installed
Assert-Entry "$classes\CLSID\$oldClsid\InprocServer32" '' (Join-Path $root 'Glancy.PreviewHandler.dll') $false
Assert-Entry "$classes\CLSID\$clsid\InprocServer32" '' (Join-Path $root 'Glancy.PreviewHandler.dll') $anyPreview
Assert-Entry "$classes\CLSID\$clsid\InprocServer32" 'ThreadingModel' 'Apartment' $anyPreview
Assert-Entry "$classes\CLSID\$clsid" 'AppID' '{6D2B5079-2F0B-48DD-AB7F-97CEC514D30B}' $anyPreview
Assert-Entry 'Software\Microsoft\Windows\CurrentVersion\PreviewHandlers' $clsid 'Glancy Markdown Preview' $anyPreview
foreach ($ext in '.md','.markdown','.pdf') {
    $id = 'Glancy.Reader' + $ext
    if ($ExistingEmptyType -contains $ext) {
        # Verify the original empty container was never claimed by the installer.
        if ($null -ne (Read-Entry 'Software\Glancy\ReaderRegistration' "K|$classes\$id")) {
            throw "Unexpected ownership of existing ProgID: $id"
        }
        $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$classes\$id", $false)
        if ($null -eq $key) { throw "Missing pre-existing ProgID: $id" }
        try {
            if ($AfterUninstall -and ($key.ValueCount -ne 0 -or $key.SubKeyCount -ne 0)) {
                throw "Previously empty ProgID was not restored: $id"
            }
        } finally { $key.Close() }
    }
    $enabled = $installed -and $Preview -contains $ext
    Assert-Entry "$classes\$id\shell\open\command" '' $open $installed
    Assert-Entry "$classes\$ext\OpenWithProgids" $id '' $installed
    Assert-Entry "$classes\Applications\Glancy.exe\SupportedTypes" $ext '' $installed
    Assert-Entry "$capabilities\FileAssociations" $ext $id $installed
    Assert-Entry "$classes\$ext\$handler" '' $oldClsid $false
    Assert-Entry "$classes\$id\$handler" '' $oldClsid $false
    Assert-Entry "$classes\$ext\$handler" '' $clsid $enabled
    Assert-Entry "$classes\$id\$handler" '' $clsid $enabled
}
$uninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\Glancy.Reader_is1'
$command = Read-Entry $uninstallKey 'UninstallString'
if ($installed -ne ($null -ne $command)) { throw 'Uninstall entry mismatch.' }
$programs = [Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)
$link = Join-Path $programs 'Glancy.lnk'
if ((Test-Path -LiteralPath $link -PathType Leaf) -ne $installed) { throw 'Start menu shortcut mismatch.' }
if ($installed) {
    $shell = New-Object -ComObject Shell.Application
    $shortcut = $shell.NameSpace($programs).ParseName('Glancy.lnk')
    if ($shortcut.ExtendedProperty('System.AppUserModel.ID') -ne 'Glancy.Reader' -or
        $shortcut.GetLink.Path -ne $exe) { throw 'Start menu identity or target mismatch.' }
}
"Installed=$installed FilesChecked=$($hashes.Count) PayloadBytes=$bytes UninstallerBytes=$extra Preview=$($Preview -join ',')"
