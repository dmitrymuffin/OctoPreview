# Makes the tester zip(s), numbered in order.
#
#   .\build.ps1              bump BUILD, publish the framework-dependent zip
#   .\build.ps1 -Standalone  also publish the self-contained zip (bundles .NET)
#   .\build.ps1 -NoBump      rebuild the current number (nothing changed but the zips)
#   .\build.ps1 -Installer   a public release: the installer and the update packages (Velopack), and its zip
#       -Previous <dir>      the last release's packages, so a delta is made against them
#       -PackOut <dir>       where the installer and the packages go (dist\installer)
#       -Version <version>   pack it as this version, not the project's (a rehearsal of an update)
#
# The framework-dependent build is the default: it needs .NET 8 on the tester's
# machine but the exe is small and publishing it is cheap. The self-contained
# build carries the whole runtime, which bloats the zip and eats memory to
# produce, so it is opt-in with -Standalone.
#
# Numbers, not hashes: a tester can tell build 8 from build 7 at a glance and
# nobody can tell 847079f from 3be17ae. The number lives in BUILD at the root,
# the project file reads it into the title bar, and this script is the only
# thing that moves it. Commit BUILD with the change it belongs to.
#
# -Installer packs the same framework-dependent build with Velopack's vpk into
# dist\installer: the packages and releases.win.json - what goes up to a GitHub
# release for the installed copies to update from - and OctoPreview-win-Setup.exe,
# which is our own installer with pages (installer\OctoPreview.iss, compiled
# with Inno Setup 6): per user, no admin, a folder to choose, the shortcut and
# autostart to tick, and the .NET 8 Desktop Runtime put in when the machine has
# none. tools\installer-check.ps1 tries it on a build machine. The zips above
# are made as before.
#
# Builds and versions. A tester's zip is a build: "1.0.0-beta build 167", named
# by its number. A public release is a version: the project's <Version>, moved
# by hand when a release is made - 1.0.0-beta, then 1.0.1-beta - and that alone
# is what the installer is packed as, what the copy calls itself and what it
# updates by; the builds in between are the working repository's own business.
# -Installer therefore stamps the copy as a release (PublicRelease) and names
# its zip by the version. The same rule as Updates/ReleaseVersion.cs, which is
# how the program knows its own version. vpk is a dotnet tool pinned to this
# repository (.config\dotnet-tools.json, the same version as the Velopack
# package); "dotnet tool restore" brings it, here and on the release workflow.

param([switch]$NoBump, [switch]$Standalone, [switch]$Installer,
      [string]$PackOut = 'dist\installer', [string]$Previous = '', [string]$Version = '')

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$n = [int](Get-Content BUILD -Raw).Trim()
if (-not $NoBump) { $n++; "$n" | Set-Content BUILD -Encoding ascii -NoNewline }

$src = 'src\OctoPreview\OctoPreview.csproj'
$project = Get-Content $src -Raw
if (-not $Version) {
    if ($project -match '<Version>([^<]+)</Version>') { $Version = $Matches[1].Trim() } else { throw "no <Version> in $src" }
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "not a version: $Version" }
# A release is named by its version, a tester's build by its number.
$tag = if ($Installer) { "OctoPreview-$Version" } else { "OctoPreview-build$n" }
$stamp = @("-p:Version=$Version")
if ($Installer) { $stamp += '-p:PublicRelease=true' }

if (Get-Process OctoPreview -ErrorAction SilentlyContinue) {
    Write-Warning "OctoPreview is running; a previous standalone exe may be locked"
}

dotnet publish $src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true @stamp -o dist\needs-runtime --nologo -v q | Select-String error
# A publish that failed leaves the last build's exe where it was, and it would be
# zipped and packed under the new number.
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE; nothing was packed" }

Remove-Item -LiteralPath "dist\$tag-needs-dotnet8.zip" -ErrorAction SilentlyContinue
Compress-Archive dist\needs-runtime\OctoPreview.exe "dist\$tag-needs-dotnet8.zip"

if ($Standalone) {
    dotnet publish $src -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true @stamp -o dist\standalone --nologo -v q | Select-String error
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish (standalone) failed with exit code $LASTEXITCODE" }
    Remove-Item -LiteralPath "dist\$tag-standalone.zip" -ErrorAction SilentlyContinue
    Compress-Archive dist\standalone\OctoPreview.exe "dist\$tag-standalone.zip"
}

