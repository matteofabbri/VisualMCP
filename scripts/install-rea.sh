#!/bin/sh
# Ensures REA (the `rea-agents` npm package) is available, because the VisualMCP skill
# depends on it — including the Node.js runtime REA needs. Called by scripts/install.sh;
# runnable on its own. The POSIX counterpart of scripts/install-rea.ps1.
#
# Usage:
#   ./scripts/install-rea.sh [--check] [--node-version VERSION] [--rea-version VERSION]
#
# Resolution order:
#   1. a `rea` already on PATH that answers `--version` is used as it is;
#   2. otherwise a private, per-user install is prepared under the VisualMCP tools
#      directory ($XDG_DATA_HOME/visualmcp or ~/Library/Application Support/VisualMCP):
#        - Node.js at the pinned version below, downloaded from nodejs.org, verified
#          against the published SHA-256 and never added to PATH;
#        - `rea-agents` installed beside it with that Node's npm;
#   3. REA's own `rea setup --yes` registers it with each detected Claude client and
#      installs its workflow skill;
#   4. ZCode is not one of REA's supported clients, so this script registers
#      `<node> <rea.mjs> mcp` in ~/.zcode/cli/config.json itself.
#
# Non-fatal by design: a machine that cannot download keeps a working VisualMCP and is
# told what failed. It never touches a system-wide Node.js, a JDK, Ghidra or Hopper.
#
# Exit codes: 0 = REA usable (already or after installing); 2 = not available.

set -eu

CHECK=0
REMOVE=0
NODE_VERSION=24.22.1
REA_VERSION=latest

usage() {
    cat <<'USAGE'
Ensure REA (rea-agents) is available for the VisualMCP skill

Usage: scripts/install-rea.sh [options]

      --check                  Report what would be used and stop
      --remove                 Undo: the ZCode rea entry, the private rea-agents and its Node
      --node-version VERSION   Node.js version to fetch when none satisfies REA (default: 24.22.1)
      --rea-version VERSION    npm version spec for rea-agents (default: latest)
  -h, --help                   This text
USAGE
}

while [ $# -gt 0 ]; do
    case "$1" in
        --check)        CHECK=1; shift ;;
        --remove)       REMOVE=1; shift ;;
        --node-version) NODE_VERSION=${2:?--node-version needs a value}; shift 2 ;;
        --rea-version)  REA_VERSION=${2:?--rea-version needs a value}; shift 2 ;;
        -h|--help)      usage; exit 0 ;;
        *) echo "Unknown option: $1" >&2; usage >&2; exit 2 ;;
    esac
done

say()  { printf '%s\n' "$*"; }
ok()   { printf '    OK  %s\n' "$*"; }
act()  { printf '    >>  %s\n' "$*"; }
skip() { printf '    --  %s\n' "$*"; }
warn() { printf '    !!  %s\n' "$*" >&2; }

# Under Git Bash / MSYS / Cygwin this is Windows: the PowerShell implementation owns the
# win-x64 archive layout, npm.cmd and the HKCU-free tools directory, and it is the one the
# PowerShell installer calls. Delegating keeps a single Windows code path.
case "$(uname -s 2>/dev/null || echo unknown)" in
    MINGW*|MSYS*|CYGWIN*)
        script_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
        if command -v cygpath >/dev/null 2>&1; then
            ps_script=$(cygpath -w "$script_dir/install-rea.ps1")
        else
            ps_script=$(cd "$script_dir" && pwd -W 2>/dev/null || printf '%s' "$script_dir/install-rea.ps1")
            case "$ps_script" in
                *install-rea.ps1) ;;
                *) ps_script="$ps_script/install-rea.ps1" ;;
            esac
        fi
        if command -v powershell >/dev/null 2>&1; then
            delegate_args=""
            [ "$CHECK" -eq 1 ] && delegate_args="$delegate_args -Check"
            [ "$REMOVE" -eq 1 ] && delegate_args="$delegate_args -Remove"
            [ "$NODE_VERSION" = "24.22.1" ] || delegate_args="$delegate_args -NodeVersion $NODE_VERSION"
            [ "$REA_VERSION" = "latest" ] || delegate_args="$delegate_args -ReaVersion $REA_VERSION"
            # shellcheck disable=SC2086
            exec powershell -NoProfile -ExecutionPolicy Bypass -File "$ps_script" $delegate_args
        fi
        warn "this is Windows under a POSIX shell and PowerShell is unavailable; run scripts\\install-rea.ps1"
        exit 2
        ;;
