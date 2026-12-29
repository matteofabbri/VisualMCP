# Profiling

[Skill](../SKILL.md) › profiling

Measure before changing code for speed. The tools read a live .NET process; no external
`dotnet-trace` or `dotnet-counters` is needed. Find the process with `profile_processes`.

## Start from the symptom: one call, one verdict

| Symptom | Call |
|---|---|
| "it is slow" | `profile_slowdown` — CPU, GC, I/O wait, sync-over-async or lock, ranked |
| "memory keeps growing" | `profile_memory_growth`, then `profile_retention` for what keeps a type alive |
| "it stops answering under load" | `profile_threadpool` |
| "I don't know" | `profile_diagnose` — counters, trace, stacks and heap together |
| "did my change help?" | `profile_review_change`, or `profile_compare` on two traces or heaps |

## Then the detail

| Detail | Call |
|---|---|
| hot methods, then the line inside one | `profile_hotpaths`, `profile_hotlines` |
| why that code costs what it costs | `profile_root_cause` |
| who allocates | `profile_allocations` |
| database commands, N+1 | `profile_database` |
| awaits, blocked I/O | `profile_async`, `profile_io` |
| compare two snippets, no process needed | `quick_benchmark` |

## Rules

- Profile a Release build under a realistic load. A trace of an idle process says nothing.
- Keep the trace path a call returns: the other tools accept it, so one capture answers several
  questions.
- `profile_dump` and `profile_heap` pause the process, and a dump contains its memory, secrets
  included. Ask before using them on anything that is not a development process.
