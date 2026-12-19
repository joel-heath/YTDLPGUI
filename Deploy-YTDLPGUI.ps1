#Requires -Version 7.0

<#
.SYNOPSIS
    Deploys a Release build of YTDLPGUI into C:\Program Files\YTDLPGUI\.

.DESCRIPTION
    Called automatically by the Release post-build MSBuild target in YTDLPGUI.csproj
    (and can also be run manually). If invoked from a non-elevated process (such as Visual
    Studio or dotnet build), triggers a single UAC prompt to run the privileged deploy steps
    and streams the output back to the calling console / Visual Studio Build Output window.

    Steps performed when elevated:
      1. Stops any running YTDLPGUI.exe instance launched from InstallDir to release file locks
      2. Mirrors the freshly built Release output directory into C:\Program Files\YTDLPGUI\
         (excluding .pdb and .runtimeconfig.dev.json files)
      3. Verifies C:\Program Files\YTDLPGUI\YTDLPGUI.exe exists
      4. Updates the user's Start Menu shortcut (YT-DLP GUI.lnk) to point to the installed exe

.PARAMETER SourceDir
    Path to the Release build output directory (passed as $(TargetDir) by MSBuild).
    Not required when -Uninstall is used.

.PARAMETER InstallDir
    Target installation directory. Defaults to 'C:\Program Files\YTDLPGUI'.

.PARAMETER Uninstall
    Stops any running installed instance, removes InstallDir, and removes the Start Menu
    shortcut if it points to InstallDir.

.EXAMPLE
    .\Deploy-YTDLPGUI.ps1 -SourceDir "D:\Cache\Builds\C#\Programs\YTDLPGUI\bin\Release\net10.0-windows10.0.19041.0\win-x64"

.EXAMPLE
    .\Deploy-YTDLPGUI.ps1 -Uninstall
#>

