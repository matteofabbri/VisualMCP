# GitHub and review

[Skill](../SKILL.md) › GitHub and review

The `gh_*` tools need the `gh` CLI, already signed in. If it is not, ask the user to run
`gh auth login`.

| Task | Call |
|---|---|
| what changed and what is risky in this diff, before pushing | `code_review{baseRef}` — add `includeInspections: true` for the findings in the changed files |
| conventional-commit check | `commit_lint` |
| pull requests: list, view, create, checks, comments | `gh_pr{action}` |
| a review with comments on lines | `gh_pr{action: review, comments, reviewEvent}` |
| why did CI fail | `gh_actions{action: logs, runId, failedOnly: true}` |
| issues / releases | `gh_issue` / `gh_release` |
| what protects a branch | `gh_branch_protection` |
| anything else `gh` can do | `github` |

Local history stays in the `git_*` tools: `git_commit` stages and commits, `git_sync` pushes,
`git_conflicts` helps with a merge.

## Rules

- Creating, commenting, reviewing and publishing are visible to other people. Do them when the user
  asked for them; otherwise prepare the text and ask.
- Merges and deletions need `confirm: true`. Pass it only for what the user approved.
- Never print a secret. `gh_secret` sets and lists names, it does not read values.
