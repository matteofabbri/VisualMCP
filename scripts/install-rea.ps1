<#
.SYNOPSIS
    Ensures REA (the `rea-agents` npm package) is available, because the VisualMCP
    skill depends on it — including the Node.js runtime REA needs. Called by
    scripts\install.ps1; runnable on its own.

.DESCRIPTION
    Resolution order:

      1. a `rea` already on PATH that answers `--version` is used as it is;
      2. otherwise a private, per-user install is prepared under
         %LOCALAPPDATA%\VisualMCP\tools:
           - Node.js at the pinned version below, downloaded from nodejs.org,
             verified against the published SHA-256 and never added to PATH;
           - `rea-agents` installed beside it with that Node's npm;
      3. REA's own `rea setup --yes` registers it with each detected Claude client
         and installs its workflow skill;
      4. ZCode is not one of REA's supported clients, so this script registers
         `<node> <rea.mjs> mcp` in ~/.zcode/cli/config.json itself.

    Non-fatal by design: a machine that cannot download keeps a working VisualMCP
    and is told what failed. It never touches a system-wide Node.js, a JDK, Ghidra
    or Hopper.

.PARAMETER Check
    Report what would be used and stop. Nothing is downloaded, installed or written.

.PARAMETER Remove
    Undo what this script set up: the `mcp.servers.rea` entry in ZCode, the private
    `rea-agents` folder and the private Node.js it downloaded. A globally installed
    `rea` and REA's registrations in other clients are left alone; the message says so.

.PARAMETER NodeVersion
    Node.js version to fetch when none on this machine satisfies REA's floor
    (default: 24.22.1, which REA 6.10 supports).

.PARAMETER ReaVersion
    npm version spec for `rea-agents` (default: latest).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\install-rea.ps1 -Check

.NOTES
    Exit codes: 0 = REA usable (already or after installing); 2 = not available
    (the reason and the remediation are printed). scripts\install.ps1 treats 2 as
    a warning.
#>
param(
    [switch]$Check,
    [switch]$Remove,
    [string]$NodeVersion = '24.22.1',
    [string]$ReaVersion = 'latest'
)

$ErrorActionPreference = 'Stop'

# REA 6.10 accepts Node ^22.23.4 || ^24.22.1 || >=26.12.1; the pinned download meets it.
$SupportedNode = @(
    @{ Major = 22; Minor = 23; Patch = 4 },
    @{ Major = 24; Minor = 22; Patch = 1 },
    @{ Major = 26; Minor = 12; Patch = 1 }
)

$ToolsRoot = Join-Path $env:LOCALAPPDATA 'VisualMCP\tools'
$ReaDirectory = Join-Path $ToolsRoot 'rea'
$ZCodeConfigFile = Join-Path $env:USERPROFILE '.zcode\cli\config.json'
$ZCodeConfigDir = Join-Path $env:USERPROFILE '.zcode\cli'

