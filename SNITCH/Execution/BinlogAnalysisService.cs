using System.IO.Compression;
using System.Runtime.CompilerServices;
using Microsoft.Build.Framework;
using Microsoft.Build.Logging;
using Snitch.Platform;
using Snitch.Workspace;

namespace Snitch.Execution;

/// <summary>
/// Reads an MSBuild binary log and answers what the build actually did: the errors and warnings with
/// their project, the duration of every project and every target, which target dominates the wall
/// clock, and the project dependency graph the build walked. When no log is given it runs the build
/// first (writing the log under <c>.visualMCP/binlogs</c>) and analyses that.
/// </summary>
public interface IBinlogAnalysisService
{
    Task<BinlogAnalysisResult> AnalyzeAsync(
        string? binlogPath, string? projectName, string configuration, int top, int timeoutSeconds);
}

public sealed class BinlogAnalysisService : IBinlogAnalysisService
{
    private readonly IRoslynWorkspace _workspace;

    public BinlogAnalysisService(IRoslynWorkspace workspace) => _workspace = workspace;

    public async Task<BinlogAnalysisResult> AnalyzeAsync(
        string? binlogPath, string? projectName, string configuration, int top, int timeoutSeconds)
    {
        top = top < 1 ? 25 : top > 500 ? 500 : top;
        configuration = string.IsNullOrWhiteSpace(configuration) ? "Debug" : configuration.Trim();

        BinlogBuildInfo? build = null;
        var path = binlogPath;

        if (string.IsNullOrWhiteSpace(path))
        {
            var solution = await _workspace.EnsureSolutionLoadedAsync();

            string target;
            string root;
            if (!string.IsNullOrWhiteSpace(projectName))
            {
                var project = solution?.Projects.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, projectName, StringComparison.OrdinalIgnoreCase));
                if (project?.FilePath is null)
                    return new BinlogAnalysisResult
                    {
                        Error = $"Project '{projectName}' not found in the solution.",
                        KnownProjects = solution?.Projects.Select(candidate => candidate.Name),
                    };

                target = project.FilePath;
                root = Path.GetDirectoryName(_workspace.LoadedSolutionPath ?? _workspace.DiscoverSolutionPath() ?? target)!;
            }
            else
            {
                var solutionPath = _workspace.LoadedSolutionPath ?? _workspace.DiscoverSolutionPath() ?? solution?.FilePath;
                if (solutionPath is null)
                    return new BinlogAnalysisResult
                    {
                        Error = "No C# solution could be auto-located, so there is nothing to build. Pass binlogPath to analyse an existing log.",
                    };

                target = solutionPath;
                root = Path.GetDirectoryName(solutionPath)!;
            }

