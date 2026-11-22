#!/bin/sh
# VisualMCP installer for Linux and macOS: builds a stable Release executable and
# registers it as an MCP server for ZCode and/or Claude Code. The POSIX counterpart
# of scripts/install.ps1, and the two keep the same scopes and the same config shapes.
#
# Usage:
#   ./scripts/install.sh [--scope all|zcode|user|project|local] [--project-dir DIR]
#                        [--uninstall] [--stop-running] [--no-hooks] [--hooks-only]
#                        [--no-rea]
#
# Scopes:
#   all      ZCode (user) + Claude Code (user) + the Claude desktop app. Default.
#            Hosts that are not installed are skipped with a warning.
#   zcode    ~/.zcode/cli/config.json -> mcp.servers.VisualMCP
#   user     Claude Code, global (every folder on this machine)
#   project  Claude Code, a .mcp.json in the target project (shareable/committable)
#   local    Claude Code, private to you, tied to the target project folder
#
# The visualmcp skill routes binary and .NET decompilation to REA, so installing
# VisualMCP installs REA too (scripts/install-rea.sh); --no-rea keeps a machine
# untouched. REA brings its own MCP server and needs Node.js; a machine without
# it keeps a working VisualMCP and gets a warning, never a failure.
#
# Nothing here needs an interpreter of its own: the published binary edits the client
# configuration (`--config`) and answers the routing guard (`--hook pre-tool-use`), so the
# .NET SDK this install already requires is enough. --no-hooks skips the guard and
# --hooks-only refreshes it without publishing.
#
# PublishSingleFile must stay OFF: MSBuildWorkspace locates its out-of-process
# BuildHost through the assembly location, which is empty in a single-file bundle.

set -eu

SCOPE=all
PROJECT_DIR=$(pwd)
UNINSTALL=0
STOP_RUNNING=0
NO_HOOKS=0
HOOKS_ONLY=0
NO_REA=0
REMOVE_REA=0

usage() {
    cat <<'USAGE'
VisualMCP installer for Linux and macOS

Usage: scripts/install.sh [options]

  -s, --scope all|zcode|user|project|local
                        Where to register the server (default: all)
  -p, --project-dir DIR For project/local scope, the folder to attach to (default: .)
  -u, --uninstall       Remove the registration at this scope
      --stop-running    Stop running VisualMCP instances before publishing
      --no-hooks        Skip the routing guard (hook + AGENTS.md block + skill)
      --hooks-only      Refresh the routing guard and the skill without publishing
      --no-rea          Do not install REA (the skill's decompilation engine)
      --remove-rea      With --uninstall, undo the rea entry, the private rea and its Node
  -h, --help            This text

After installing, RESTART ZCode / Claude Code so it reloads the configuration.
USAGE
}

while [ $# -gt 0 ]; do
    case "$1" in
        -s|--scope)      SCOPE=${2:?--scope needs a value}; shift 2 ;;
        -p|--project-dir) PROJECT_DIR=${2:?--project-dir needs a value}; shift 2 ;;
        -u|--uninstall)  UNINSTALL=1; shift ;;
        --stop-running)  STOP_RUNNING=1; shift ;;
        --no-hooks)      NO_HOOKS=1; shift ;;
        --hooks-only)    HOOKS_ONLY=1; shift ;;
        --no-rea)        NO_REA=1; shift ;;
        --remove-rea)    REMOVE_REA=1; shift ;;
        -h|--help)       usage; exit 0 ;;
        *) echo "Unknown option: $1" >&2; usage >&2; exit 2 ;;
    esac
done

case "$SCOPE" in
    all|zcode|user|project|local) ;;
    *) echo "Invalid scope '$SCOPE': use all, zcode, user, project or local." >&2; exit 2 ;;
esac

