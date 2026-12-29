---
name: vs-load
description: Load a .NET solution (.sln/.slnx) with VisualMCP and summarise its projects - target frameworks, source files, NuGet packages, project references. Use when the user runs /vs-load or asks to open, load or survey a solution; given a directory, it first lists the solutions in it.
---

# vs-load

Load a solution and summarise its projects.

## Usage

- `/vs-load C:\REPOSITORY\MyApp\MyApp.sln`
- `/vs-load C:\REPOSITORY\MyApp` (lists the solutions in the folder first)

## Instructions

1. Given a directory, call `list_solutions{rootPath}`. With several results, ask which one.
2. Call `load_solution{path}` with the absolute path. If it is refused as outside the workspace, the
   server belongs to another repository: say so, and that the client must be opened in that folder.
   Do not retry.
3. Call `solution_map` for the projects and how they reference each other, and `get_project_info`
   only for a project whose packages or frameworks matter to the question.
4. Summarise: target frameworks, source files, packages, references. Then offer to look into one
   project or symbol.