            var directory = Path.Combine(root, ".visualMCP", "binlogs");
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, $"build-{DateTime.Now:yyyyMMdd-HHmmss}.binlog");

            var arguments = $"build \"{target}\" -nologo -v:m -c {configuration} -bl:\"{path}\"";
            var (exitCode, timedOut, stdout, stderr, elapsed) = await ProcessRunner.RunAsync(
                "dotnet", arguments, Path.GetDirectoryName(target)!, Clamp(timeoutSeconds));

            if (timedOut)
                return new BinlogAnalysisResult
                {
                    Error = $"dotnet build timed out after {Clamp(timeoutSeconds)}s; no complete binlog was produced.",
                    Command = $"dotnet {arguments}",
                    Binlog = path,
                };

            build = new BinlogBuildInfo(
                exitCode,
                (long)elapsed.TotalMilliseconds,
                ProcessRunner.Truncate((stdout + "\n" + stderr).Trim(), 4000));
        }

        if (!File.Exists(path))
            return new BinlogAnalysisResult
            {
                Error = $"Binary log '{path}' does not exist.",
                Generated = build is not null,
            };

        Facts facts;
        try
        {
            facts = Replay(path);
        }
        catch (Exception exception)
        {
            return new BinlogAnalysisResult
            {
                Error = $"Could not read the binary log: {exception.Message}",
                Binlog = path,
                Note = "The MSBuild reader must match the compiler that wrote the log. Re-generate it with " +
                       "'dotnet build -bl:file.binlog' on this machine (or call this tool without binlogPath).",
            };
        }

        return new BinlogAnalysisResult
        {
            Binlog = path,
            GeneratedByThisCall = build is not null,
            Build = build,
            Summary = new BinlogSummary(
                facts.ErrorCount == 0,
                (long)Math.Max(0, facts.Duration.TotalMilliseconds),
                facts.Start,
                facts.End,
                facts.Projects.Count,
                facts.Targets.Count,
                facts.ErrorCount,
                facts.WarningCount),
            SlowestProjects = facts.Projects
                .OrderByDescending(project => project.Duration)
                .Take(top)
                .Select(project => new BinlogProjectTiming(
                    project.Name,
                    project.File,
                    (long)project.Duration.TotalMilliseconds,
                    project.Succeeded,
                    facts.Projects.FirstOrDefault(candidate => candidate.ContextId == project.ParentContextId)?.Name,
                    facts.Targets.Count(target => target.ProjectContextId == project.ContextId)))
                .ToList(),
            SlowestTargets = facts.Targets
                .OrderByDescending(target => target.Duration)
                .Take(top)
                .Select(target => new BinlogTargetTiming(
                    target.Project,
                    target.Name,
                    (long)target.Duration.TotalMilliseconds,
                    target.Succeeded))
                .ToList(),
            TargetTotals = facts.Targets
                .GroupBy(target => target.Name, StringComparer.OrdinalIgnoreCase)
                .Select(group => new BinlogTargetTotal(
                    group.Key,
                    group.Count(),
                    (long)group.Sum(target => target.Duration.TotalMilliseconds),
                    (long)group.Average(target => target.Duration.TotalMilliseconds)))
                .OrderByDescending(row => row.TotalMs)
                .Take(top)
                .ToList(),
            Errors = facts.Errors.Take(top).ToList(),
            Warnings = facts.Warnings.Take(top).ToList(),
            Graph = new BinlogGraph(
                facts.Projects.Select(project => project.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                facts.Projects
                    .Where(project => project.ParentContextId is not null &&
                                      facts.Projects.Any(parent => parent.ContextId == project.ParentContextId))
                    .Select(project => new BinlogEdge(
                        facts.Projects.First(parent => parent.ContextId == project.ParentContextId).Name,
                        project.Name))
                    .Distinct()
                    .ToList()),
            Note = facts.ErrorCount > 0
                ? "The build failed: the errors below carry the project, file and line that produced them."
                : "Self time is not reported — a target's duration includes the projects it builds; compare it with its children in the graph before treating it as the problem.",
        };
    }

    // ── replay ────────────────────────────────────────────────────────────────
    private static Facts Replay(string path)
    {
        // Registration has to happen before a single MSBuild type is touched, or the CLR tries to
        // resolve Microsoft.Build.dll from the app folder and fails: the assembly lives in the SDK.
        EnsureMsBuildLoaded();
        return ReplayCore(path);
    }

    /// <summary>
    /// The whole analysis is these event pairs: every project and target reports a start and a finish
    /// from the same log clock, so the difference is the real duration and not a wall-clock guess.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Facts ReplayCore(string path)
    {
        var facts = new Facts();
        var projects = new Dictionary<int, ProjectFacts>();
        var targets = new Dictionary<(int Project, int Target), PendingTarget>();

        var source = new BinaryLogReplayEventSource();

        source.BuildStarted += (_, args) => facts.Start = args.Timestamp;
        source.BuildFinished += (_, args) => facts.End = args.Timestamp;

        source.ProjectStarted += (_, args) =>
        {
            var context = args.BuildEventContext?.ProjectContextId ?? -1;
            var project = new ProjectFacts
            {
                ContextId = context,
                File = args.ProjectFile ?? "",
                Name = ProjectName(args.ProjectFile),
                Started = args.Timestamp,
                ParentContextId = args.ParentProjectBuildEventContext?.ProjectContextId,
                TargetNames = args.TargetNames ?? "",
            };

            projects[context] = project;
            facts.Projects.Add(project);
        };

        source.ProjectFinished += (_, args) =>
        {
            var context = args.BuildEventContext?.ProjectContextId ?? -1;
            if (!projects.TryGetValue(context, out var project)) return;

            project.Duration = args.Timestamp - project.Started;
            project.Succeeded = args.Succeeded;
        };

        source.TargetStarted += (_, args) =>
        {
            var context = args.BuildEventContext;
            if (context is null) return;

            targets[(context.ProjectContextId, context.TargetId)] = new PendingTarget
            {
                Name = args.TargetName ?? "",
                Started = args.Timestamp,
            };
        };

        source.TargetFinished += (_, args) =>
        {
            var context = args.BuildEventContext;
            if (context is null || !targets.Remove((context.ProjectContextId, context.TargetId), out var pending)) return;

            facts.Targets.Add(new TargetFacts
            {
                ProjectContextId = context.ProjectContextId,
                Project = ProjectName(args.ProjectFile),
                Name = pending.Name,
                Duration = args.Timestamp - pending.Started,
                Succeeded = args.Succeeded,
            });
        };

        source.ErrorRaised += (_, args) =>
        {
            facts.ErrorCount++;
            facts.Errors.Add(new BinlogDiagnostic(
                ProjectName(args.ProjectFile, args.BuildEventContext, projects),
                args.File,
                args.LineNumber,
                args.ColumnNumber,
                args.Code,
                args.Message));
        };

        source.WarningRaised += (_, args) =>
        {
            facts.WarningCount++;
            facts.Warnings.Add(new BinlogDiagnostic(
                ProjectName(args.ProjectFile, args.BuildEventContext, projects),
                args.File,
                args.LineNumber,
                args.ColumnNumber,
                args.Code,
                args.Message));
        };

        ReplayLog(source, path);

        if (facts.Start is null && facts.Projects.Count > 0) facts.Start = facts.Projects.Min(project => project.Started);
        if (facts.End is null && facts.Projects.Count > 0)
            facts.End = facts.Projects.Max(project => project.Started + project.Duration);

        return facts;
    }

    /// <summary>
    /// The CLI that writes the log can be a newer SDK than the one this process could register (the
    /// locator only takes an SDK its runtime can load). A recent MSBuild reads such a log when asked
    /// to, skipping the records it does not know, and requires a subscriber for what it skips — but only
    /// through the overload that takes a reader: the one that takes a path always refuses. None of
    /// this is in the older reference assembly this project compiles against, hence the reflection;
    /// an MSBuild without it reads by path and refuses a newer log with its own message.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReplayLog(BinaryLogReplayEventSource source, string path)
    {
        var type = source.GetType();
        var allow = type.GetProperty("AllowForwardCompatibility");
        var skipped = type.GetEvent("RecoverableReadError");
        var replay = type.GetMethod("Replay", [typeof(BinaryReader), typeof(CancellationToken)]);
        if (allow is null || replay is null || skipped?.EventHandlerType is not { } handlerType)
        {
            source.Replay(path);
            return;
        }

        Action<object> ignore = static _ => { };
        skipped.AddEventHandler(source, Delegate.CreateDelegate(handlerType, ignore.Target, ignore.Method));
        allow.SetValue(source, true);

        using var reader = new BinaryReader(new BufferedStream(
            new GZipStream(File.OpenRead(path), CompressionMode.Decompress), 32768));
        replay.CreateDelegate<Action<BinaryReader, CancellationToken>>(source)(reader, CancellationToken.None);
    }

    /// <summary>
    /// In the server, Program.cs has already registered MSBuild; in a test host nobody has, and the
    /// reader has to come from an installed SDK. The second registration throws and is ignored.
    /// </summary>
    private static readonly Lazy<bool> MsBuildRegistration = new(() =>
    {
        try { Microsoft.Build.Locator.MSBuildLocator.RegisterDefaults(); }
        catch (Exception) { /* already registered, or no SDK: the caller sees the failure as a read error */ }
        return true;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static void EnsureMsBuildLoaded() => _ = MsBuildRegistration.Value;

    // ── shapes ────────────────────────────────────────────────────────────────
    private sealed class Facts
    {
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public List<ProjectFacts> Projects { get; } = [];
        public List<TargetFacts> Targets { get; } = [];
        public List<BinlogDiagnostic> Errors { get; } = [];
        public List<BinlogDiagnostic> Warnings { get; } = [];
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }

        public TimeSpan Duration => End is not null && Start is not null ? End.Value - Start.Value : TimeSpan.Zero;
    }

    private sealed class ProjectFacts
    {
        public int ContextId { get; init; }
        public string File { get; init; } = "";
        public string Name { get; init; } = "";
        public string TargetNames { get; init; } = "";
        public DateTime Started { get; init; }
        public int? ParentContextId { get; init; }
        public bool Succeeded { get; set; }
        public TimeSpan Duration { get; set; }
    }

    private sealed class PendingTarget
    {
        public string Name { get; init; } = "";
        public DateTime Started { get; init; }
    }

    private sealed class TargetFacts
    {
        public int ProjectContextId { get; init; }
        public string Project { get; init; } = "";
        public string Name { get; init; } = "";
        public TimeSpan Duration { get; init; }
        public bool Succeeded { get; init; }
    }

    // ── helpers ───────────────────────────────────────────────────────────────
    private static string ProjectName(string? projectFile) =>
        string.IsNullOrWhiteSpace(projectFile) ? "(unknown project)" : Path.GetFileNameWithoutExtension(projectFile);

    private static string ProjectName(
        string? projectFile, BuildEventContext? context, Dictionary<int, ProjectFacts> projects)
    {
        if (!string.IsNullOrWhiteSpace(projectFile)) return ProjectName(projectFile);
        if (context is not null && projects.TryGetValue(context.ProjectContextId, out var project)) return project.Name;
        return "(unknown project)";
    }

    private static int Clamp(int seconds) => seconds < 1 ? 1 : seconds > 1800 ? 1800 : seconds;
}
