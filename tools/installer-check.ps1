# Tries the installer for real: installs it, looks at what it left, starts the
# program, takes it off again, and takes pictures of every page on the way.
#
#   powershell -File tools\installer-check.ps1 -Setup release\OctoPreview-win-Setup.exe -Version 1.0.3-beta -Pictures pictures
#
# For a build machine (the CI and release workflows run it): it installs for the
# current user, writes that user's registry, desktop and OctoPreview settings
# folder, and with -NoRuntime moves the .NET 8 Desktop Runtime out of the way to
# see the installer bring it back. It refuses to run anywhere else unless told
# -OnThisMachine.
#
# What is checked:
#   - the files, the line in installed apps, the shortcuts and the autostart
#     line after a silent install with both ticks;
#   - the installer downloads and installs .NET 8 when the machine has none;
#   - the installed program starts and knows itself as an installed copy;
#   - the uninstall closes the program sitting in the tray, takes the files,
#     the shortcuts and the registry lines away, keeps the settings and removes
#     the program's own logs (the silent answer is "keep");
#   - -Pictures: every page of the installer and every question of the
#     uninstall, in English and in Russian, as png files.
param(
    [Parameter(Mandatory)][string]$Setup,
    [Parameter(Mandatory)][string]$Version,
    [string]$Pictures = '',
    [switch]$NoRuntime,
    [switch]$OnThisMachine
)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -and -not $OnThisMachine) {
    throw "this installs and removes OctoPreview for the current user; it is meant for a build machine (-OnThisMachine to run it here all the same)"
}

$Setup = (Resolve-Path -LiteralPath $Setup).Path
$work = Join-Path ([IO.Path]::GetTempPath()) ("octo-setup-check-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $work | Out-Null
if ($Pictures) { New-Item -ItemType Directory -Force $Pictures | Out-Null; $Pictures = (Resolve-Path -LiteralPath $Pictures).Path }

$appsKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\OctoPreview_is1'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'OctoPreview.lnk'
$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'OctoPreview.lnk'
$data = Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'OctoPreview'
$runtime = Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.WindowsDesktop.App'

$failed = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { "  ok    $what" } else { "  WRONG $what"; $failed.Add($what) }
}
function RunValue { (Get-ItemProperty -Path $runKey -Name OctoPreview -ErrorAction SilentlyContinue).OctoPreview }
function Target([string]$shortcut) { (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut).TargetPath }
function WaitFor([scriptblock]$done, [int]$seconds) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) { if (& $done) { return $true }; Start-Sleep -Milliseconds 200 }
    return [bool](& $done)
}
# The uninstaller runs as a copy of itself in the temp folder: "_unins.tmp" (Inno Setup 6.7), "_iu14D2N.tmp" before it.
function Uninstallers { @(Get-Process | Where-Object { $_.ProcessName -like 'unins0*' -or $_.ProcessName -like '_unins*' -or $_.ProcessName -like '_iu*' }) }