SCRIPT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
REPO_ROOT=$(dirname -- "$SCRIPT_DIR")
CSPROJ="$REPO_ROOT/src/VisualMCP/VisualMCP.csproj"
BLOCK_SOURCE="$REPO_ROOT/hooks/agents-block.md"
SKILL_SOURCE="$REPO_ROOT/skills/visualmcp"
REA_SCRIPT="$SCRIPT_DIR/install-rea.sh"

HOME_DIR=${HOME:?HOME is not set}
ZCODE_APP="$HOME_DIR/.zcode/mcp-servers/VisualMCP/app"
CLAUDE_APP="$HOME_DIR/.claude/mcp-servers/VisualMCP/app"
ZCODE_CONFIG="$HOME_DIR/.zcode/cli/config.json"
ZCODE_CONFIG_DIR="$HOME_DIR/.zcode/cli"
ZCODE_AGENTS="$HOME_DIR/.zcode/AGENTS.md"
ZCODE_HOOK_DIR="$HOME_DIR/.zcode/mcp-servers/VisualMCP/hooks"
CLAUDE_SETTINGS="$HOME_DIR/.claude/settings.json"
CLAUDE_HOOK_DIR="$HOME_DIR/.claude/mcp-servers/VisualMCP/hooks"
ZCODE_SKILL="$HOME_DIR/.zcode/skills/visualmcp"
CLAUDE_SKILL="$HOME_DIR/.claude/skills/visualmcp"

if [ "$(uname -s 2>/dev/null || echo unknown)" = "Darwin" ]; then
    DESKTOP_CONFIG="$HOME_DIR/Library/Application Support/Claude/claude_desktop_config.json"
else
    DESKTOP_CONFIG="${XDG_CONFIG_HOME:-$HOME_DIR/.config}/Claude/claude_desktop_config.json"
fi

case "$SCOPE" in
    all)      WANTS_ZCODE=1; WANTS_CLAUDE=1; CLAUDE_SCOPE=user ;;
    zcode)    WANTS_ZCODE=1; WANTS_CLAUDE=0; CLAUDE_SCOPE=user ;;
    user)     WANTS_ZCODE=0; WANTS_CLAUDE=1; CLAUDE_SCOPE=user ;;
    project)  WANTS_ZCODE=0; WANTS_CLAUDE=1; CLAUDE_SCOPE=project ;;
    local)    WANTS_ZCODE=0; WANTS_CLAUDE=1; CLAUDE_SCOPE=local ;;
esac

say()  { printf '%s\n' "$*"; }
step() { printf '\n==> %s\n' "$*"; }
ok()   { printf '    OK  %s\n' "$*"; }
skip() { printf '    --  %s\n' "$*"; }
warn() { printf '    !!  %s\n' "$*" >&2; }

# --- Configuration edits and the guard, through the published binary --------
# The server binary owns both: --config edits a client's configuration and --hook answers the
# PreToolUse payload, so installing needs nothing but the .NET SDK. Neither mode loads MSBuild.

SETUP_COMMAND=""
SETUP_ARGUMENT=""
SETUP_FRESH=0
SETUP_MODES=""

# The command that runs this executable, whichever shape the publish produced (apphost or dll).
setup_invocation() {
    if [ -n "$SETUP_ARGUMENT" ]; then
        printf '"%s" "%s"' "$SETUP_COMMAND" "$SETUP_ARGUMENT"
    else
        printf '"%s"' "$SETUP_COMMAND"
    fi
}

# True when the resolved binary has --config/--hook. A build from before those modes starts the
# server instead and exits on the closed stdin; it answers 2 only when the mode is understood.
supports_install_modes() {
    if [ "$SETUP_FRESH" -eq 1 ]; then
        SETUP_MODES=1
        return 0
    fi
    case "$SETUP_MODES" in
        1) return 0 ;;
        0) return 1 ;;
    esac

    status=0
    if [ -n "$SETUP_ARGUMENT" ]; then
        "$SETUP_COMMAND" "$SETUP_ARGUMENT" --config </dev/null >/dev/null 2>&1 || status=$?
    else
        "$SETUP_COMMAND" --config </dev/null >/dev/null 2>&1 || status=$?
    fi
    if [ "$status" -eq 2 ]; then
        SETUP_MODES=1
        return 0
    fi
    SETUP_MODES=0
    return 1
}