function Get-CommandPath([string]$Name) {
    $cmd = Get-Command $Name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

function Write-JsonObject([string]$Path, $Object) {
    $dir = Split-Path -Parent $Path
    if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    # BOM-less UTF-8: both ZCode and Claude Code reject a JSON file that starts with a BOM.
    $json = $Object | ConvertTo-Json -Depth 32
    [System.IO.File]::WriteAllText($Path, $json, (New-Object System.Text.UTF8Encoding($false)))
}

function Read-JsonObject([string]$Path) {
    if (-not (Test-Path $Path)) { return [PSCustomObject]@{} }
    $raw = Get-Content $Path -Raw
    if ([string]::IsNullOrWhiteSpace($raw)) { return [PSCustomObject]@{} }
    return $raw | ConvertFrom-Json
}

# True when a node --version line ("v24.22.1") satisfies REA's floor.
function Test-NodeSupported([string]$Version) {
    if ($Version -notmatch 'v?(\d+)\.(\d+)\.(\d+)') { return $false }
    $major = [int]$Matches[1]; $minor = [int]$Matches[2]; $patch = [int]$Matches[3]

    # ^22.x / ^24.x: same major and at least the floor; 26+: at least 26.12.1.
    foreach ($floor in $SupportedNode) {
        if ($major -eq $floor.Major -and $minor -eq $floor.Minor -and $patch -ge $floor.Patch) { return $true }
        if ($major -eq $floor.Major -and $minor -gt $floor.Minor) { return $true }
        if ($major -ge 27) { return $true }
    }
    return $false
}

# A runnable CLI answers --version; the 2>&1 redirection turns a native stderr line into
# an error record, which Stop would make terminating, so the probe restores the preference.
function Test-Runnable([string]$Command, [string[]]$Arguments, [ref]$Refusal) {
    $Refusal.Value = $null
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $Command @Arguments 2>&1
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $previous
    }

    if ($code -eq 0) {
        $line = $output | Where-Object { "$_".Trim() } | Select-Object -First 1
        if ($line) { return ([string]$line).Trim() }
        $Refusal.Value = "$Command produced no output"
        return $null
    }

    $Refusal.Value = (($output | Where-Object { "$_".Trim() } | Select-Object -First 1) -as [string])
    return $null
}

function Get-PlatformLabel {
    $architecture = switch ($env:PROCESSOR_ARCHITECTURE) {
        'ARM64' { 'arm64' }
        default { 'x64' }
    }
    return "win-$architecture"
}

# Downloads the official Node distribution for this host, verifies it against the
# SHASUMS256.txt published beside it, and extracts it under the per-user tools root.
function Install-PrivateNode([string]$Version) {
    $platform = Get-PlatformLabel
    $name = "node-v$Version-$platform"
    $directory = Join-Path $ToolsRoot $name
    $nodeExe = Join-Path $directory 'node.exe'
    if (Test-Path $nodeExe) { return @{ Node = $nodeExe; Npm = (Join-Path $directory 'npm.cmd'); Directory = $directory } }

    $base = "https://nodejs.org/dist/v$Version"
    $archive = "$name.zip"
    $archivePath = Join-Path $ToolsRoot $archive

    New-Item -ItemType Directory -Path $ToolsRoot -Force | Out-Null
    Write-Host "    Node    ... downloading $base/$archive" -ForegroundColor Cyan
    Invoke-WebRequest -Uri "$base/$archive" -OutFile $archivePath -UseBasicParsing

    $sums = (Invoke-WebRequest -Uri "$base/SHASUMS256.txt" -UseBasicParsing).Content
    $expected = ($sums -split "`n" | Where-Object { $_ -match "\s$([regex]::Escape($archive))\s*$" } | Select-Object -First 1)
    if (-not $expected) { throw "SHASUMS256.txt does not list $archive" }
    $expectedHash = ($expected -split '\s+')[0].ToUpperInvariant()
    $actualHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $archivePath).Hash.ToUpperInvariant()
    if ($actualHash -ne $expectedHash) {
        Remove-Item -LiteralPath $archivePath -Force -ErrorAction SilentlyContinue
        throw "the SHA-256 of $archive does not match nodejs.org ($actualHash vs $expectedHash)"
    }

    $staging = Join-Path $ToolsRoot "extract-$([Guid]::NewGuid().ToString('N'))"
    try {
        Expand-Archive -LiteralPath $archivePath -DestinationPath $staging -Force
        Move-Item -LiteralPath (Join-Path $staging $name) -Destination $directory -Force
    } finally {
        Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $archivePath -Force -ErrorAction SilentlyContinue
    }

    return @{ Node = $nodeExe; Npm = (Join-Path $directory 'npm.cmd'); Directory = $directory }
}