# ---- windows: finding them, pressing their buttons, taking their picture -----------

Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class Win {
    public delegate bool Each(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(Each f, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, Each f, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

    public static string Text(IntPtr h) { var s = new StringBuilder(400); GetWindowText(h, s, 400); return s.ToString(); }
    public static string Class(IntPtr h) { var s = new StringBuilder(200); GetClassName(h, s, 200); return s.ToString(); }
    public static uint Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }

    public static List<IntPtr> Top(string cls) {
        var all = new List<IntPtr>();
        EnumWindows((h, l) => { if (IsWindowVisible(h) && Class(h) == cls) all.Add(h); return true; }, IntPtr.Zero);
        return all;
    }
    public static List<IntPtr> All() {
        var all = new List<IntPtr>();
        EnumWindows((h, l) => { if (IsWindowVisible(h)) all.Add(h); return true; }, IntPtr.Zero);
        return all;
    }
    public static List<IntPtr> Children(IntPtr parent, string cls) {
        var all = new List<IntPtr>();
        EnumChildWindows(parent, (h, l) => { if (IsWindowVisible(h) && Class(h) == cls) all.Add(h); return true; }, IntPtr.Zero);
        return all;
    }
    public static void Press(IntPtr button) { PostMessage(button, 0x00F5 /* BM_CLICK */, IntPtr.Zero, IntPtr.Zero); }
}
"@
[void][Win]::SetProcessDPIAware()

function Shot([IntPtr]$window, [string]$name) {
    if (-not $Pictures) { return }
    $r = New-Object Win+RECT
    [void][Win]::GetWindowRect($window, [ref]$r)
    $w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
    if ($w -le 0 -or $h -le 0) { return }
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $dc = $g.GetHdc()
    $drawn = [Win]::PrintWindow($window, $dc, 2)      # 2: the whole window as the screen shows it
    $g.ReleaseHdc($dc)
    if (-not $drawn) { $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size) }
    $g.Dispose()
    $bmp.Save((Join-Path $Pictures "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

# The wizard's buttons along its bottom edge, left to right.
function BottomRow([IntPtr]$wizard) {
    $buttons = @([Win]::Children($wizard, 'TNewButton') | ForEach-Object {
        $r = New-Object Win+RECT; [void][Win]::GetWindowRect($_, [ref]$r)
        [pscustomobject]@{ Handle = $_; Left = $r.Left; Top = $r.Top; Text = [Win]::Text($_); Enabled = [Win]::IsWindowEnabled($_) }
    })
    if ($buttons.Count -eq 0) { return @() }
    $bottom = ($buttons | Measure-Object Top -Maximum).Maximum
    @($buttons | Where-Object { $_.Top -ge $bottom - 4 } | Sort-Object Left)
}
# "Next" (or "Install", or "Finish"): the one before "Cancel", or the only one.
function Forward([IntPtr]$wizard) {
    $row = @(BottomRow $wizard)
    if ($row.Count -ge 2) { return $row[$row.Count - 2] }
    if ($row.Count -eq 1) { return $row[0] }
    return $null
}
function Boxes { @([Win]::Top('#32770') | Where-Object { $p = Get-Process -Id ([Win]::Pid($_)) -ErrorAction SilentlyContinue; $p -and ($p.ProcessName -like 'unins0*' -or $p.ProcessName -like '_unins*' -or $p.ProcessName -like '_iu*') }) }
# Presses the button of a message box by its number in the box: 1 the first ("Yes", "OK"), 2 the second ("No").
function Answer([IntPtr]$box, [int]$number) {
    $buttons = @([Win]::Children($box, 'Button') | ForEach-Object { $r = New-Object Win+RECT; [void][Win]::GetWindowRect($_, [ref]$r); [pscustomobject]@{ Handle = $_; Left = $r.Left } } | Sort-Object Left)
    if ($buttons.Count -ge $number) { [Win]::Press($buttons[$number - 1].Handle) }
}

function Installed([string]$folder) { Test-Path -LiteralPath (Join-Path $folder 'current\OctoPreview.exe') }

function Remove-Silently([string]$folder) {
    $uninstaller = Join-Path $folder 'unins000.exe'
    if (-not (Test-Path -LiteralPath $uninstaller)) { return }
    Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait
    [void](WaitFor { (Uninstallers).Count -eq 0 -and -not (Test-Path -LiteralPath $uninstaller) } 90)
}

# ---- 1. a silent install with both ticks ----------------------------------------------

$folder = Join-Path $work 'Octo Preview here'
$log = Join-Path $work 'setup.log'

function Runtimes { @(Get-ChildItem -LiteralPath $runtime -Directory -Filter '8.*' -ErrorAction SilentlyContinue | ForEach-Object Name) }
function Install-Silently {
    $took = [Diagnostics.Stopwatch]::StartNew()
    $run = Start-Process -FilePath $Setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$folder`"", '/TASKS="desktopicon,autostart"', "/LOG=`"$log`"" -PassThru -Wait
    "  took $([int]$took.Elapsed.TotalSeconds) s, exit code $($run.ExitCode)" | Out-Host
    if ($run.ExitCode -ne 0 -and (Test-Path -LiteralPath $log)) { Get-Content -LiteralPath $log -Tail 40 | ForEach-Object { "    $_" } | Out-Host }
    if ($Pictures -and (Test-Path -LiteralPath $log)) { Copy-Item -LiteralPath $log -Destination (Join-Path $Pictures "setup-$([DateTimeOffset]::UtcNow.ToUnixTimeSeconds()).log") -Force }
    $run.ExitCode
}

# The .NET 8 Desktop Runtimes Windows itself counts as installed (put in by Microsoft's installer or by Visual Studio).
function Registered {
    @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall' |
        ForEach-Object { Get-ChildItem -Path $_ -ErrorAction SilentlyContinue } | ForEach-Object { Get-ItemProperty -Path $_.PSPath -ErrorAction SilentlyContinue } |
        Where-Object { $_.DisplayName -match '^Microsoft Windows Desktop Runtime - 8\.\d+\.\d+ \(x64\)' })
}

$aside = Join-Path $work 'runtime-aside'
if ($NoRuntime) {
    "The machine without .NET 8 Desktop Runtime"
    # A runtime Windows counts as installed is taken out the way it came: with
    # only its folder gone, installing it again would do nothing at all.
    foreach ($entry in Registered) {
        "  uninstalling $($entry.DisplayName) ($($entry.PSChildName))"
        $gone = if ($entry.QuietUninstallString) { Start-Process -FilePath cmd.exe -ArgumentList '/c', "`"$($entry.QuietUninstallString)`"" -PassThru -Wait }
                elseif ($entry.PSChildName -match '^\{[0-9A-Fa-f-]+\}$') { Start-Process -FilePath msiexec.exe -ArgumentList '/x', $entry.PSChildName, '/qn', '/norestart', 'IGNOREDEPENDENCIES=ALL' -PassThru -Wait }
        if ($gone) { "    exit code $($gone.ExitCode)" }
    }
    $still = @(Registered | ForEach-Object DisplayName)
    if ($still.Count -gt 0) {
        "  this machine still counts .NET 8 as installed ($($still -join '; ')), so the installer cannot be seen bringing it here"
        $NoRuntime = $false
    }
    else {
        # One unpacked from a zip (how build machines get theirs) is only a folder.
        New-Item -ItemType Directory -Force $aside | Out-Null
        Runtimes | ForEach-Object { "  moved aside: $_"; Move-Item -LiteralPath (Join-Path $runtime $_) -Destination $aside }
        Check ((Runtimes).Count -eq 0) 'no .NET 8 Desktop Runtime is left before the install'
    }
}

"Silent install into $folder"
$code = Install-Silently
if ($NoRuntime) {
    Check ((Runtimes).Count -gt 0) "the installer brought .NET 8 Desktop Runtime ($((Runtimes) -join ', '))"
    if ((Runtimes).Count -eq 0) {
        # The rest is still worth knowing: the runtime back as it was, and the install once more.
        Get-ChildItem -LiteralPath $aside -Directory | ForEach-Object { Move-Item -LiteralPath $_.FullName -Destination $runtime }
        "Silent install again, .NET 8 back in its place"
        $code = Install-Silently
    }
}
Check ($code -eq 0) 'the installer ended with 0'
foreach ($file in 'Update.exe', '.portable', 'OctoPreview.exe', 'current\OctoPreview.exe', 'current\sq.version', 'unins000.exe') {
    Check (Test-Path -LiteralPath (Join-Path $folder $file)) "$file is in the folder"
}
$exe = Join-Path $folder 'current\OctoPreview.exe'
$line = Get-ItemProperty -Path $appsKey -ErrorAction SilentlyContinue
Check ($null -ne $line) 'there is a line in installed apps'
Check ($line.DisplayName -eq 'OctoPreview') "the line is named OctoPreview ($($line.DisplayName))"
Check ($line.DisplayVersion -eq $Version) "the line shows $Version ($($line.DisplayVersion))"
Check (("$($line.InstallLocation)").TrimEnd('\') -eq $folder) "the line knows the folder ($($line.InstallLocation))"
Check ((RunValue) -eq "`"$exe`"") "autostart is the program's own line ($(RunValue))"
Check (Test-Path -LiteralPath $desktop) 'the desktop shortcut is there'
Check (Test-Path -LiteralPath $startMenu) 'the Start menu shortcut is there'
if (Test-Path -LiteralPath $desktop) { Check ((Target $desktop) -eq $exe) "the desktop shortcut starts the program ($(Target $desktop))" }

# ---- 2. the program starts as an installed copy -----------------------------------------

if (-not (Installed $folder)) { ""; "Nothing was installed, so there is nothing more to try."; exit 1 }

"The installed program"
$env:OCTOPREVIEW_DEVLOG = '1'      # its log of what it does, read below
$app = Start-Process -FilePath $exe -PassThru -WindowStyle Hidden
$boot = Join-Path $data 'boot.log'
$loaded = WaitFor { $app.HasExited -or ((Test-Path -LiteralPath $boot) -and (Select-String -LiteralPath $boot -Pattern 'loaded: done' -Quiet)) } 60
Check ($loaded -and -not $app.HasExited) 'the program started and stayed'
Start-Sleep -Seconds 3
$devlog = Join-Path $data 'dev.log'
Check ((Test-Path -LiteralPath $devlog) -and (Select-String -LiteralPath $devlog -Pattern "installed copy $([regex]::Escape($Version))" -Quiet)) "it knows itself as the installed copy $Version"
Check (Test-Path -LiteralPath (Join-Path $data 'config.json')) 'it wrote its settings'
if ($failed.Count -gt 0 -and (Test-Path -LiteralPath $devlog)) { Get-Content -LiteralPath $devlog -Tail 30 | ForEach-Object { "    $_" } }

# ---- 3. the uninstall, the program still in the tray ------------------------------------

"Silent uninstall with the program running"
Remove-Silently $folder
Check ([bool](WaitFor { $app.HasExited } 15)) 'the program closed when the uninstall asked'
if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
Check (-not (Test-Path -LiteralPath $folder)) 'the folder is gone'
if (Test-Path -LiteralPath $folder) { Get-ChildItem -LiteralPath $folder -Recurse -Force | ForEach-Object { "    left: $($_.FullName)" } }
Check (-not (Test-Path -Path $appsKey)) 'the line in installed apps is gone'
Check ($null -eq (RunValue)) 'autostart is off'
Check (-not (Test-Path -LiteralPath $desktop)) 'the desktop shortcut is gone'
Check (-not (Test-Path -LiteralPath $startMenu)) 'the Start menu shortcut is gone'
Check (Test-Path -LiteralPath (Join-Path $data 'config.json')) 'the settings stayed (nobody said to remove them)'
Check (-not (Test-Path -LiteralPath $devlog)) "the program's own logs went"

# ---- 4. the pages, in both languages ------------------------------------------------------

if ($Pictures) {
    foreach ($language in 'en', 'ru') {
        "Pictures, $language"
        $there = Join-Path $work "pictures-$language\OctoPreview"
        $wizardRun = Start-Process -FilePath $Setup -ArgumentList "/LANG=$language", "/DIR=`"$there`"" -PassThru
        $wizard = [IntPtr]::Zero
        [void](WaitFor { $script:found = @([Win]::Top('TWizardForm') | Where-Object { [Win]::Pid($_) -ne 0 }); $script:found.Count -gt 0 } 60)
        if ($script:found.Count -eq 0) { Check $false "the installer's window came up ($language)"; if (-not $wizardRun.HasExited) { Stop-Process -Id $wizardRun.Id -Force }; continue }
        $wizard = $script:found[0]
        Start-Sleep -Milliseconds 800
        $cancel = (@(BottomRow $wizard) | Select-Object -Last 1).Text

        Shot $wizard "$language-1-folder"
        [Win]::Press((Forward $wizard).Handle); Start-Sleep -Milliseconds 800
        Shot $wizard "$language-2-ticks"
        [Win]::Press((Forward $wizard).Handle)

        # While it installs only "Cancel" is left; when it is done the one button is "Finish".
        $frames = 0
        $shown = WaitFor {
            $row = @(BottomRow $wizard)
            if ($row.Count -eq 1 -and $row[0].Text -eq $cancel) { $script:frames++; if ($script:frames -eq 2) { Shot $wizard "$language-3-progress" } }
            $row.Count -eq 1 -and $row[0].Text -ne $cancel -and $row[0].Enabled
        } 120
        Check ([bool]$shown) "the installer reached its last page ($language)"
        Start-Sleep -Milliseconds 600
        Shot $wizard "$language-4-done"
        Check (Installed $there) "the pages installed the program ($language)"

        # Not "Finish": its tick would start the program. The install is complete; the window is simply closed.
        if (-not $wizardRun.HasExited) { Stop-Process -Id $wizardRun.Id -Force }
        Get-Process | Where-Object { $_.ProcessName -like 'OctoPreview-win-Setup*' } | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 1

        # The uninstall's three boxes: "are you sure", the settings, "removed".
        $uninstaller = Join-Path $there 'unins000.exe'
        if (Test-Path -LiteralPath $uninstaller) {
            Start-Process -FilePath $uninstaller | Out-Null
            $names = 'sure', 'settings', 'removed'
            $answers = 1, 2, 1
            for ($i = 0; $i -lt 3; $i++) {
                $seen = if ($i -eq 0) { @() } else { $script:last }
                $came = WaitFor { $script:now = @(Boxes | Where-Object { $seen -notcontains $_ }); $script:now.Count -gt 0 } 60
                if (-not $came) {
                    Check $false "the uninstall asked its question $($i + 1) ($language)"
                    "    uninstaller processes: $((Uninstallers | ForEach-Object { "$($_.ProcessName) $($_.Id)" }) -join ', ')"
                    [Win]::All() | ForEach-Object { $p = Get-Process -Id ([Win]::Pid($_)) -ErrorAction SilentlyContinue; "    window: [$([Win]::Class($_))] '$([Win]::Text($_))' of $($p.ProcessName)" }
                    break
                }
                $box = $script:now[0]
                Start-Sleep -Milliseconds 500
                Shot $box "$language-$($i + 5)-uninstall-$($names[$i])"
                "    box $($i + 1): $([Win]::Text($box))"
                $script:last = @($box)
                Answer $box $answers[$i]
                [void](WaitFor { @(Boxes | Where-Object { $_ -eq $box }).Count -eq 0 } 20)
            }
            [void](WaitFor { (Uninstallers).Count -eq 0 } 60)
            Uninstallers | Stop-Process -Force -ErrorAction SilentlyContinue
            Check (-not (Installed $there)) "the uninstall with its questions removed the program ($language)"
        }
    }
    Get-ChildItem -LiteralPath $Pictures -Filter *.png | ForEach-Object { "  picture: $($_.Name)  $($_.Length)" }
}

""
if ($failed.Count -gt 0) { "$($failed.Count) thing(s) wrong:"; $failed | ForEach-Object { "  - $_" }; exit 1 }
"The installer does what it says."
