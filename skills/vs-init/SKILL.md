---
name: vs-init
description: Set up a .NET repository to work through VisualMCP - writes or updates the CLAUDE.md in the working directory so Claude prefers the VisualMCP tools over grep and shell for C# work. Use when the user runs /vs-init or asks to initialise a repository for VisualMCP.
---

# vs-init

Writes a short `VisualMCP` section into the project's `CLAUDE.md`, for a team that wants the
routing committed with the repository. On a machine where the `visualmcp` skill is installed it is
optional: the skill already carries the full routing.

## Usage

`/vs-init`

With several solutions in the repository, name the one to use:

`/vs-init MyApp.sln`

## Instructions

1. Work in the current directory. If the user gave a solution path, use it, relative to the
   repository root. Otherwise call `list_solutions`: with one result use that; with several, use the
   one at the root, or ask.
2. If `CLAUDE.md` contains the heading `## VisualMCP`, replace that section, up to the next `## `
   heading, with the block below. This also updates the block of an older version. Leave everything
   else as it is.
3. Otherwise append the block to `CLAUDE.md`, or create the file with it.
4. Replace `{{SOLUTION}}`, then tell the user which file changed. If the `mcp__VisualMCP__*` tools are
   absent, point to the `visualmcp` skill, which connects the server.

## Block

```
## VisualMCP

C# work in this repository goes through the `VisualMCP` MCP server, not through grep, shell or
hand-read files. The solution is `{{SOLUTION}}`. The server loads it by itself; call `load_solution`
with its absolute path only when a tool answers that no solution is loaded.

| To | Use |
|---|---|
| find a type or member, read its body | `find_symbol`, `read_symbol` |
| see who uses, calls or implements it | `find_references`, `find_callers`, `find_implementations` |
| search text and get the declaration around it | `search_text{detail: "member"}` |
| check that it compiles | `get_diagnostics`, `build_project` |
| test a change / the whole suite | `run_affected_tests` / `run_tests` |
| rename or change a signature | `apply_rename`, `change_signature` |
| know what to do next | `board_brief` |

Files that are not C# keep the normal tools.
```
