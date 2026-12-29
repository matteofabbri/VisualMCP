# REA: binaries and .NET decompilation

[Skill](../SKILL.md) › REA

Binary work and .NET decompilation belong to **REA**
(the `rea-agents` npm package, MCP server `rea`), and the script installers install it
together with VisualMCP — `scripts/install.ps1` / `scripts/install.sh` call
`scripts/install-rea.ps1` / `scripts/install-rea.sh`. That step uses a `rea` already on
PATH when it runs; otherwise it prepares a **private, per-user install** under the
VisualMCP tools directory (`%LOCALAPPDATA%\VisualMCP\tools` on Windows,
`~/.local/share/visualmcp/tools` on Linux, `~/Library/Application Support/VisualMCP/tools`
on macOS): Node.js at a pinned version (24.22.1, within REA's floor), downloaded from
nodejs.org and verified against its published SHA-256, with `rea-agents` installed beside
it by that Node's npm. Nothing global, nothing added to PATH. REA's own `rea setup --yes`
then registers it with each detected Claude client, and `rea mcp` is registered in ZCode
(ZCode is outside REA's own client list). `-NoRea` / `--no-rea` opts out.

A plugin (marketplace) install cannot install anything: after it, run once
`npx -y rea-agents@latest setup --yes --client claude_code` (or `--all-detected`, which
configures every client REA detects), then restart the client — that path needs a Node.js
within REA's floor already on PATH.

When `mcp__rea__*` tools are absent while REA is installed, restart the client; when REA
itself is missing, the exact remediation is the command above. Do not reimplement binary
analysis with shell probes.

A download that cannot happen (no network, a blocked host) is reported and does not fail
the VisualMCP install: say what failed and stop, do not fetch a Node.js from anywhere but
nodejs.org.

REA's .NET decompilation follows REA's own policy: the engine is the operator's
`ilspycmd` (absolute path in `REA_ILSPY_CMD_PATH`), it is never installed or upgraded by
setup, and the C# it produces is imported as a non-canonical reconstruction
(`import_managed_reconstruction`). Do not install a decompiler to work around a missing
one; report the missing path instead.

| Instead of | Call |
|---|---|
| inspecting an assembly's metadata, strings or references by hand | `inspect_managed_artifact`, `inspect_managed_members` |
| comparing two builds of the same assembly | `compare_managed_members` |
| recording decompiled C# as evidence | `import_managed_reconstruction` (REA verifies it against member Evidence) |
| decompiling a native binary or scripting Ghidra read-only | `decompile_all`, `batch_decompile` |
| capturing native UI or call behaviour | `observe_native_calls`, `observe_native_ui` |

REA is stateless: it inspects binaries and returns evidence; it never writes VisualMCP's
store.

## REA is absent

`mcp__rea__*` tools are missing. The visualmcp skill depends on REA for binary and .NET
decompilation, and the installers install it (`scripts/install-rea.ps1` /
`scripts/install-rea.sh`, skippable with `-NoRea` / `--no-rea`):

1. **Installed, client not restarted.** Registration is read at session start: restart the
   client.
2. **Not installed.** From a checkout run `scripts/install-rea.ps1` (or
   `./scripts/install-rea.sh`). It uses a `rea` already on PATH when that one runs;
   otherwise it downloads Node.js v24.22.1 from nodejs.org (SHA-256 verified against the
   published `SHASUMS256.txt`) into the VisualMCP tools directory — `%LOCALAPPDATA%\VisualMCP\tools`,
   `~/.local/share/visualmcp/tools` or `~/Library/Application Support/VisualMCP/tools` — and
   installs `rea-agents` privately beside it with that Node's npm. Nothing global, nothing on
   PATH. Without a checkout: `npx -y rea-agents@latest setup --yes --client claude_code`
   (or `--all-detected`), which needs a Node.js within REA's floor (`^22.23.4` / `^24.22.1`
   / `>=26.12.1`) already on PATH.
3. **The download cannot happen** (offline, nodejs.org blocked, no checksum tool). The
   script says which step failed and exits without touching the system: say so and stop.
   VisualMCP works without REA; only the binary and decompilation routes are unavailable.
   Do not fetch Node.js from anywhere but nodejs.org.

REA's decompiler is the operator's own `ilspycmd` (absolute path in
`REA_ILSPY_CMD_PATH`). Setup never installs or upgrades it: when it is missing, report the
missing path instead of installing a decompiler.
