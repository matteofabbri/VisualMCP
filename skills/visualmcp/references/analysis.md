# Analysis

[Skill](../SKILL.md) › analysis

These answers come from the compiler's model and the control-flow graph. Do not infer them by
reading source. All are read-only unless marked *writes*.

## Where to start

| Question | Call |
|---|---|
| "how healthy is this solution?" | `solution_audit` — one call: inspections, diagnostics, hotspots, project cycles, first moves |
| "review only what this change introduced" | `inspection_baseline` — `create` before, `check` after |
| "did this branch make the code better or worse?" | `get_quality_trend` |
| "did this change alter behaviour?" | `verify_change{baseRef}` — the suite on both revisions, diffed test by test |
| "what does this break for callers of the public API?" | `find_breaking_changes` |
| "where does refactoring pay first?" | `git_churn_hotspots` — change frequency times complexity |

## By topic

| Topic | Call |
|---|---|
| unreachable code / symbols nobody uses | `find_dead_code` / `find_unused_symbols` |
| smells, duplicates, async mistakes, allocation patterns | `find_code_smells`, `find_duplicate_code`, `find_async_anti_patterns`, `find_performance_anti_patterns` |
| complexity of methods, and the lines that own the score | `get_complexity_hotspots`, `complexity_report` |
| security | `find_security_issues` (patterns), then `trace_data_flow` (does user input reach the sink?), `check_nuget_vulnerabilities` |
| layers, cycles, coupling | `check_layer_violations`, `analyze_circular_namespace_dependencies`, `analyze_dependencies`, `export_dependency_graph` |
| dependency injection | `analyze_dependency_injection` |
| nullability, missing guards | `analyze_nullability`, `find_missing_validation` |
| tests that cannot fail | `analyze_test_quality` |
| who throws, who catches | `find_throw_sites` |

## Before you act on a finding

- `find_unused_symbols` returns two extra lists, `frameworkInvoked` and `reflectionInvoked`. Those
  symbols are called by convention or by name: they are not dead. Delete with `safe_delete`
  (*writes*), never by hand.
- `find_security_issues` matches patterns. Confirm a finding with `trace_data_flow` or by reading
  the code with `read_symbol` before calling it a vulnerability.
- Mechanical fixes (*write*, with a preview): `fix_diagnostics`, `apply_code_fix`, `simplify_code`.
  Every write is in `edit_history` and undone with `revert_edit`.
