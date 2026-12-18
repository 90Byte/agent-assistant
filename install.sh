#!/usr/bin/env bash
# Agent Assistant installer for macOS (Apple Silicon) and WSL.
#
#   curl -fsSL https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.sh | bash
#   curl -fsSL https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.sh | bash -s -- --uninstall
#
# Options: --uninstall, --no-stop (skip the Codex "Stop" notification).
# Run from a repository checkout with a build in dist/, it installs that build; otherwise it downloads
# the latest release (or AGENT_ASSISTANT_VERSION, e.g. v0.1.0). Safe to run repeatedly.
#
# Installs: the app (macOS: ~/Applications; WSL: %LOCALAPPDATA%\Programs\AgentAssistant on Windows),
# the assistant-notify CLI (~/.local/bin), the skill for Claude Code and Codex, and their hooks.
set -euo pipefail

# Everything is inside main so that bash has read the whole script before running any of it
# (important for curl | bash: nothing can then swallow the rest of the script from stdin).
main() {

REPO="90Byte/agent-assistant"
MODE="install"
HOOK_ARGS=()
for arg in "$@"; do
  case "$arg" in
    --uninstall) MODE="uninstall" ;;
    --no-stop) HOOK_ARGS+=(--no-stop) ;;
    *) echo "unknown option: $arg" >&2; exit 1 ;;
  esac
done

say() { printf '%s\n' "$*"; }
die() { printf 'error: %s\n' "$*" >&2; exit 1; }

# A repository checkout? (not when piped from curl)
ROOT=""
if [[ -n "${BASH_SOURCE[0]:-}" && -f "${BASH_SOURCE[0]}" ]]; then
  ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
fi

case "$(uname -s)" in
  Darwin)
    [[ "$(uname -m)" == arm64 ]] || die "macOS builds are for Apple Silicon only."
    PLATFORM=mac ;;
  Linux)
    grep -qi microsoft /proc/version 2>/dev/null || die "Linux is supported inside WSL only (the app runs on Windows)."
    PLATFORM=wsl ;;
  *) die "unsupported OS. On Windows, use install.ps1 from PowerShell." ;;
esac

BIN_DIR="$HOME/.local/bin"
LINK="$BIN_DIR/assistant-notify"
LIB_DIR="$HOME/.local/lib/agent-assistant"
SKILL_DIRS=("$HOME/.claude/skills" "$HOME/.codex/skills")
MAC_APP="$HOME/Applications/AgentAssistant.app"

if [[ $PLATFORM == wsl ]]; then
  WIN_LOCALAPPDATA="$(cmd.exe /c 'echo %LOCALAPPDATA%' </dev/null 2>/dev/null | tr -d '\r')"
  [[ -n "$WIN_LOCALAPPDATA" && "$WIN_LOCALAPPDATA" != *%* ]] || die "cannot reach Windows from WSL (is interop enabled?)"
  WIN_APP_DIR_W="$WIN_LOCALAPPDATA\\Programs\\AgentAssistant"
  WIN_APP_DIR="$(wslpath -u "$WIN_APP_DIR_W")"
  CLI_BIN="$LIB_DIR/assistant-notify"
else
  CLI_BIN="$MAC_APP/Contents/MacOS/assistant-notify"
fi

stop_app() {
  if [[ $PLATFORM == wsl ]]; then
    taskkill.exe /IM AgentAssistant.exe /F </dev/null >/dev/null 2>&1 || true
    for _ in $(seq 1 20); do
      tasklist.exe /FI "IMAGENAME eq AgentAssistant.exe" </dev/null 2>/dev/null | grep -qi agentassistant || break
      sleep 0.5
    done
  else
    pkill -x AgentAssistant 2>/dev/null || true
  fi
}

download() { # <asset> <output file>
  local tag="${AGENT_ASSISTANT_VERSION:-}" url
  if [[ -n "$tag" ]]; then url="https://github.com/$REPO/releases/download/$tag/$1"
  else url="https://github.com/$REPO/releases/latest/download/$1"; fi
  say "Downloading $1"
  curl -fL --progress-bar -o "$2" "$url" || die "download failed: $url"
}

install_skills() { # <folder that contains assistant-notify/SKILL.md>
  for d in "${SKILL_DIRS[@]}"; do
    mkdir -p "$d"
    rm -rf "${d:?}/assistant-notify"
    cp -R "$1/assistant-notify" "$d/assistant-notify"
    say "✓ Skill: $d/assistant-notify"
  done
}