[CmdletBinding()]
param(
    [Parameter()]
    [string]$SourceDir,

    [Parameter()]
    [string]$InstallDir = 'C:\Program Files\YTDLPGUI',

    [Parameter()]
    [switch]$Uninstall,

    [Parameter(DontShow)]
    [string]$LogFile
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Test-IsAdministrator {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $pr = [Security.Principal.WindowsPrincipal]::new($id)
    return $pr.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Write-DeployLog {
    param([string]$Message)
    Write-Host $Message
    if ($LogFile) {
        Add-Content -LiteralPath $LogFile -Value $Message -Encoding UTF8
    }
}

function Update-StartMenuShortcut {
    param(
        [string]$TargetDir,
        [switch]$Remove
    )

    $startMenuPrograms = [Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)
    if ([string]::IsNullOrWhiteSpace($startMenuPrograms)) {
        return
    }

    $shortcutPath = Join-Path -Path $startMenuPrograms -ChildPath 'YT-DLP GUI.lnk'
    $installedExe = Join-Path -Path $TargetDir -ChildPath 'YTDLPGUI.exe'

    try {
        $shell = New-Object -ComObject WScript.Shell
        if ($Remove) {
            if (Test-Path -LiteralPath $shortcutPath -PathType Leaf) {
                $existing = $shell.CreateShortcut($shortcutPath)
                if ($existing.TargetPath -and
                    $existing.TargetPath.StartsWith($TargetDir, [System.StringComparison]::OrdinalIgnoreCase)) {
                    Remove-Item -LiteralPath $shortcutPath -Force
                    Write-Host "Removed Start Menu shortcut: $shortcutPath"
                }
            }
            return
        }

        if (Test-Path -LiteralPath $installedExe -PathType Leaf) {
            $lnk = $shell.CreateShortcut($shortcutPath)
            $lnk.TargetPath = $installedExe
            $lnk.WorkingDirectory = $TargetDir
            $lnk.Description = 'YT-DLP GUI'
            $lnk.Save()
            Write-Host "Updated Start Menu shortcut: $shortcutPath -> $installedExe"
        }
    }
    catch {
        Write-Host "Note: Could not update Start Menu shortcut: $($_.Exception.Message)"
    }
}

$InstallDir = [System.IO.Path]::GetFullPath($InstallDir).TrimEnd('\')

# Validate arguments before prompting UAC
if (-not $Uninstall) {
    if ([string]::IsNullOrWhiteSpace($SourceDir)) {
        throw 'SourceDir is required (pass the Release build output directory containing YTDLPGUI.exe).'
    }

    $SourceDir = [System.IO.Path]::GetFullPath($SourceDir).TrimEnd('\')
    if (-not (Test-Path -LiteralPath $SourceDir -PathType Container)) {
        throw "Release output directory not found: $SourceDir"
    }

    $sourceExe = Join-Path -Path $SourceDir -ChildPath 'YTDLPGUI.exe'
    if (-not (Test-Path -LiteralPath $sourceExe -PathType Leaf)) {
        throw "Compiled executable not found: $sourceExe"
    }
}

# Self-elevate via UAC if running non-elevated (e.g. from Visual Studio or dotnet build)
if (-not (Test-IsAdministrator)) {
    $tempLog = Join-Path -Path $env:TEMP -ChildPath "YTDLPGUI-deploy-$([guid]::NewGuid().ToString('N')).log"
    $argList = @(
        '-NoProfile'
        '-ExecutionPolicy', 'Bypass'
        '-File', "`"$PSCommandPath`""
        '-InstallDir', "`"$InstallDir`""
        '-LogFile', "`"$tempLog`""
    )
    if ($Uninstall) {
        $argList += '-Uninstall'
    }
    else {
        $argList += @('-SourceDir', "`"$SourceDir`"")
    }

    Write-Host "Requesting elevation (UAC) to deploy YTDLPGUI to $InstallDir..."
    try {
        $proc = Start-Process -FilePath 'pwsh.exe' -ArgumentList $argList -Verb RunAs -Wait -PassThru -WindowStyle Hidden
    }
    catch {
        # User clicked No / Cancel on the UAC prompt (Win32 error 1223)
        Write-Host 'YTDLPGUI deploy skipped (UAC prompt was cancelled).'
        exit 0
    }

    if (Test-Path -LiteralPath $tempLog) {
        Get-Content -LiteralPath $tempLog -Encoding UTF8 | ForEach-Object { Write-Host $_ }
        Remove-Item -LiteralPath $tempLog -Force -ErrorAction SilentlyContinue
    }

    if ($proc.ExitCode -eq 0) {
        Update-StartMenuShortcut -TargetDir $InstallDir -Remove:$Uninstall
    }

    exit $proc.ExitCode
}

# ==============================================================================
# Elevated Execution
# ==============================================================================
try {
    # 1. Stop any running YTDLPGUI process launched from InstallDir to release file locks
    Write-DeployLog "[1/3] Checking for running YTDLPGUI processes in $InstallDir..."
    $running = @(Get-Process -Name 'YTDLPGUI' -ErrorAction SilentlyContinue | Where-Object {
        try {
            $_.Path -and $_.Path.StartsWith($InstallDir, [System.StringComparison]::OrdinalIgnoreCase)
        }
        catch {
            $false
        }
    })

    if ($running.Count -gt 0) {
        Write-DeployLog "      Stopping $($running.Count) running instance(s)..."
        foreach ($p in $running) {
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        }
        Start-Sleep -Milliseconds 1000
    }
    else {
        Write-DeployLog '      No running installed instance found.'
    }

    if ($Uninstall) {
        if (Test-Path -LiteralPath $InstallDir -PathType Container) {
            Write-DeployLog "[2/3] Removing $InstallDir..."
            Remove-Item -LiteralPath $InstallDir -Recurse -Force
        }
        else {
            Write-DeployLog "[2/3] $InstallDir does not exist."
        }

        if (-not $LogFile) {
            Update-StartMenuShortcut -TargetDir $InstallDir -Remove
        }

        Write-DeployLog '[3/3] Uninstall complete.'
        exit 0
    }

    # 2. Mirror Release output directory into C:\Program Files\YTDLPGUI\
    if (-not (Test-Path -LiteralPath $InstallDir -PathType Container)) {
        New-Item -Path $InstallDir -ItemType Directory -Force | Out-Null
    }

    Write-DeployLog "[2/3] Mirroring '$SourceDir' -> '$InstallDir'..."
    $robocopyArgs = @(
        $SourceDir
        $InstallDir
        '/MIR'
        '/R:5'
        '/W:1'
        '/NFL', '/NDL', '/NJH', '/NJS', '/NP'
        '/XF', '*.pdb', '*.runtimeconfig.dev.json'
    )

    $roboOutput = & robocopy.exe @robocopyArgs 2>&1
    $roboExit = $LASTEXITCODE
    if ($roboExit -ge 8) {
        $details = ($roboOutput | Out-String).Trim()
        throw "robocopy failed with exit code $roboExit.`n$details"
    }

    # 3. Verify installed executable
    $installedExe = Join-Path -Path $InstallDir -ChildPath 'YTDLPGUI.exe'
    if (-not (Test-Path -LiteralPath $installedExe -PathType Leaf)) {
        throw "Deployment finished but expected executable was not found: $installedExe"
    }

    # Update Start Menu shortcut directly if already invoked elevated (not via non-elevated wrapper)
    if (-not $LogFile) {
        Update-StartMenuShortcut -TargetDir $InstallDir
    }

    Write-DeployLog "[3/3] SUCCESS: Deployed YTDLPGUI to $installedExe"
    exit 0
}
catch {
    Write-DeployLog "ERROR: $($_.Exception.Message)"
    exit 1
}
