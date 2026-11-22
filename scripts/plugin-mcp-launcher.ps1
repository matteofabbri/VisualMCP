# VisualMCP plugin MCP launcher (Windows).
#
# A plugin install ships this repository, not the published build, so the client cannot
# start the server from the plugin root alone. The launcher launches the build the script
# installer published (VISUALMCP_PLUGIN_EXE overrides, then the standard install
# locations), forwarding stdin/stdout unchanged: the server speaks stdio through here.
#
# When nothing is installed it exits 1 with a repair message instead of starting half a
# server; the skill's connection-and-recovery reference carries the same ladder.
#
# The skill also depends on REA (rea-agents) for binary and .NET decompilation. A plugin
# install cannot install an npm package, so a missing REA is reported once on stderr and the
# server still starts: VisualMCP's own tools work, the binary route is what is unavailable.

$ErrorActionPreference = 'Stop'

$candidates = @()
if ($env:VISUALMCP_PLUGIN_EXE) { $candidates += $env:VISUALMCP_PLUGIN_EXE }
if ($env:USERPROFILE) {
    $candidates += (Join-Path $env:USERPROFILE '.zcode\mcp-servers\VisualMCP\app\VisualMCP.exe')
    $candidates += (Join-Path $env:USERPROFILE '.claude\mcp-servers\VisualMCP\app\VisualMCP.exe')
}

$exe = $null
foreach ($candidate in $candidates) {
    if ($candidate -and (Test-Path -LiteralPath $candidate)) { $exe = $candidate; break }
}

if (-not $exe) {
    [Console]::Error.WriteLine('VisualMCP plugin: runtime is missing; run scripts\install.ps1 once (checkout + .NET 10 SDK), then disable and re-enable the plugin.')
    exit 1
}

# REA is the skill's other half; its absence is reported once, never fatal. A private
# install (what scripts\install-rea.ps1 prepares) counts: it is not on PATH.
$reaPrivate = Join-Path $env:LOCALAPPDATA 'VisualMCP\tools\rea\node_modules\rea-agents\scripts\rea.mjs'
if (-not (Get-Command rea -ErrorAction SilentlyContinue) -and -not (Test-Path $reaPrivate)) {
    [Console]::Error.WriteLine('VisualMCP plugin: REA (rea-agents) is not installed, so binary and .NET decompilation are unavailable. Run scripts\install.ps1 (or scripts\install-rea.ps1), then restart the client.')
}

& $exe @args
exit $LASTEXITCODE