# Applies one configuration edit. Modes:
#   zcode-set|zcode-remove <config> [command] [arg]
#   mcpservers-set|mcpservers-remove <config> [command] [arg]
#   zcode-hook-set|zcode-hook-remove <config> <command>
#   claude-hook-set|claude-hook-remove <config> <command>
#   agents-block-set <file> <blockSource> | agents-block-remove <file>
json_edit() {
    if [ -z "$SETUP_COMMAND" ] || ! supports_install_modes; then
        return 1
    fi
    if [ -n "$SETUP_ARGUMENT" ]; then
        "$SETUP_COMMAND" "$SETUP_ARGUMENT" --config "$@"
    else
        "$SETUP_COMMAND" --config "$@"
    fi
}

# Uses an installed binary when this run did not publish one (--uninstall, --hooks-only).
resolve_setup() {
    for candidate in "$ZCODE_APP" "$CLAUDE_APP"; do
        if [ -x "$candidate/VisualMCP" ]; then
            SETUP_COMMAND="$candidate/VisualMCP"; SETUP_ARGUMENT=""; return 0
        fi
        if [ -x "$candidate/VisualMCP.exe" ]; then
            SETUP_COMMAND="$candidate/VisualMCP.exe"; SETUP_ARGUMENT=""; return 0
        fi
        if [ -f "$candidate/VisualMCP.dll" ] && command -v dotnet >/dev/null 2>&1; then
            SETUP_COMMAND="dotnet"; SETUP_ARGUMENT="$candidate/VisualMCP.dll"; return 0
        fi
    done
    return 1
}

# The command line a client runs for the guard, through this host's own install.
hook_command() {
    hook_dir=$1
    if [ -x "$hook_dir/VisualMCP" ]; then
        printf '"%s" --hook pre-tool-use' "$hook_dir/VisualMCP"
    elif [ -x "$hook_dir/VisualMCP.exe" ]; then
        printf '"%s" --hook pre-tool-use' "$hook_dir/VisualMCP.exe"
    elif [ -f "$hook_dir/VisualMCP.dll" ]; then
        printf 'dotnet "%s" --hook pre-tool-use' "$hook_dir/VisualMCP.dll"
    else
        printf '%s --hook pre-tool-use' "$(setup_invocation)"
    fi
}

resolve_setup || true

# --- The visualmcp skill ----------------------------------------------------
# Pure file copies: no binary, no JSON edit. --no-hooks skips it with the rest of
# the guard; --hooks-only and --uninstall always reach it.
install_skill() {
    if [ "$WANTS_ZCODE" -eq 1 ] && [ -d "$ZCODE_CONFIG_DIR" ]; then
        if [ -f "$SKILL_SOURCE/SKILL.md" ]; then
            rm -rf "$ZCODE_SKILL"
            mkdir -p "$ZCODE_SKILL"
            cp -R "$SKILL_SOURCE"/. "$ZCODE_SKILL"/
            ok "ZCode   -> $ZCODE_SKILL (skill)"
        else
            skip "skill ~ skipped: $SKILL_SOURCE not found"
        fi
    elif [ "$WANTS_ZCODE" -eq 1 ]; then
        skip "ZCode   ~ not found ($ZCODE_CONFIG_DIR): skill skipped"
    fi
    if [ "$WANTS_CLAUDE" -eq 1 ] && [ -d "$HOME_DIR/.claude" ]; then
        if [ -f "$SKILL_SOURCE/SKILL.md" ]; then
            rm -rf "$CLAUDE_SKILL"
            mkdir -p "$CLAUDE_SKILL"
            cp -R "$SKILL_SOURCE"/. "$CLAUDE_SKILL"/
            ok "Claude  -> $CLAUDE_SKILL (skill)"
        fi
    fi
}

