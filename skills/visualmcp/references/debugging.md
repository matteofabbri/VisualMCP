# Debugging

[Skill](../SKILL.md) › debugging

A real debugger (netcoredbg). A session lives across calls, so a stop between two calls is still
there. Prefer it to adding `Console.WriteLine` and running again.

## The usual path

1. `debug_status`. If the adapter is missing, `debug_install` downloads it: ask the user first.
2. Start with the breakpoints in the same call. For a failing test, `debug_test{testName, breakpoints}`;
   for an app, `debug_launch{projectName, breakpoints}` after `build_project`; for a running process,
   `debug_attach`. The call returns the `sessionId` and waits for the first stop.
3. At a stop: `debug_stack`, `debug_variables`, `debug_evaluate`.
4. Move with `debug_step` or `debug_continue`; both wait for the next stop.
5. `debug_terminate` when done. `debug_sessions` lists what was left open.

## Choosing the breakpoint

| You know | Call |
|---|---|
| file and line, a condition, a hit count | `debug_breakpoints` |
| only the method name | `debug_function_breakpoints` |
| "this field has a wrong value, who wrote it?" | `debug_data_breakpoints` |
| the exception type | `debug_exceptions` |

## Rules

- `debug_breakpoints` replaces every breakpoint of that file: send the whole list each time.
- `debug_evaluate` with `newValue` writes into the process. Without it, it only reads.
- A stack trace alone does not need a session: `analyze_stack_trace` resolves it to source.
- Do not attach to a production process: a stop freezes it.