if ($Installer) {
    if ($project -match 'Include="Velopack" Version="\[?([^\]"]+)\]?"') { $velopack = $Matches[1] } else { throw "no Velopack package in $src" }
    $packVersion = $Version

    # The packer must be the library's own version: a newer one can write a package the installed copies cannot read.
    $manifest = Get-Content .config\dotnet-tools.json -Raw | ConvertFrom-Json
    if ($manifest.tools.vpk.version -ne $velopack) {
        throw "vpk is pinned to $($manifest.tools.vpk.version) in .config\dotnet-tools.json, the Velopack package is $velopack - make them the same"
    }
    dotnet tool restore | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "dotnet tool restore failed with exit code $LASTEXITCODE" }

    # -PackOut puts the packages elsewhere (the release workflow keeps the last release's there, for the deltas).
    Remove-Item -LiteralPath $PackOut -Recurse -ErrorAction SilentlyContinue
    $notes = "docs\releases\$Version.md"
    $extra = @()
    if (Test-Path $notes) { $extra += @('--releaseNotes', $notes) }
    if ($Previous -and (Test-Path $Previous)) {
        # The last release's full package, fetched beforehand: with it beside, vpk also makes the small delta.
        New-Item -ItemType Directory -Force $PackOut | Out-Null
        Copy-Item (Join-Path $Previous '*') $PackOut -Recurse -Force
    }
    dotnet vpk pack --packId OctoPreview --packVersion $packVersion --packTitle OctoPreview --packAuthors OctoPreview `
        --packDir dist\needs-runtime --mainExe OctoPreview.exe --runtime win-x64 `
        --framework net8.0-x64-desktop --icon src\OctoPreview\Assets\octopreview.ico `
        --outputDir $PackOut @extra
    if ($LASTEXITCODE -ne 0) { throw "vpk pack failed with exit code $LASTEXITCODE" }

    # The installer people run is our own (installer\OctoPreview.iss, Inno
    # Setup): a folder to choose, a progress bar, the shortcut and autostart to
    # tick. vpk's Setup.exe asks nothing and shows nothing, so it is replaced,
    # under the same name - the front page's button and the upload know it by
    # that name. What ours puts in place is vpk's own layout, taken from the
    # portable zip vpk makes: the program in "current", Update.exe beside it and
    # the ".portable" mark, with which updates leave shortcuts and the line in
    # Windows' installed apps to the installer that made them.
    $portable = Join-Path $PackOut 'OctoPreview-win-Portable.zip'
    $layout = 'dist\installer-layout'
    Remove-Item -LiteralPath $layout -Recurse -ErrorAction SilentlyContinue
    Expand-Archive -LiteralPath $portable -DestinationPath $layout
    foreach ($needed in 'Update.exe', '.portable', 'OctoPreview.exe', 'current\OctoPreview.exe', 'current\sq.version') {
        if (-not (Test-Path -LiteralPath (Join-Path $layout $needed))) { throw "vpk's portable zip has no $needed - the installer is built from it" }
    }
    $iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $iscc) { $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source }
    if (-not $iscc) { throw "Inno Setup 6 (ISCC.exe) is not on this machine, and the installer is made with it. GitHub's build machines carry it; here it would have to be installed." }
    $setup = Join-Path $PackOut 'OctoPreview-win-Setup.exe'
    Remove-Item -LiteralPath $setup -ErrorAction SilentlyContinue
    # The exe's own four numbers (version and build), for the check that keeps an old installer from putting an older program over a newer one.
    $numeric = ($Version -replace '-.*$', '') + ".$n"
    & $iscc /Qp "/DVersion=$Version" "/DNumeric=$numeric" "/DSource=$((Resolve-Path $layout).Path)" "/DOut=$((Resolve-Path $PackOut).Path)" installer\OctoPreview.iss
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }
    if (-not (Test-Path -LiteralPath $setup)) { throw "ISCC made no $setup" }

    # The portable zip itself is not for the release page: the upload would put
    # it there, a download nobody agreed on.
    Remove-Item -LiteralPath $portable -ErrorAction SilentlyContinue
    $assets = Join-Path $PackOut 'assets.win.json'
    if (Test-Path $assets) {
        # Written out by hand: Windows PowerShell and PowerShell 7 turn a list into JSON differently.
        $kept = @((Get-Content $assets -Raw | ConvertFrom-Json) | Where-Object { $_.Type -ne 'Portable' })
        $json = '[' + (($kept | ForEach-Object { $_ | ConvertTo-Json -Compress }) -join ',') + ']'
        [IO.File]::WriteAllText((Resolve-Path $assets), $json)
    }
    "installer $packVersion, made as build $n (Velopack $velopack)"
    Get-ChildItem $PackOut | Select-Object Name, @{n='MB';e={[math]::Round($_.Length/1MB,1)}} | Format-Table -AutoSize
}

if ($Installer) { "version $Version (build $n)" } else { "build $n" }
Get-ChildItem "dist\$tag-*.zip" | Select-Object Name, @{n='MB';e={[math]::Round($_.Length/1MB,1)}} | Format-Table -AutoSize