remove_skill() {
    for dir in "$ZCODE_SKILL" "$CLAUDE_SKILL"; do
        if [ -d "$dir" ]; then
            rm -rf "$dir"
            ok "        <- removed $dir"
        fi
    done
}

# --- Routing guard ----------------------------------------------------------
install_hooks() {
    [ "$NO_HOOKS" -eq 1 ] && { skip "hooks ~ skipped (--no-hooks)"; return 0; }
    [ "$SCOPE" = "project" ] || [ "$SCOPE" = "local" ] && {
        skip "hooks ~ skipped: hooks and AGENTS.md are machine-level"
        return 0
    }
    install_skill
    if [ -z "$SETUP_COMMAND" ] || ! supports_install_modes; then
        skip "hooks ~ skipped: no installed binary with the built-in guard (run the installer without --hooks-only)"
        return 0
    fi
    if [ ! -f "$BLOCK_SOURCE" ]; then
        skip "hooks ~ skipped: $BLOCK_SOURCE not found"
        return 0
    fi

    if [ "$WANTS_ZCODE" -eq 1 ] && [ -d "$ZCODE_CONFIG_DIR" ]; then
        zcode_hook=$(hook_command "$ZCODE_APP")
        if json_edit zcode-hook-set "$ZCODE_CONFIG" "$zcode_hook"; then
            ok "ZCode   -> $ZCODE_CONFIG (hooks.events.PreToolUse, matcher 'Bash|Write|Edit|MultiEdit|NotebookEdit')"
            ok "ZCode   -> $zcode_hook"
        else
            warn "ZCode   ~ could not update $ZCODE_CONFIG"
        fi
        if json_edit agents-block-set "$ZCODE_AGENTS" "$BLOCK_SOURCE"; then
            ok "ZCode   -> $ZCODE_AGENTS (routing block)"
        else
            warn "ZCode   ~ could not update $ZCODE_AGENTS"
        fi
    elif [ "$WANTS_ZCODE" -eq 1 ]; then
        skip "ZCode   ~ not found ($ZCODE_CONFIG_DIR): hook skipped"
    fi

    if [ "$WANTS_CLAUDE" -eq 1 ] && [ -d "$HOME_DIR/.claude" ]; then
        claude_hook=$(hook_command "$CLAUDE_APP")
        if json_edit claude-hook-set "$CLAUDE_SETTINGS" "$claude_hook"; then
            ok "Claude  -> $CLAUDE_SETTINGS (hooks.PreToolUse, matcher 'Bash|Write|Edit|MultiEdit|NotebookEdit')"
            ok "Claude  -> $claude_hook"
        else
            warn "Claude  ~ could not update $CLAUDE_SETTINGS"
        fi
    fi
}

remove_hooks() {
    remove_skill
    # An install from before the guard moved into the binary left a script copy here.
    if [ -f "$ZCODE_HOOK_DIR/pre-tool-use.py" ]; then
        rm -f "$ZCODE_HOOK_DIR/pre-tool-use.py"
        ok "ZCode   <- removed $ZCODE_HOOK_DIR/pre-tool-use.py"
    fi
    if [ -f "$CLAUDE_HOOK_DIR/pre-tool-use.py" ]; then
        rm -f "$CLAUDE_HOOK_DIR/pre-tool-use.py"
        ok "Claude  <- removed $CLAUDE_HOOK_DIR/pre-tool-use.py"
    fi
    if [ "$WANTS_ZCODE" -eq 1 ] && [ -f "$ZCODE_CONFIG" ]; then
        json_edit zcode-hook-remove "$ZCODE_CONFIG" || warn "ZCode   ~ could not update $ZCODE_CONFIG"
        json_edit agents-block-remove "$ZCODE_AGENTS" || warn "ZCode   ~ could not update $ZCODE_AGENTS"
        ok "ZCode   <- hook and routing block removed"
    fi
    if [ "$WANTS_CLAUDE" -eq 1 ] && [ -f "$CLAUDE_SETTINGS" ]; then
        json_edit claude-hook-remove "$CLAUDE_SETTINGS" || warn "Claude  ~ could not update $CLAUDE_SETTINGS"
        ok "Claude  <- hook removed"
    fi
}