# Installs rea-agents into a private prefix with the given npm, and returns the Node
# command line that runs it. Nothing is added to PATH and nothing is installed globally.
# A named version that differs from the installed one reinstalls, so -ReaVersion is an
# upgrade path; 'latest' leaves an existing install alone (repeat runs stay offline).
function Install-PrivateRea($Node) {
    $reaModule = Join-Path $ReaDirectory 'node_modules\rea-agents\scripts\rea.mjs'
    $packageJson = Join-Path $ReaDirectory 'node_modules\rea-agents\package.json'

    $installedVersion = $null
    if (Test-Path $packageJson) {
        try { $installedVersion = (Get-Content $packageJson -Raw | ConvertFrom-Json).version } catch { }
    }

    $install = -not (Test-Path $reaModule)
    if (-not $install -and $ReaVersion -ne 'latest' -and $installedVersion -and $installedVersion -ne $ReaVersion) {
        Write-Host "    REA     ~ installed $installedVersion, requested $ReaVersion; reinstalling" -ForegroundColor DarkYellow
        $install = $true
    }

    if ($install) {
        New-Item -ItemType Directory -Path $ReaDirectory -Force | Out-Null
        Write-Host "    REA     ... installing rea-agents@$ReaVersion into $ReaDirectory" -ForegroundColor Cyan
        & $Node.Npm install --prefix $ReaDirectory --no-fund --no-audit "rea-agents@$ReaVersion"
        if ($LASTEXITCODE -ne 0) { throw "npm install --prefix exited $LASTEXITCODE" }
    }

    return @{ Node = $Node.Node; Script = $reaModule }
}

# Undo what this script created. REA's registrations in other clients were written by
# REA's own setup, which owns their removal (`rea uninstall`), and a globally installed
# rea is the operator's; both are named in the message instead of being touched.
function Remove-ReaSetup {
    if (Test-Path $ZCodeConfigDir) {
        $cfg = Read-JsonObject $ZCodeConfigFile
        $servers = if ($cfg.PSObject.Properties['mcp']) { $cfg.mcp.PSObject.Properties['servers'] } else { $null }
        if ($servers -and $servers.Value.PSObject.Properties['rea']) {
            $servers.Value.PSObject.Properties.Remove('rea')
            Write-JsonObject $ZCodeConfigFile $cfg
            Write-Host "    ZCode   <- removed mcp.servers.rea from $ZCodeConfigFile" -ForegroundColor Yellow
        }
    }

    if (Test-Path $ReaDirectory) {
        Remove-Item -LiteralPath $ReaDirectory -Recurse -Force
        Write-Host "    REA     <- removed $ReaDirectory" -ForegroundColor Yellow
    }

    $nodeDirectory = Join-Path $ToolsRoot "node-v$NodeVersion-$(Get-PlatformLabel)"
    if (Test-Path $nodeDirectory) {
        Remove-Item -LiteralPath $nodeDirectory -Recurse -Force
        Write-Host "    Node    <- removed $nodeDirectory" -ForegroundColor Yellow
    }

    if (Test-Path $ToolsRoot -PathType Container) {
        $left = Get-ChildItem -LiteralPath $ToolsRoot -Force -ErrorAction SilentlyContinue
        if (-not $left) { Remove-Item -LiteralPath $ToolsRoot -Force -ErrorAction SilentlyContinue }
    }

    Write-Host "    note    REA's registrations in other clients are removed by 'rea uninstall'; a global rea is untouched." -ForegroundColor DarkYellow
}

# The clients VisualMCP installs for that REA also supports. REA's own --all-detected
# stops with needs_human when it detects none, which is not a failure: ZCode is
# registered below either way.
function Get-ReaClients {
    $clients = @()
    if ((Get-Command claude -ErrorAction SilentlyContinue) -or
        (Test-Path (Join-Path $env:USERPROFILE '.claude.json'))) {
        $clients += 'claude_code'
    }
    if (Test-Path (Join-Path $env:APPDATA 'Claude\claude_desktop_config.json')) {
        $clients += 'claude_desktop'
    }
    return $clients
}