esac

HOME_DIR=${HOME:?HOME is not set}
ZCODE_CONFIG="$HOME_DIR/.zcode/cli/config.json"
ZCODE_CONFIG_DIR="$HOME_DIR/.zcode/cli"

OS=$(uname -s 2>/dev/null || echo unknown)
ARCH=$(uname -m 2>/dev/null || echo unknown)
case "$OS" in
    Darwin*)
        DESKTOP_CONFIG="$HOME_DIR/Library/Application Support/Claude/claude_desktop_config.json"
        TOOLS_ROOT="$HOME_DIR/Library/Application Support/VisualMCP/tools"
        PLATFORM="darwin-$([ "$ARCH" = "arm64" ] && printf arm64 || printf x64)"
        ;;
    *)
        DESKTOP_CONFIG="${XDG_CONFIG_HOME:-$HOME_DIR/.config}/Claude/claude_desktop_config.json"
        TOOLS_ROOT="${XDG_DATA_HOME:-$HOME_DIR/.local/share}/visualmcp/tools"
        case "$ARCH" in
            aarch64|arm64) PLATFORM="linux-arm64" ;;
            *)             PLATFORM="linux-x64" ;;
        esac
        ;;
esac
REA_DIRECTORY="$TOOLS_ROOT/rea"

first_line() {
    while IFS= read -r line; do
        [ -n "$line" ] && { printf '%s' "$line"; return 0; }
    done
    return 1
}