# --- Claude CLI -------------------------------------------------------------
find_claude() {
    if command -v claude >/dev/null 2>&1; then
        command -v claude
        return 0
    fi
    if [ -x "$HOME_DIR/.local/bin/claude" ]; then
        printf '%s\n' "$HOME_DIR/.local/bin/claude"
        return 0
    fi
    return 1
}

CLAUDE=""
if [ "$WANTS_CLAUDE" -eq 1 ]; then
    CLAUDE=$(find_claude || true)
    if [ -z "$CLAUDE" ] && [ "$SCOPE" != "all" ]; then
        echo "Could not find the 'claude' CLI. Open the terminal where Claude Code works and re-run, or use --scope zcode." >&2
        exit 1
    fi
fi

WORK_DIR="$REPO_ROOT"
if [ "$CLAUDE_SCOPE" != "user" ]; then
    [ -d "$PROJECT_DIR" ] || { echo "Project folder not found: $PROJECT_DIR" >&2; exit 1; }
    WORK_DIR=$(CDPATH= cd -- "$PROJECT_DIR" && pwd)
fi

# --- Uninstall --------------------------------------------------------------
if [ "$UNINSTALL" -eq 1 ]; then
    step "Removing 'VisualMCP' ($SCOPE scope)..."

    if [ "$WANTS_ZCODE" -eq 1 ]; then
        if [ -f "$ZCODE_CONFIG" ]; then
            json_edit zcode-remove "$ZCODE_CONFIG" && ok "ZCode   <- removed from $ZCODE_CONFIG"
        fi
        if [ -d "$ZCODE_APP" ]; then rm -rf "$ZCODE_APP" && ok "ZCode   <- removed $ZCODE_APP"; fi
    fi

    if [ "$WANTS_CLAUDE" -eq 1 ]; then
        if [ -n "$CLAUDE" ]; then
            ( cd "$WORK_DIR" && "$CLAUDE" mcp remove --scope "$CLAUDE_SCOPE" VisualMCP >/dev/null 2>&1 || true )
            ok "Claude  <- removed from Claude Code ($CLAUDE_SCOPE)"
        fi
        if [ "$CLAUDE_SCOPE" = "user" ] && [ -f "$DESKTOP_CONFIG" ]; then
            json_edit mcpservers-remove "$DESKTOP_CONFIG" && ok "Desktop <- removed from $DESKTOP_CONFIG"
        fi
        if [ -d "$CLAUDE_APP" ]; then rm -rf "$CLAUDE_APP" && ok "Claude  <- removed $CLAUDE_APP"; fi
    fi

    remove_hooks

    if [ "$REMOVE_REA" -eq 1 ]; then
        if [ -f "$REA_SCRIPT" ]; then
            sh "$REA_SCRIPT" --remove || warn "REA     ~ removal failed; run scripts/install-rea.sh --remove"
        else
            warn "REA     ~ not removed: $REA_SCRIPT not found"
        fi
    else
        say "REA was left in place (visualmcp depends on it): pass --remove-rea to undo it, or remove a global install with 'npm uninstall --global rea-agents'."
    fi

    say ""
    say "Done. Restart ZCode / Claude Code to apply."
    exit 0
fi

if [ "$HOOKS_ONLY" -eq 1 ]; then
    step "Installing VisualMCP routing guard ($SCOPE)..."
    install_hooks
    # The block this just installed names REA; say when REA is not there.
    if [ -f "$REA_SCRIPT" ] && ! sh "$REA_SCRIPT" --check >/dev/null 2>&1; then
        warn "REA     ~ not installed: the AGENTS block routes binary work to it. Run scripts/install-rea.sh."
    fi
    say ""
    say "Hook denies read-only shell probes on .NET repos and names the MCP tool instead."
    say "Escape hatch: include 'vmcp-allow' in a command to keep Bash deliberately."
    say "RESTART ZCode / Claude Code: hooks are read at session start."
    exit 0
