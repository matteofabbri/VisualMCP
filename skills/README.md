# skills

| Skill | Installed by | What it does |
|---|---|---|
| `visualmcp` | `scripts\install.ps1` / `scripts/install.sh`, the plugin, or a copy of the folder into `~/.zcode/skills/` or `~/.claude/skills/` | The front door, for C#/.NET repository work: which tool replaces which shell probe, the board and memory rules, and how to connect the server when its tools are absent. One [reference file](visualmcp/references/) per area (analysis, Razor and XAML, debugging, profiling, Docker and Kubernetes, GitHub, REA, connection), read only when needed. See its [SKILL.md](visualmcp/SKILL.md) |
| `vs-init` | the plugin, or a copy | `/vs-init [solution]` writes or refreshes a short `VisualMCP` section in the project's `CLAUDE.md`, for a team that commits its routing |
| `vs-load` | the plugin, or a copy | `/vs-load <solution or directory>` loads a solution and summarises its projects |

The `visualmcp` skill sends binary and .NET decompilation to **REA** (`rea-agents`). The script
installers install it (`scripts/install-rea.*`); a plugin install cannot, so the skill names the one
command that does.

## One source for the routing

The routing table and the rules are written once, in `visualmcp/SKILL.md`, between `shared:begin` and
`shared:end`. `hooks/agents-block.md`, which the installers put in ZCode's `AGENTS.md`, is generated
from that part: do not edit it. After changing the skill, regenerate it and run the checks:

```powershell
$env:VISUALMCP_UPDATE_AGENTS_BLOCK = '1'
dotnet test src/VisualMCP.Tests --filter SkillDocumentTests
Remove-Item Env:VISUALMCP_UPDATE_AGENTS_BLOCK
```

`SkillDocumentTests` fails when the block is out of date, when a skill names a tool this build does
not have, when a link is broken, and when a document states the wrong number of tools. The guard
(`hooks/pre-tool-use.ps1` and `RoutingGuard.cs`) is code, so a change to what it denies still goes
there too.