# True when a "v24.22.1" line satisfies REA's floor (^22.23.4 || ^24.22.1 || >=26.12.1).
node_supported() {
    version=${1#v}
    major=${version%%.*}
    rest=${version#*.}
    minor=${rest%%.*}
    patch=${rest#*.}; patch=${patch%%[!0-9]*}
    [ -n "$major" ] && [ -n "$minor" ] && [ -n "$patch" ] || return 1
    [ "$major" -ge 27 ] && return 0
    { [ "$major" -eq 22 ] && [ "$minor" -eq 23 ] && [ "$patch" -ge 4 ]; } && return 0
    { [ "$major" -eq 22 ] && [ "$minor" -gt 23 ]; } && return 0
    { [ "$major" -eq 24 ] && [ "$minor" -eq 22 ] && [ "$patch" -ge 1 ]; } && return 0
    { [ "$major" -eq 24 ] && [ "$minor" -gt 22 ]; } && return 0
    { [ "$major" -eq 26 ] && { [ "$minor" -gt 12 ] || { [ "$minor" -eq 12 ] && [ "$patch" -ge 1 ]; }; }; } && return 0
    return 1
}

fetch() {
    if command -v curl >/dev/null 2>&1; then curl -fsSL "$1" -o "$2"
    elif command -v wget >/dev/null 2>&1; then wget -q "$1" -O "$2"
    else return 1
    fi
}

sha256_of() {
    if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1" | cut -d' ' -f1
    elif command -v shasum >/dev/null 2>&1; then shasum -a 256 "$1" | cut -d' ' -f1
    else return 1
    fi
}

# Downloads the official Node distribution for this host, verifies it against the
# SHASUMS256.txt published beside it, and extracts it under the per-user tools root.
# Sets NODE_BIN and NPM_BIN.
ensure_private_node() {
    node_directory="$TOOLS_ROOT/node-v$NODE_VERSION-$PLATFORM"
    NODE_BIN="$node_directory/bin/node"
    NPM_BIN="$node_directory/bin/npm"
    if [ -x "$NODE_BIN" ]; then return 0; fi

    archive="node-v$NODE_VERSION-$PLATFORM.tar.gz"
    base="https://nodejs.org/dist/v$NODE_VERSION"
    archive_path="$TOOLS_ROOT/$archive"
    sums_path="$TOOLS_ROOT/SHASUMS256.txt.$NODE_VERSION"

    mkdir -p "$TOOLS_ROOT"
    act "Node    ... downloading $base/$archive"
    if ! fetch "$base/$archive" "$archive_path"; then
        warn "could not download $base/$archive (no curl/wget, or offline)"
        return 1
    fi
    if ! fetch "$base/SHASUMS256.txt" "$sums_path"; then
        warn "could not download $base/SHASUMS256.txt"
        rm -f "$archive_path"
        return 1
    fi

    expected=$(awk -v file="$archive" '$2 == file { print $1 }' "$sums_path" | first_line)
    actual=$(sha256_of "$archive_path" || true)
    if [ -z "$expected" ] || [ -z "$actual" ]; then
        warn "could not verify $archive (no SHA-256 tool, or the file is not listed)"
        rm -f "$archive_path" "$sums_path"
        return 1
    fi
    if [ "$actual" != "$expected" ]; then
        warn "the SHA-256 of $archive does not match nodejs.org ($actual vs $expected)"
        rm -f "$archive_path" "$sums_path"
        return 1
    fi

    staging="$TOOLS_ROOT/extract-$$"
    rm -rf "$staging"
    mkdir -p "$staging"
    if ! tar -xzf "$archive_path" -C "$staging"; then
        warn "could not extract $archive"
        rm -rf "$staging" "$archive_path" "$sums_path"
        return 1
    fi
    rm -rf "$node_directory"
    mv "$staging/node-v$NODE_VERSION-$PLATFORM" "$node_directory"
    rm -rf "$staging" "$archive_path" "$sums_path"
    return 0
}

# Installs rea-agents into a private prefix with the given npm. Nothing is added to PATH
# and nothing is installed globally. A named version that differs from the installed one
# reinstalls, so --rea-version is an upgrade path; 'latest' leaves an existing install
# alone (repeat runs stay offline).
ensure_private_rea() {
    REA_SCRIPT="$REA_DIRECTORY/node_modules/rea-agents/scripts/rea.mjs"
    package_json="$REA_DIRECTORY/node_modules/rea-agents/package.json"

    install=0
    [ -f "$REA_SCRIPT" ] || install=1
    if [ "$install" -eq 0 ] && [ "$REA_VERSION" != "latest" ] && [ -f "$package_json" ]; then
        installed=$(sed -n 's/.*"version"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' "$package_json" | first_line || true)
        if [ -n "$installed" ] && [ "$installed" != "$REA_VERSION" ]; then
            skip "REA     ~ installed $installed, requested $REA_VERSION; reinstalling"
            install=1
        fi
    fi

    [ "$install" -eq 1 ] || return 0

    mkdir -p "$REA_DIRECTORY"
    act "REA     ... installing rea-agents@$REA_VERSION into $REA_DIRECTORY"
    if ! "$NPM_BIN" install --prefix "$REA_DIRECTORY" --no-fund --no-audit "rea-agents@$REA_VERSION"; then
        warn "npm install --prefix failed"
        return 1
    fi
    [ -f "$REA_SCRIPT" ]
}

# Undo what this script created. REA's registrations in other clients were written by
# REA's own setup, which owns their removal (`rea uninstall`), and a globally installed
# rea is the operator's; both are named in the message instead of being touched.
remove_rea_setup() {
    if [ -f "$ZCODE_CONFIG" ]; then
        editor=${NODE_BIN:-$(command -v node 2>/dev/null || true)}
        if [ -n "$editor" ]; then
            "$editor" - "$ZCODE_CONFIG" <<'NODE'
const fs = require('node:fs');
const file = process.argv[2];
if (!fs.existsSync(file)) process.exit(0);
let config = {};
try { config = JSON.parse(fs.readFileSync(file, 'utf8') || '{}'); } catch { process.exit(1); }
if (!config?.mcp?.servers?.rea) process.exit(0);
delete config.mcp.servers.rea;
fs.writeFileSync(file, JSON.stringify(config, null, 2) + '\n', 'utf8');
console.log(`    --  ZCode   <- removed mcp.servers.rea from ${file}`);
NODE
        fi
    fi

    for directory in "$REA_DIRECTORY" "$TOOLS_ROOT/node-v$NODE_VERSION-$PLATFORM"; do
        if [ -d "$directory" ]; then
            rm -rf "$directory"
            skip "removed $directory"
        fi
    done
    if [ -d "$TOOLS_ROOT" ] && [ -z "$(ls -A "$TOOLS_ROOT" 2>/dev/null || true)" ]; then
        rmdir "$TOOLS_ROOT" 2>/dev/null || true
    fi

    skip "REA's registrations in other clients are removed by 'rea uninstall'; a global rea is untouched."
}

# The clients VisualMCP installs for that REA also supports. REA's own --all-detected
# stops with needs_human when it detects none, which is not a failure: ZCode is
# registered below either way.
rea_clients() {
    clients=""
    if command -v claude >/dev/null 2>&1 || [ -f "$HOME_DIR/.claude.json" ]; then
        clients="$clients claude_code"
    fi
    if [ -f "$DESKTOP_CONFIG" ]; then
        clients="$clients claude_desktop"
    fi
    printf '%s' "$clients"
}

# REA's setup registers it with a client and installs its skill there; it is idempotent,
# so running it again is the documented way to refresh a registration. "$@" is the
# runner: an executable, then whatever it needs before its own arguments.
rea_setup() {
    clients=$(rea_clients)
    if [ -z "$clients" ]; then
        skip "REA     ~ no REA-supported client on this machine; only the ZCode registration is written"
        return 0
    fi

    client_args=""
    for client in $clients; do client_args="$client_args --client $client"; done
    act "REA     ... rea setup --yes$client_args"
    # The argument list is built here from REA's own client ids, never from user input.
    # shellcheck disable=SC2086
    if ! "$@" setup --yes $client_args; then
        warn "'rea setup' failed; run it yourself to finish."
        return 1
    fi
    return 0
}

# ZCode is outside REA's supported client list, so its registration is written here:
# <command> + <prefix argument…> + `mcp` is the stdio server a client launches. The JSON
# edit runs on whatever node is available (the private one included): every Node REA
# accepts can do it.
register_zcode_rea() {
    [ -d "$ZCODE_CONFIG_DIR" ] || return 0
    editor=${NODE_BIN:-$(command -v node 2>/dev/null || true)}
    [ -n "$editor" ] || return 0

    "$editor" - "$ZCODE_CONFIG" "$@" <<'NODE'
const fs = require('node:fs');
const [file, command, ...prefix] = process.argv.slice(2);
let config = {};
if (fs.existsSync(file) && fs.readFileSync(file, 'utf8').trim() !== '') {
  config = JSON.parse(fs.readFileSync(file, 'utf8'));
}
config.mcp ??= {};
config.mcp.servers ??= {};
if (config.mcp.servers.rea) {
  console.log('    --  ZCode   = mcp.servers.rea already registered');
  process.exit(0);
}
config.mcp.servers.rea = { type: 'stdio', command, args: [...prefix, 'mcp'], timeoutMs: 900000 };
fs.writeFileSync(file, JSON.stringify(config, null, 2) + '\n', 'utf8');
console.log(`    >>  ZCode   -> ${file} (mcp.servers.rea)`);
NODE
}

# A PATH shim on Windows resolves to rea.ps1, which a client cannot launch as stdio;
# the .cmd beside it is the executable form. Elsewhere the shim is the executable.
rea_launcher() {
    case "$1" in
        *.ps1)
            cmd_shim="${1%.ps1}.cmd"
            [ -f "$cmd_shim" ] && { printf '%s' "$cmd_shim"; return 0; }
            ;;
    esac
    printf '%s' "$1"
}

# --- remove mode ------------------------------------------------------------
if [ "$REMOVE" -eq 1 ]; then
    remove_rea_setup
    exit 0
fi

# --- resolve what is already there -----------------------------------------
if command -v rea >/dev/null 2>&1; then
    REA_PATH=$(command -v rea)
    output=$("$REA_PATH" --version 2>&1) || status=$?
    status=${status:-0}
    if [ "$status" -eq 0 ]; then
        version=$(printf '%s\n' "$output" | first_line || true)
        ok "REA     = installed: $version"
        if [ "$CHECK" -eq 1 ]; then exit 0; fi
        launcher=$(rea_launcher "$REA_PATH")
        rea_setup "$launcher" || exit 2
        register_zcode_rea "$launcher"
        ok "REA     = ready"
        exit 0
    fi

    skip "REA     ~ the 'rea' on PATH does not run (Node.js $(node --version 2>/dev/null || printf 'not on PATH')):"
    refusal=$(printf '%s\n' "$output" | first_line || true)
    [ -n "$refusal" ] && skip "          $refusal"
    skip "          falling back to a private install under $TOOLS_ROOT"
fi

# --- private Node + private rea-agents -------------------------------------
if command -v node >/dev/null 2>&1 && node_supported "$(node --version 2>/dev/null)"; then
    SYSTEM_NODE=1
    SYSTEM_NODE_VERSION=$(node --version)
else
    SYSTEM_NODE=0
    SYSTEM_NODE_VERSION=$(node --version 2>/dev/null || printf 'not installed')
fi

if [ "$CHECK" -eq 1 ]; then
    private_node="$TOOLS_ROOT/node-v$NODE_VERSION-$PLATFORM/bin/node"
    private_rea="$REA_DIRECTORY/node_modules/rea-agents/scripts/rea.mjs"
    if [ -x "$private_node" ]; then
        ok "Node    = $("$private_node" --version) (private install, $TOOLS_ROOT)"
        if [ -f "$private_rea" ] && "$private_node" "$private_rea" --version >/dev/null 2>&1; then
            ok "REA     = present (private install)"
            exit 0
        fi
        skip "REA     ~ the private Node is present but rea-agents is not; a run would install it"
        exit 2
    fi

    if [ "$SYSTEM_NODE" -eq 1 ]; then
        ok "Node    = $SYSTEM_NODE_VERSION (supported)"
        skip "REA     ~ not installed; a run would install rea-agents privately under $REA_DIRECTORY"
    else
        skip "Node    ~ $SYSTEM_NODE_VERSION is below REA's floor or missing; a run would download Node.js v$NODE_VERSION into $TOOLS_ROOT"
    fi
    exit 2
fi

if [ "$SYSTEM_NODE" -eq 1 ]; then
    NODE_BIN=$(command -v node)
    NPM_BIN=$(command -v npm || true)
    if [ -z "$NPM_BIN" ]; then
        warn "Node.js $SYSTEM_NODE_VERSION is on PATH but npm is not; install Node.js v$NODE_VERSION with npm"
        exit 2
    fi
else
    [ "$SYSTEM_NODE_VERSION" = "not installed" ] || skip "Node    ~ $SYSTEM_NODE_VERSION is below REA's floor; fetching v$NODE_VERSION"
    if ! ensure_private_node; then
        warn "could not prepare Node.js v$NODE_VERSION; install it yourself, then re-run this script."
        exit 2
    fi
    ok "Node    = $("$NODE_BIN" --version) ($(dirname "$(dirname "$NODE_BIN")"))"
fi

if ! ensure_private_rea; then
    warn "could not install rea-agents; check $REA_DIRECTORY"
    exit 2
fi

if ! rea_version=$("$NODE_BIN" "$REA_SCRIPT" --version 2>&1 | first_line); then
    warn "the private install does not run; re-run this script or check $REA_DIRECTORY"
    exit 2
fi
ok "REA     = $rea_version (private install)"

rea_setup "$NODE_BIN" "$REA_SCRIPT" || exit 2
register_zcode_rea "$NODE_BIN" "$REA_SCRIPT"
ok "REA     = ready"
exit 0