fi

# --- Stop running instances (optional) --------------------------------------
if [ "$STOP_RUNNING" -eq 1 ]; then
    pkill -f "$ZCODE_APP/VisualMCP" 2>/dev/null || true
    pkill -f "$CLAUDE_APP/VisualMCP" 2>/dev/null || true
    pkill -f "VisualMCP.dll" 2>/dev/null || true
    sleep 1
    ok "stopped running VisualMCP instances (if any)"
fi

# --- Publish ---------------------------------------------------------------
[ -f "$CSPROJ" ] || { echo "Project not found: $CSPROJ" >&2; exit 1; }

PRIMARY_DIR="$CLAUDE_APP"
[ "$WANTS_ZCODE" -eq 1 ] && PRIMARY_DIR="$ZCODE_APP"

step "Publishing Release build to $PRIMARY_DIR ..."
mkdir -p "$PRIMARY_DIR"
if ! dotnet publish "$CSPROJ" -c Release --self-contained false -o "$PRIMARY_DIR"; then
    echo "dotnet publish failed. If a file is in use, quit ZCode / Claude Code and re-run (or pass --stop-running)." >&2
    exit 1
fi

COMMAND="$PRIMARY_DIR/VisualMCP"
ARGUMENT=""
if [ -f "$PRIMARY_DIR/VisualMCP.exe" ]; then
    # Windows apphost, when this script runs under MSYS/Git Bash.
    COMMAND="$PRIMARY_DIR/VisualMCP.exe"
elif [ ! -f "$COMMAND" ]; then
    # No apphost on this platform: run the managed entry point through dotnet.
    COMMAND="dotnet"
    ARGUMENT="$PRIMARY_DIR/VisualMCP.dll"
fi
[ -f "$PRIMARY_DIR/VisualMCP.dll" ] || { echo "Expected build output not produced in $PRIMARY_DIR" >&2; exit 1; }

# From here the freshly published binary is what edits the configuration and runs the guard.
SETUP_COMMAND="$COMMAND"
SETUP_ARGUMENT="$ARGUMENT"
SETUP_FRESH=1
SETUP_MODES=1

if [ "$WANTS_ZCODE" -eq 1 ] && [ "$WANTS_CLAUDE" -eq 1 ]; then
    mkdir -p "$CLAUDE_APP"
    cp -R "$PRIMARY_DIR"/. "$CLAUDE_APP"/
fi

EXE_FOR_ZCODE="$ZCODE_APP/VisualMCP"
EXE_FOR_CLAUDE="$CLAUDE_APP/VisualMCP"
if [ -f "$ZCODE_APP/VisualMCP.exe" ]; then EXE_FOR_ZCODE="$ZCODE_APP/VisualMCP.exe"; fi
if [ -f "$CLAUDE_APP/VisualMCP.exe" ]; then EXE_FOR_CLAUDE="$CLAUDE_APP/VisualMCP.exe"; fi
ZCODE_COMMAND="$COMMAND"
ZCODE_ARGUMENT="$ARGUMENT"
CLAUDE_COMMAND="$COMMAND"
CLAUDE_ARGUMENT="$ARGUMENT"
if [ "$WANTS_ZCODE" -eq 1 ] && [ "$WANTS_CLAUDE" -eq 1 ]; then
    ZCODE_COMMAND="$EXE_FOR_ZCODE"
    CLAUDE_COMMAND="$EXE_FOR_CLAUDE"
    if [ ! -f "$EXE_FOR_ZCODE" ]; then
        ZCODE_COMMAND="dotnet"
        ZCODE_ARGUMENT="$ZCODE_APP/VisualMCP.dll"
        CLAUDE_COMMAND="dotnet"
        CLAUDE_ARGUMENT="$CLAUDE_APP/VisualMCP.dll"
    fi
