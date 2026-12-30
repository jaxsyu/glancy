[CmdletBinding(DefaultParameterSetName='Installer')]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$Commit,
    [Parameter(Mandatory)][string]$Repository,
    [Parameter(Mandatory)][string]$Output,
    [string]$ArchiveCache,
    [Parameter(Mandatory, ParameterSetName='Installer')][string]$InnoSetup,
    [Parameter(Mandatory, ParameterSetName='Publish')][switch]$PublishOnly
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$repo = (Resolve-Path -LiteralPath $Repository).Path
$actual = & git -C $repo show -s '--format=%H %T' $Commit
if ($LASTEXITCODE -ne 0 -or $actual -notmatch "^$Commit ([0-9a-f]{40})$") { throw 'Unknown source commit.' }
$tree = $Matches[1]

function Invoke-CheckedDotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed ($LASTEXITCODE)" }
}

if (-not $PublishOnly) {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT -or
        -not [Environment]::Is64BitProcess) { throw 'Run from 64-bit PowerShell on Windows.' }
    $bootstrap = (Resolve-Path -LiteralPath $InnoSetup).Path
    $pinned = '8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0'
    if ((Get-FileHash -LiteralPath $bootstrap -Algorithm SHA256).Hash -ne $pinned) {
        throw 'Use the original Inno Setup 7.1.1 x64 installer.'
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $bootstrap
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'Pyrsys B\.V\.') {
        throw "Check the Inno Setup signature ($($signature.Status)) before packaging."
    }
}
if (Test-Path -LiteralPath $Output) { throw 'Use a new output directory.' }
$dest = (New-Item -ItemType Directory -Path $Output).FullName
if ($dest.IndexOfAny([char[]]'{};*?"') -ge 0) { throw 'Use a simple private output path.' }
# Compile from the exact archived revision, never from a dirty worktree.
$source = (New-Item -ItemType Directory -Path (Join-Path $dest 'source')).FullName
$archive = Join-Path $dest 'source.tar'
& git -C $repo archive --format=tar "--output=$archive" $Commit
if ($LASTEXITCODE -ne 0) { throw 'git archive failed.' }
& tar -xf $archive -C $source
if ($LASTEXITCODE -ne 0) { throw 'Archive extraction failed.' }
$root = Join-Path $source 'apps/windows'
$packaging = Join-Path $root 'packaging'
$script = Join-Path $packaging 'Build-Installer.ps1'
if ((Get-FileHash -LiteralPath $script).Hash -ne (Get-FileHash -LiteralPath $PSCommandPath).Hash) {
    throw 'Run the packaging script from a clean git archive of this commit.'
}
if ($ArchiveCache) {
    foreach ($item in 'render/quickjs.tar.gz', 'render/zig-x86_64-windows-0.17.1.zip',
        'render/zig-aarch64-macos-0.17.1.tar.xz', 'pdfium/8244/pdfium-win-x64.tgz',
        'webp/1.6.0-preview1/webp.nupkg') {
        $cached = Join-Path $ArchiveCache $item
        if (-not (Test-Path -LiteralPath $cached -PathType Leaf)) { continue }
        # MSBuild verifies the source archive hashes before any extraction.
        $target = Join-Path $root "artifacts/$item"
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        Copy-Item -LiteralPath $cached -Destination $target
    }
}
$project = Join-Path $root 'src/Glancy.Preview/Glancy.Preview.csproj'
$checks = Join-Path $root 'tools/Glancy.PackageCheck/Glancy.PackageCheck.csproj'
$assets = Join-Path $root 'src/Glancy.Preview/obj/project.assets.json'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Missing release version' }
$payload = Join-Path $dest 'files'
$manifest = Join-Path $dest 'files.sha256'
$utf8 = New-Object System.Text.UTF8Encoding($false)

Push-Location $root
try {
    $sdk = (& dotnet --version)
    if ($LASTEXITCODE -ne 0 -or $sdk -ne '10.0.405') { throw 'Build this candidate with SDK 10.0.405.' }
    Invoke-CheckedDotnet restore $project --locked-mode '-p:EnableWindowsTargeting=true'
    Invoke-CheckedDotnet publish $project -c Release -r win-x64 --self-contained true --no-restore `
        '-p:EnableWindowsTargeting=true' '-p:PublishReadyToRun=false' '-p:PublishTrimmed=false' `
        '-p:PublishSingleFile=false' '-p:PublishAot=false' '-p:DebugSymbols=false' '-p:DebugType=None' `
        '-p:Deterministic=true' "-p:SourceRevisionId=$Commit" -o $payload
    Invoke-CheckedDotnet build $checks -c Release
    $audit = Join-Path $root 'tools/Glancy.PackageCheck/bin/Release/net10.0/Glancy.PackageCheck.dll'
    [string[]]$rows = & dotnet $audit $payload $assets
    if ($LASTEXITCODE -ne 0 -or $rows.Count -eq 0) { throw 'Payload verification failed.' }
    [IO.File]::WriteAllLines($manifest, $rows, $utf8)
    $bytes = (Get-ChildItem -LiteralPath $payload -File -Recurse | Measure-Object -Property Length -Sum).Sum
    $receipt = @("commit=$Commit", "tree=$tree", "sdk=$sdk", "version=$version", "files=$($rows.Count)", "bytes=$bytes",
        "manifest=$((Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash)")
    if (-not $PublishOnly) {
        $tool = Join-Path $dest 'compiler'
        $process = Start-Process -FilePath $bootstrap -PassThru -Wait -ArgumentList @(
            '/PORTABLE=1', '/CURRENTUSER', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$tool`"")
        if ($process.ExitCode -ne 0) { throw "Portable compiler setup failed ($($process.ExitCode))" }
        $compiler = Join-Path $tool 'ISCC.exe'
        if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw 'Missing ISCC.' }
        & $compiler "/DPayload=$payload" "/DCandidate=$Commit" "/DProductVersion=$version" `
            "/O$dest" (Join-Path $packaging 'Glancy.iss')
        if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
        $installer = Get-Item -LiteralPath (Join-Path $dest "Glancy-$version-win-x64-$($Commit.Substring(0,12)).exe")
        $receipt += @("compiler=Inno Setup 7.1.1 x64", "compilerSource=$pinned",
            "installer=$($installer.Name)", "installerBytes=$($installer.Length)",
            "installerSha256=$((Get-FileHash -LiteralPath $installer.FullName -Algorithm SHA256).Hash)",
            "installerSignature=$((Get-AuthenticodeSignature -LiteralPath $installer.FullName).Status)",
            "readerSignature=$((Get-AuthenticodeSignature -LiteralPath (Join-Path $payload 'Glancy.exe')).Status)")
        [string[]]$after = & dotnet $audit $payload $assets
        if ($LASTEXITCODE -ne 0 -or (Compare-Object -ReferenceObject $rows -DifferenceObject $after -SyncWindow 0)) {
            throw 'Published files changed during compilation.'
        }
    }
    [IO.File]::WriteAllLines((Join-Path $dest 'candidate.txt'), [string[]]$receipt, $utf8)
    $receipt
}
finally { Pop-Location }
