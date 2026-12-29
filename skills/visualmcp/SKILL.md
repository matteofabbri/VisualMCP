---
name: visualmcp
description: Use VisualMCP for C#/.NET repository work — semantic code search and reads (find_symbol, read_symbol, search_code), compiler diagnostics, builds, tests, git and GitHub, refactoring, code-quality and security analysis, Razor/XAML, debugging, profiling, Docker and Kubernetes, and the planning board. Binary and .NET decompilation go to its companion REA (rea-agents). Installing this skill supplies instructions only; when the tools are absent, it says how to connect the server. Skip it outside .NET repositories (no .sln/.slnx in the working tree).
metadata:
  version: "2"
---

# VisualMCP

VisualMCP is a Roslyn-based MCP server for .NET solutions. When its tools are connected, route
all C# work through them instead of shell probes and hand-read files: the tools see what text
search cannot, and return structured results instead of a log tail to read again.

If the `mcp__VisualMCP__*` tools are available, go straight to the work: no setup, doctor or
registration check before a task. If they are absent, see [When the tools are absent](#when-the-tools-are-absent).

## Load the tools first when the client defers them

Claude Code can list the tools by name only, without their schemas. Calling one like that fails:
fetch the schemas with `ToolSearch`, several in ONE call, then use them for the rest of the
session. Pick the line that matches the task instead of searching one tool at a time:

| Task | `ToolSearch` query |
|---|---|
| read and navigate | `select:mcp__VisualMCP__find_symbol,mcp__VisualMCP__read_symbol,mcp__VisualMCP__find_references,mcp__VisualMCP__search_text,mcp__VisualMCP__read_files,mcp__VisualMCP__check_solution` |
| change and verify | `select:mcp__VisualMCP__get_diagnostics,mcp__VisualMCP__build_project,mcp__VisualMCP__run_affected_tests,mcp__VisualMCP__rerun_failed,mcp__VisualMCP__run_plan,mcp__VisualMCP__run_command` |
| git | `select:mcp__VisualMCP__git_status,mcp__VisualMCP__git_diff,mcp__VisualMCP__git_log,mcp__VisualMCP__git_commit,mcp__VisualMCP__git_sync` |
| plan | `select:mcp__VisualMCP__board_brief,mcp__VisualMCP__board_move,mcp__VisualMCP__board_add,mcp__VisualMCP__board_remember,mcp__VisualMCP__board_recall` |

For the areas below, take the names from the area's reference file. A name that is not found means
the installed build is older than this skill: use what the server does list.

<!-- shared:begin (hooks/agents-block.md is generated from here to shared:end; see skills/README.md) -->
## Check the solution when a tool says none is loaded

The server discovers and loads the solution under its working directory by itself, so call the
tools directly. When one answers that no solution is loaded, call `check_solution` and read
`workspaceRoot`:

- **a system folder** (`C:\Windows\system32`, a drive root): the client has no project folder, as the
  Claude desktop app does. Call `load_solution{path}` with the absolute path of the project's
  `.sln`/`.slnx`; the first one loaded fixes the workspace for the life of the server. An older
  build refuses it as outside the workspace: restart the server with `--root <repo>`;
- **the right repository**: `list_solutions{rootPath}`, then `load_solution{path}`;
- **another repository**: one server serves one workspace. Restart it there, or with `--root <repo>`.

Until a solution is loaded, the board and the semantic tools do not answer. `read_file`,
`search_text`, `list_directory` and `run_command` do, with absolute paths.

## Route the work through the tools

In a .NET repository, use these instead of shell probes or reading files by hand:

| Instead of | Call |
|---|---|
| `grep -rn ClassName` | `find_symbol` |
| `grep -rn` "who uses / who calls this" | `find_references` / `find_callers` |
| `grep -rn` "who implements this interface" | `find_implementations` / `find_derived_types` |
| "show me the body of this type/method" (you just saw its name) | `read_symbol{symbolName}` — one call instead of `search_text` + `read_file` |
| `sed -n '10,40p' file.cs`, `cat`, `head`, `tail` | `read_file{path, fromLine, toLine}` |
| reading several files, or ranges of them, whose paths you already know | `read_files{paths[], ranges[{path, fromLine, toLine}]}` — one round-trip, budgeted, per-file errors |
| `grep` for arbitrary text in any file | `search_text{pattern, path, glob, detail}` — `detail="member"` shows the declaration containing each match, `detail="file"` each file once with its outline; `patterns[]` runs several regexes in one call |
| `grep` and then reading the file to see the code | `search_text{pattern, path, detail: "member"}` (alias: `search_code{pattern, path}`) — every hit comes back as the whole declaration, one call instead of `search_text` + `read_file` |
| several DLLs or NuGet packages to read, or one package's direct dependencies | `inspect_assemblies`, `inspect_packages`; `inspect_package{dependencies: true}` for the .nuspec dependencies — one call each instead of a plural loop; for decompilation of a third-party binary, REA's `decompile_all` / `import_managed_reconstruction` |
| writing code through the pseudocode model | `metacoding{action: rewrite / insert}` (mechanical style fixes stay in `simplify_code`) |
| `ls`, `dir`, `find` | `list_directory{path}` |
| `ls -R`, `dir /s`, "walk down this tree to see the shape", "which file do I open?" | `read_tree{path, depth, pattern, summary}` — one call instead of one `list_directory` per level; `summary: true` appends a one-line synopsis per file |
| opening a type to see its members | `get_type_members` / `get_symbol_info` |
| guessing whether the code compiles | `get_diagnostics` / `build_project` — each diagnostic carries its offending source line and context, so no read follows the build |
| run only the tests a change reaches | `run_affected_tests{baseRef}` — git diff → the tests that reference the changed symbols, run in one call (`test_impact_analysis` lists them without running) |
| re-run exactly what failed in the last run | `rerun_failed` |
| one test, one class, or a raw `dotnet test --filter` | `run_test{testName?, className?, filter?}` |
| the whole suite (the pre-merge gate, slow) | `run_tests{projectFilter?, extraArgs?, timeoutSeconds?}` |
| rename / extract / move / change signature | `apply_rename`, `extract_interface`, `extract_method_candidates`, `change_signature`, `move_type` |
| stage and commit (everything, or just some files) | `git_commit{stageAll: true}` / `git_commit{paths: [...]}` — staging is part of the call, not a separate `git_stage` |
| `git add -u; git commit --amend --no-edit` / fold a fix into the last commits | `git_amend{stageTracked: true}` (message omitted = kept) / `git_squash{count, message, stageTracked: true}`, then `git_sync{action: push, force: true, confirm: true}` |
| several known steps: build, then tests, plus a diff or a changelog check | ONE `run_plan` — `dependsOn` only where a step needs another, the rest runs concurrently, and it returns when every step is done. Never several `run_command` calls in a row, never a script that chains them |
| start a database, a service or the app, call it, then stop it all | ONE `run_plan` with `container`, `service` and `http` steps: it waits until each is ready and always cleans up. Never `docker run`, `Start-Process`, `curl` and `Stop-Process` over several calls |
| start a job in the background, then `Start-Sleep` and read its output | a `run_plan` step, or `run_tests` / `build_project`: they block until the work is done (up to 3600 s). A `run_command` that opens with a sleep over 30 s is refused |
| `python - <<PY` / `sed -i` / `cat > file <<EOF` rewriting or creating a file | `Edit` / `Write` (never heredoc edits) |
| "what is missing / what's next / what do we implement" | `board_brief` — one compact call: counts, the card to pick up, every open card with its age and a stale flag. `board_audit` says which open cards this build already ships; `board_board` / `board_list` are the full and the filtered view |
| move or close several cards | `board_move{ids: [...], status, note}` — one call, one transaction, the note on every card |
| remember a fact, a decision or a constraint for the next session | `board_remember{topic, body, kind}` (pinned ones ride along in `board_brief`), read back with `board_recall{query}` — NOT a `MEMORY.md`, a note file or a chat message |

Non-C# files (JSON, YAML, logs, scripts) keep normal tools. Build, test and git go through
their tools (`build_project`, `run_tests`, `git_*`). For a shell form the hook denies and that
is genuinely required (binary files, counting, complex pipes), call the MCP tool `run_command`
with that ONE command; two or more commands, or anything you would wait for, go in one
`run_plan`. `run_command` says in its note when a script should have been a `run_plan`.

## Rules

- A `PreToolUse` hook (installed by the script installers) denies `grep`, `rg`, `sed -n`,
  `cat`, `head`, `tail`, `ls`, `find`, `Select-String`, `Get-Content` and `Get-ChildItem`
  inside .NET repositories, plus every shell file write (inline `python`, `sed -i`,
  `cat >`/`tee`/`echo >`). It replies with the tool to use instead. Do not retry the same
  command: switch to the tool. The literal token `vmcp-allow` keeps a command deliberately.
- Prefer `build_project` / `run_tests` / `git_status` / `git_diff` / `git_log` over piping
  `dotnet build`, `dotnet test` or `git` through `grep`/`tail`: the MCP tools return
  structured errors and results instead of a log tail you have to read again.
- After changing code, run `run_affected_tests` first: it derives the tests from the diff, so
  the suite you run is the one the change reaches. Use `rerun_failed` to repeat a failure,
  `run_test` for one test or class, and `run_tests` for the whole suite — that is the pre-merge
  gate, not the loop you run after every edit.
- At the start of work on a solution, read `read_project_docs` (README/docs) before code.
- C# semantics (overloads, overrides, generics, partial types, interface dispatch) are
  invisible to text search: call the semantic tool instead of inferring from grep output.
- The board is the source of truth for what is missing and what comes next. When the user
  asks what is missing, what comes next or what to implement, call `board_brief` first —
  it answers in one call. Memory notes, `docs/gaps.md` and any backlog file are historical
  records: never answer that question by reading one of them. `board_audit{close: true}`
  records the evidence and closes the cards this build already ships. Keep the board alive as you
  work: `board_move{status: in_progress}` when you start, `board_move{status: done, note:
  <evidence>}` when you finish, `board_add` for work you discover.
- Persistent memory lives on the board: a fact, a decision or a constraint goes to
  `board_remember{topic, body, kind}` and is read back with `board_recall{query}`. Do not
  write `MEMORY.md`, a `*.md` handoff/plan/backlog file or a chat promise as the place a
  later session is meant to find something. Notes another client keeps under
  `~/.claude/projects/<slug>/memory` (or `~/.zcode/cli/memories`) are imported onto the
  board at startup, and `read_project_docs` reports what moved.
- For multi-step work, `create_task_checklist{title, steps}` puts ONE card on the board
  with the steps as a checklist (a file is not written), and `update_task_checklist{id,
  done: [...]}` ticks them off; `board_add{title, steps: [...]}` does the same on a card
  you describe yourself.
- Never create a `.md` at the repository root unless it is one of the published documents
  (README, CONTRIBUTING, LICENSE, CHANGELOG, ...): a checklist, a plan or a working note
  named after the task it describes is a card, and the hook refuses the write.
  Documentation goes under `docs/`.
<!-- shared:end -->

## Areas with their own reference

Read the file when the task enters the area, not before:

| Task | Reference |
|---|---|
| dead code, smells, complexity, security, architecture, test quality, "did this branch make it worse" | [analysis](references/analysis.md) |
| `.cshtml`, `.razor`, `.xaml`, `.axaml` | [Razor and XAML](references/razor-and-xaml.md) |
| step through code, inspect a stopped process, find who writes a field | [debugging](references/debugging.md) |
| slow, memory grows, threads blocked, N+1 queries | [profiling](references/profiling.md) |
| containers, compose, manifests, a cluster, Helm | [Docker and Kubernetes](references/docker-and-kubernetes.md) |
| pull requests, issues, releases, Actions, reviewing a diff | [GitHub and review](references/github-and-review.md) |
| a `.dll`, `.exe` or native binary to decompile | [REA](references/rea.md) |

For anything else, `capability_report` lists every tool of the running build by area.

## When the tools are absent

Installing this skill does not register the server. Connect it once, from a checkout of the
repository, with the scope of the client in use:

| Client | Windows | Linux / macOS |
|---|---|---|
| Claude Code | `powershell -ExecutionPolicy Bypass -File scripts\install.ps1 -Scope user` | `./scripts/install.sh --scope user` |
| ZCode | `powershell -ExecutionPolicy Bypass -File scripts\install.ps1 -Scope zcode` | `./scripts/install.sh --scope zcode` |
| both | `powershell -ExecutionPolicy Bypass -File scripts\install.ps1` | `./scripts/install.sh` |

`-Scope zcode` does not register anything in Claude Code, and `-Scope user` nothing in ZCode. Both
`user` and the default also register the server in the Claude desktop app.

Then tell the user to RESTART the client: configuration and hooks are read at session start, and
retrying the call does not make the tools appear. Verify with `check_solution`.

[Connection and recovery](references/connection-and-recovery.md) has the rest: other scopes, an
install without a checkout, the plugin, what the installer writes, and the ladder for each blocker
(a call the hook denies, a timeout, a stale build). Read it before a second repair attempt, and keep
doing useful work that does not depend on the broken call. Never install an SDK or an engine to
repair a registration.