fi

# --- Register --------------------------------------------------------------
step "Registering 'VisualMCP' ($SCOPE scope) ..."

if [ "$WANTS_ZCODE" -eq 1 ]; then
    if [ ! -d "$ZCODE_CONFIG_DIR" ]; then
        skip "ZCode   ~ skipped: $ZCODE_CONFIG_DIR not found (is ZCode installed for this user?)"
    elif [ -z "$SETUP_COMMAND" ]; then
        warn "ZCode   ~ the published binary could not edit $ZCODE_CONFIG; register it by hand:"
        warn "          mcp.servers.VisualMCP = { type: stdio, command: \"$ZCODE_COMMAND\", args: [$([ -n "$ZCODE_ARGUMENT" ] && printf '"%s"' "$ZCODE_ARGUMENT")] }"
    else
        json_edit zcode-set "$ZCODE_CONFIG" "$ZCODE_COMMAND" "$ZCODE_ARGUMENT" \
            && ok "ZCode   -> $ZCODE_CONFIG (mcp.servers.VisualMCP)"
    fi
fi

if [ "$WANTS_CLAUDE" -eq 1 ]; then
    if [ -n "$CLAUDE" ]; then
        (
            cd "$WORK_DIR"
            "$CLAUDE" mcp remove --scope "$CLAUDE_SCOPE" VisualMCP >/dev/null 2>&1 || true
            if [ -n "$CLAUDE_ARGUMENT" ]; then
                "$CLAUDE" mcp add --scope "$CLAUDE_SCOPE" VisualMCP -- "$CLAUDE_COMMAND" "$CLAUDE_ARGUMENT"
            else
                "$CLAUDE" mcp add --scope "$CLAUDE_SCOPE" VisualMCP -- "$CLAUDE_COMMAND"
            fi
        ) || { echo "claude mcp add failed." >&2; exit 1; }
        ok "Claude  -> Claude Code ($CLAUDE_SCOPE), $CLAUDE_COMMAND"
    else
        skip "Claude  ~ skipped: 'claude' CLI not found"
    fi

    if [ "$CLAUDE_SCOPE" = "user" ]; then
        if [ -f "$DESKTOP_CONFIG" ] || [ -d "$(dirname -- "$DESKTOP_CONFIG")" ]; then
            json_edit mcpservers-set "$DESKTOP_CONFIG" "$CLAUDE_COMMAND" "$CLAUDE_ARGUMENT" \
                && ok "Desktop -> $DESKTOP_CONFIG"
        else
            skip "Desktop ~ skipped: Claude desktop app config folder not found"
        fi
    fi
fi

# --- Install-time dependencies ---------------------------------------------
# The visualmcp skill routes binary and .NET decompilation to REA, so installing
# VisualMCP installs REA too (--no-rea opts out). REA brings its own MCP server.
install_rea() {
    [ "$NO_REA" -eq 1 ] && { skip "REA     ~ skipped (--no-rea)"; return 0; }
    if [ ! -f "$REA_SCRIPT" ]; then
        skip "REA     ~ skipped: $REA_SCRIPT not found"
        return 0
    fi
    if sh "$REA_SCRIPT"; then
        return 0
    fi
    warn "REA     ~ not installed; re-run scripts/install-rea.sh to retry (VisualMCP works without it)."
}

# --- Routing guard: hook + AGENTS.md block ---------------------------------
install_hooks

install_rea

say ""
say "Done ($SCOPE scope)."
if [ "$SCOPE" = "project" ]; then
    say "A .mcp.json was written/updated in: $WORK_DIR"
    say "Note: it stores this machine's absolute path; teammates on other machines must run this script themselves."
fi
say "RESTART ZCode / Claude Code for the change to take effect."
say "Verify in ZCode: Settings -> MCP. In Claude Code: claude mcp list"