# REA's setup registers it with a client and installs its skill there; it is idempotent,
# so running it again is the documented way to refresh a registration. <PrefixArguments>
# is what a runner needs before its own arguments (the .mjs path for a node runner).
function Invoke-ReaSetup([string]$Command, [string[]]$PrefixArguments) {
    $clients = Get-ReaClients
    if ($clients.Count -eq 0) {
        Write-Host "    REA     ~ no REA-supported client on this machine; only the ZCode registration is written" -ForegroundColor DarkYellow
        return $true
    }

    $arguments = @($PrefixArguments) + @('setup', '--yes')
    foreach ($client in $clients) { $arguments += @('--client', $client) }
    Write-Host "    REA     ... rea setup --yes --client $($clients -join ' --client ')" -ForegroundColor Cyan
    & $Command @arguments
    if ($LASTEXITCODE -ne 0) {
        Write-Host "    REA     ~ 'rea setup' exited $LASTEXITCODE; run 'rea setup' yourself to finish." -ForegroundColor DarkYellow
        return $false
    }
    return $true
}

# ZCode is outside REA's supported client list, so its registration is written here.
# <Command> + <PrefixArguments> + 'mcp' is the stdio server a client launches.
function Register-ZCodeRea([string]$Command, [string[]]$PrefixArguments) {
    if (-not (Test-Path $ZCodeConfigDir)) { return $false }

    $cfg = Read-JsonObject $ZCodeConfigFile
    if (-not $cfg.PSObject.Properties['mcp']) {
        $cfg | Add-Member -MemberType NoteProperty -Name 'mcp' -Value ([PSCustomObject]@{})
    }
    if (-not $cfg.mcp.PSObject.Properties['servers']) {
        $cfg.mcp | Add-Member -MemberType NoteProperty -Name 'servers' -Value ([PSCustomObject]@{})
    }

    $existing = $cfg.mcp.servers.PSObject.Properties['rea']
    if ($existing) {
        Write-Host "    ZCode   = mcp.servers.rea already registered" -ForegroundColor DarkYellow
        return $true
    }

    $cfg.mcp.servers | Add-Member -MemberType NoteProperty -Name 'rea' -Value ([PSCustomObject]@{
        type      = 'stdio'
        command   = $Command
        args      = @($PrefixArguments) + @('mcp')
        # REA's long analyses outlast the client's default per-call limit.
        timeoutMs = 900000
    })
    Write-JsonObject $ZCodeConfigFile $cfg
    Write-Host "    ZCode   -> $ZCodeConfigFile (mcp.servers.rea)" -ForegroundColor Green
    return $true
}

# A PATH shim on Windows resolves to rea.ps1, which a client cannot launch as stdio;
# the .cmd beside it is the executable form. Elsewhere the shim is the executable.
function Resolve-ReaLauncher([string]$Path) {
    if ($Path -match '\.ps1$') {
        $cmdShim = [System.IO.Path]::ChangeExtension($Path, '.cmd')
        if (Test-Path $cmdShim) { return $cmdShim }
    }
    return $Path
}

# --- resolve what is already there -----------------------------------------
if ($Remove) {
    Remove-ReaSetup
    exit 0
}

$rea = Get-CommandPath 'rea'
if ($rea) {
    $refusal = $null
    $version = Test-Runnable $rea @('--version') ([ref]$refusal)
    if ($version) {
        $launcher = Resolve-ReaLauncher $rea
        Write-Host "    REA     = installed: $version" -ForegroundColor Green
        if ($Check) { exit 0 }
        if (-not (Invoke-ReaSetup $launcher @())) { exit 2 }
        [void](Register-ZCodeRea $launcher @())
        Write-Host "    REA     = ready" -ForegroundColor Green
        exit 0
    }

    $nodeLine = if (Get-CommandPath 'node') { (& node --version 2>$null) } else { 'not on PATH' }
    Write-Host "    REA     ~ the 'rea' on PATH does not run (Node.js $nodeLine):" -ForegroundColor DarkYellow
    if ($refusal) { Write-Host "              $refusal" -ForegroundColor DarkYellow }
    Write-Host "              falling back to a private install under $ToolsRoot" -ForegroundColor DarkYellow
}