install_wsl() {
  local tmp; tmp="$(mktemp -d)"
  local win_src cli_src skills_src
  if [[ -n "$ROOT" && -f "$ROOT/dist/win/AgentAssistant.exe" && -f "$ROOT/dist/linux-x64/assistant-notify" ]]; then
    say "Installing the local build from $ROOT/dist"
    win_src="$ROOT/dist/win"; cli_src="$ROOT/dist/linux-x64/assistant-notify"; skills_src="$ROOT/skills"
  else
    download agent-assistant-windows-x64.zip "$tmp/win.zip"
    download assistant-notify-linux-x64.tar.gz "$tmp/cli.tar.gz"
    mkdir -p "$tmp/cli" && tar -xzf "$tmp/cli.tar.gz" -C "$tmp/cli"
    win_src=""; cli_src="$tmp/cli/assistant-notify"; skills_src="$tmp/cli/skills"
  fi

  stop_app
  mkdir -p "$WIN_APP_DIR"
  if [[ -n "$win_src" ]]; then
    cp -f "$win_src/AgentAssistant.exe" "$win_src/assistant-notify.exe" "$WIN_APP_DIR/"
  else
    # Windows' own tar (bsdtar) extracts zip files, so WSL needs no unzip.
    cp -f "$tmp/win.zip" "$WIN_APP_DIR/.download.zip"
    (cd "$WIN_APP_DIR" && tar.exe -xf .download.zip AgentAssistant.exe assistant-notify.exe) </dev/null || die "extracting the Windows app failed"
    rm -f "$WIN_APP_DIR/.download.zip"
  fi
  say "✓ App: $WIN_APP_DIR_W\\AgentAssistant.exe"

  # Hooks run on every tool call and WSL reads /mnt/... slowly: keep the CLI on the Linux disk,
  # and record where the Windows app is so the CLI can start it.
  mkdir -p "$LIB_DIR"
  cp -f "$cli_src" "$LIB_DIR/assistant-notify.new" && mv -f "$LIB_DIR/assistant-notify.new" "$CLI_BIN"
  chmod +x "$CLI_BIN"
  printf '%s\n' "$WIN_APP_DIR/AgentAssistant.exe" > "$LIB_DIR/agent-assistant-app-path"
  install_skills "$skills_src"
  rm -rf "$tmp"
}

install_mac() {
  local tmp; tmp="$(mktemp -d)"
  local src="$ROOT/dist/mac/AgentAssistant.app"
  if [[ -n "$ROOT" && -d "$src" ]]; then
    say "Installing the local build from $ROOT/dist"
  else
    download agent-assistant-macos-arm64.zip "$tmp/app.zip"
    ditto -x -k "$tmp/app.zip" "$tmp"
    src="$tmp/AgentAssistant.app"
  fi
  stop_app
  mkdir -p "$HOME/Applications"
  rm -rf "$MAC_APP"
  ditto "$src" "$MAC_APP"
  rm -rf "$tmp"
  chmod +x "$MAC_APP/Contents/MacOS/AgentAssistant" "$CLI_BIN"
  # Drop the "downloaded from the internet" flag and sign ad hoc:
  # Apple Silicon does not run unsigned executables.
  xattr -dr com.apple.quarantine "$MAC_APP" 2>/dev/null || true
  codesign --force --deep --sign - "$MAC_APP" >/dev/null 2>&1 || say "! codesign failed; macOS may refuse to start the app."
  say "✓ App: $MAC_APP"
  install_skills "$MAC_APP/Contents/Resources/skills"
}

start_app() {
  if [[ $PLATFORM == wsl ]]; then
    (cd "$WIN_APP_DIR" && setsid -f ./AgentAssistant.exe </dev/null >/dev/null 2>&1)   # -f: never wait for it
  else
    open -g -a "$MAC_APP" || true
  fi
}

if [[ "$MODE" == install ]]; then
  if [[ $PLATFORM == wsl ]]; then install_wsl; else install_mac; fi
  mkdir -p "$BIN_DIR"
  ln -sfn "$CLI_BIN" "$LINK"
  say "✓ CLI: $LINK"
  "$CLI_BIN" --install-hooks --command "$LINK" ${HOOK_ARGS[@]+"${HOOK_ARGS[@]}"} </dev/null
  start_app
  say ""
  case ":$PATH:" in *":$BIN_DIR:"*) ;; *) say "! $BIN_DIR is not on your PATH. Add it to use assistant-notify by hand (the hooks do not need it)." ;; esac
  say "Done. Try: assistant-notify -t 'Hello' 'This is a test from Agent Assistant'"
  say "Codex asks you to trust new hooks once: run codex and approve them when it says \"hooks need review\"."
else
  if [[ -x "$CLI_BIN" ]]; then "$CLI_BIN" --uninstall-hooks
  else say "! assistant-notify not found: remove its entries from ~/.claude/settings.json and ~/.codex/hooks.json by hand."; fi
  stop_app
  rm -f "$LINK"
  rm -rf "$LIB_DIR"
  for d in "${SKILL_DIRS[@]}"; do rm -rf "${d:?}/assistant-notify"; done
  say "✓ CLI and skill removed"
  if [[ $PLATFORM == wsl ]]; then
    reg.exe delete 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' /v AgentAssistant /f </dev/null >/dev/null 2>&1 || true
    rm -rf "$WIN_APP_DIR"
    say "✓ App removed: $WIN_APP_DIR_W"
  else
    rm -f "$HOME/Library/LaunchAgents/com.agentassistant.app.plist"
    rm -rf "$MAC_APP"
    say "✓ App removed: $MAC_APP"
  fi
  say "Your settings are kept in the settings folder (AgentAssistant); delete it to remove them too."
fi
}

main "$@"
