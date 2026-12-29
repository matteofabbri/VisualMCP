# hooks — the routing guard

The server cannot ask a client to prefer its own tools: ZCode does not forward an MCP server's
`instructions` to the model. A model that has never been told otherwise does C# work with
`grep -rn`, `sed -n`, `cat` and `ls`. These files close that gap, and the installers add them
(`scripts\install.ps1` / `scripts/install.sh`, skip with `-NoHooks` / `--no-hooks`) or refresh them
on their own:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\install-hooks.ps1 -Scope zcode
powershell -ExecutionPolicy Bypass -File scripts\install-hooks.ps1 -Scope all
powershell -ExecutionPolicy Bypass -File scripts\install-hooks.ps1 -Uninstall
```

```sh
./scripts/install.sh --hooks-only --scope zcode
./scripts/install.sh --hooks-only --scope all
./scripts/install.sh --hooks-only --uninstall --scope all
```

| File | What it is | Where it is registered |
|---|---|---|
| `pre-tool-use.ps1` | Windows: a `PreToolUse` hook on the `Bash` and `Write`/`Edit` tools (matcher `Bash\|Write\|Edit\|MultiEdit\|NotebookEdit`). It reads the payload from stdin and answers with a deny decision naming the MCP tool that does the job | ZCode: `~/.zcode/cli/config.json` → `hooks.events.PreToolUse` + `hooks.enabled: true`. Claude Code: `~/.claude/settings.json` → `hooks.PreToolUse` |
| `the server binary` | Linux/macOS: the same guard, built in (`VisualMCP --hook pre-tool-use`, `src/VisualMCP/Install/RoutingGuard.cs`), registered with the same matcher. It needs no interpreter: the .NET runtime the server already needs is enough | the same two places |
| `agents-block.md` | The same routing rules stated up front, as a managed block for an instruction file | `~/.zcode/AGENTS.md` (user scope, loaded in every workspace). Claude Code does not need it: it receives the server's `instructions` |
| `../skills/visualmcp/` | The `visualmcp` skill: the routing table plus the connection ladder — when the tools are absent the session runs the installer itself, restarts the client, then proceeds. Copied into the clients' skills folders | `~/.zcode/skills/visualmcp/` and `~/.claude/skills/visualmcp/` |

The POSIX guard and the Windows script are two spellings of one decision, so a change to the rules
goes in both (the C# one has unit tests in `RoutingGuardTests`) — and in the skill, which states
the same routing as prose.

## What is denied, and when

The hook acts only when a `.sln`/`.slnx` is visible within three parent levels of the working
directory, so a non-.NET repository keeps its shell. It then denies:

- search: `grep`, `egrep`, `fgrep`, `rg`, `ag`, `ack`, `Select-String`
- line-range reads: `sed -n`
- file reads: `cat`, `head`, `tail`, `more`, `less`, `bat`, `nl`, `tac`, `Get-Content`
- listings: `ls`, `dir`, `find`, `tree`, `Get-ChildItem`
- shell file rewrites: inline `python` with a write call, `sed -i`, `cat >` / `tee` / `echo >`

The deny reason names the replacement (`find_symbol`, `find_references`, `search_text`,
`read_file`, `read_symbol`, `list_directory`, `Edit` / `Write`, …), and says that the
tools load the solution by themselves, with `load_solution` as the way out when one answers that none is loaded. The block in `agents-block.md` states the same routing up front, plus why C#
semantics (overloads, overrides, generics, partial types) need Roslyn rather than text matching.

On top of the shell, a protected `Write` is refused when it would create a file where the result
does not belong:

- any new `*.md` at the repository root that is not one of the published documents (`README`,
  `CONTRIBUTING`, `LICENSE`, `CHANGELOG`, `CODE_OF_CONDUCT`, `SECURITY`, `AUTHORS`, `NOTICE`,
  `SUPPORT`, `GOVERNANCE`, `CITATION`). A checklist, a plan, a working note named after the task
  it describes — the three files this rule was written for — reads as documentation to the next
  session while it is really a to-do list: that is a card.
- a new `*.md` in `docs/` whose name says it is a plan (`checklist`, `plan`, `backlog`, `todo`,
  `handoff`, `notes`, `gaps`, `memory`).
- a write into a memory store (`MEMORY.md`, `~/.zcode/cli/memories/…`,
  `~/.claude/projects/<slug>/memory/…`): memory is `board_remember` / `board_recall`.

Editing a document that already exists is never refused, and `create_task_checklist` /
`board_add` write a card instead of a file, so there is nothing to work around.

## What always passes

Anything that mentions a build or tooling command (`dotnet`, `msbuild`, `nuget`, `git`, `gh`,
`npm`, `node`, `python`, `docker`, `kubectl`, `cargo`, `go`, `make`, `mvn`, `curl`, …), a write
redirection to a file, or a command with the literal token **`vmcp-allow`**. The alternative for a
genuine shell case is the MCP tool `run_command`, which runs the same command and keeps it
visible in the plugin log.

## Design rules (do not break them)

- **Never fail a session.** Any error or unparsable payload exits 0 (pass).
- **Emit exactly the three keys** of the `PreToolUse` schema
  (`hookSpecificOutput.hookEventName`, `permissionDecision`, `permissionDecisionReason`); an extra
  key discards the whole answer.
- **Segments decide, not substrings.** `rm old && grep Foo` is still caught; `dotnet test | tail -3`
  keeps its build segment as the deciding one.
- **Hooks are read at session start.** Restart ZCode / Claude Code after installing or editing one.

The block in `agents-block.md` is delimited by `<!-- VisualMCP:begin/end -->`, so re-running the
installer replaces it in place instead of appending a second copy.