# --- private Node + private rea-agents -------------------------------------
$node = Get-CommandPath 'node'
$nodeVersionLine = if ($node) { (& $node --version 2>$null) } else { '' }
$nodeSupported = $nodeVersionLine -and (Test-NodeSupported $nodeVersionLine)

if ($Check) {
    $privateNode = Join-Path (Join-Path $ToolsRoot "node-v$NodeVersion-$(Get-PlatformLabel)") 'node.exe'
    $privateRea = Join-Path $ReaDirectory 'node_modules\rea-agents\scripts\rea.mjs'

    if (Test-Path $privateNode) {
        $privateVersion = (& $privateNode --version 2>$null)
        Write-Host "    Node    = $privateVersion (private install, $ToolsRoot)" -ForegroundColor Green
        if (Test-Path $privateRea) {
            if (Test-Runnable $privateNode @($privateRea, '--version') ([ref]$null)) {
                Write-Host "    REA     = present (private install)" -ForegroundColor Green
                exit 0
            }
        }
        Write-Host "    REA     ~ the private Node is present but rea-agents is not; a run would install it" -ForegroundColor DarkYellow
        exit 2
    }

    if ($nodeSupported) {
        Write-Host "    Node    = $nodeVersionLine (supported)" -ForegroundColor Green
        Write-Host "    REA     ~ not installed; a run would install rea-agents privately under $ReaDirectory" -ForegroundColor DarkYellow
    } else {
        $found = if ($nodeVersionLine) { "$nodeVersionLine (below REA's floor)" } else { 'not installed' }
        Write-Host "    Node    ~ $found; a run would download Node.js v$NodeVersion into $ToolsRoot" -ForegroundColor DarkYellow
    }
    exit 2
}

try {
    if ($nodeSupported) {
        $npm = Get-CommandPath 'npm'
        if (-not $npm) { throw "Node.js $nodeVersionLine is on PATH but npm is not; install Node.js $NodeVersion with npm" }
        $nodeRuntime = @{ Node = $node; Npm = $npm; Directory = (Split-Path -Parent $node) }
    } else {
        if ($nodeVersionLine) {
            Write-Host "    Node    ~ $nodeVersionLine is below REA's floor; fetching v$NodeVersion" -ForegroundColor DarkYellow
        }
        $nodeRuntime = Install-PrivateNode $NodeVersion
        $installed = & $nodeRuntime.Node --version 2>$null
        Write-Host "    Node    = $installed ($($nodeRuntime.Directory))" -ForegroundColor Green
    }

    $private = Install-PrivateRea $nodeRuntime
    $reaVersion = Test-Runnable $private.Node @($private.Script, '--version') ([ref]$null)
    if (-not $reaVersion) {
        Write-Host "    REA     ~ the private install does not run; re-run this script or check $ReaDirectory" -ForegroundColor DarkYellow
        exit 2
    }

    Write-Host "    REA     = $reaVersion (private install)" -ForegroundColor Green
    if (-not (Invoke-ReaSetup $private.Node @($private.Script))) { exit 2 }
    [void](Register-ZCodeRea $private.Node @($private.Script))
    Write-Host "    REA     = ready" -ForegroundColor Green
    exit 0
} catch {
    Write-Host "    REA     ~ could not prepare the private install: $($_.Exception.Message)" -ForegroundColor DarkYellow
    Write-Host "              install Node.js $NodeVersion yourself, then re-run this script." -ForegroundColor DarkYellow
    exit 2
}
