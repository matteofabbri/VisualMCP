# Razor and XAML

[Skill](../SKILL.md) › Razor and XAML

## Razor and Blazor (`.cshtml`, `.razor`)

| Task | Call |
|---|---|
| which pages exist, with route, model, layout and code-behind | `razor_pages` |
| markup, accessibility, maintainability | `analyze_razor_pages` |
| XSS, CSRF, unsafe URLs | `find_razor_vulnerabilities` |
| change an attribute, a directive or some lines | `razor_edit` |

## XAML (WPF, WinUI 3, MAUI, Avalonia, UWP)

| Task | Call |
|---|---|
| which files exist, their kind, class and dialect | `xaml_pages` |
| broken names, keys, handlers, bindings | `analyze_xaml` |
| every binding with its path and data type | `xaml_bindings` |
| the element tree of one file | `xaml_tree` |
| everything attached to one name, resource, style or handler | `xaml_navigate` |
| rename an `x:Name` or a resource key, code-behind included | `xaml_rename` |
| attributes into a style / a literal into a resource | `xaml_extract_style` / `xaml_promote_resource` |
| indentation | `format_xaml` |

## Rules

- `razor_edit` and `xaml_rename` are dry runs by default: read the preview, then repeat the call with
  `dryRun: false`.
- The XAML is not compiled. A binding reported as "not checked" is unknown, not wrong: build with
  `build_project` to settle it.
- Rename through `xaml_rename`, not `apply_rename`, when the name is declared in markup.
