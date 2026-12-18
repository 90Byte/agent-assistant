#!/usr/bin/env bash
# Builds Agent Assistant. Works on macOS/Linux with dotnet, and from WSL using the Windows dotnet.
#   ./build.sh          everything: Windows, macOS, and the WSL/Linux CLI
#   ./build.sh win      Windows: dist/win/AgentAssistant.exe + assistant-notify.exe
#   ./build.sh mac      macOS:   dist/mac/AgentAssistant.app (+ zip), CLI and skill inside the bundle
#   ./build.sh linux    Linux CLI for WSL: dist/linux-x64/assistant-notify
#   ./build.sh release  everything, plus the release assets in dist/release/
#   ./build.sh test     run the unit tests
# All builds are self-contained: users do not need to install .NET.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
TARGET="${1:-all}"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/Directory.Build.props")"
cd "$ROOT"

if command -v cmd.exe >/dev/null 2>&1 && [[ "$ROOT" == /mnt/* ]]; then
  DOTNET=(cmd.exe /c dotnet)   # WSL -> Windows dotnet; the current /mnt/... folder maps to a Windows path
  S='\'
else
  DOTNET=(dotnet)
  S='/'
fi
APP="src${S}AgentAssistant"
CLI="src${S}AssistantNotify"
SINGLE=(-p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true)
QUIET=(-nologo -v q)

publish_cli() { # <rid> <output dir>
  "${DOTNET[@]}" publish "$CLI" -c Release -r "$1" --self-contained true "${SINGLE[@]}" \
    -p:PublishTrimmed=true -p:PublishReadyToRun=true -o "$2" "${QUIET[@]}"
}

stop_running_app() {
  command -v taskkill.exe >/dev/null 2>&1 || return 0
  taskkill.exe /IM AgentAssistant.exe /F >/dev/null 2>&1 || true
  for _ in $(seq 1 20); do   # wait until the exe is no longer locked
    tasklist.exe /FI "IMAGENAME eq AgentAssistant.exe" 2>/dev/null | grep -qi agentassistant || break
    sleep 0.5
  done
}

if [[ "$TARGET" == test ]]; then
  "${DOTNET[@]}" test AgentAssistant.slnx "${QUIET[@]}"
  exit
fi

[[ "$TARGET" == release ]] && BUILD=all || BUILD="$TARGET"

if [[ "$BUILD" == all || "$BUILD" == win ]]; then
  stop_running_app
  rm -rf dist/win
  "${DOTNET[@]}" publish "$APP" -c Release -r win-x64 --self-contained true "${SINGLE[@]}" \
    -p:EnableCompressionInSingleFile=true -o "dist${S}win" "${QUIET[@]}"
  publish_cli win-x64 "dist${S}win"
  rm -f dist/win/*.pdb
  echo "✓ $ROOT/dist/win/AgentAssistant.exe"
  echo "✓ $ROOT/dist/win/assistant-notify.exe"
fi

if [[ "$BUILD" == all || "$BUILD" == linux ]]; then
  rm -rf dist/linux-x64
  publish_cli linux-x64 "dist${S}linux-x64"
  rm -f dist/linux-x64/*.pdb
  chmod +x dist/linux-x64/assistant-notify 2>/dev/null || true
  echo "✓ $ROOT/dist/linux-x64/assistant-notify"
fi

if [[ "$BUILD" == all || "$BUILD" == mac ]]; then
  rm -rf dist/mac-publish dist/mac
  "${DOTNET[@]}" publish "$APP" -c Release -r osx-arm64 --self-contained true -o "dist${S}mac-publish" "${QUIET[@]}"
  publish_cli osx-arm64 "dist${S}mac-publish"
  "${DOTNET[@]}" run --project "tools${S}Pack" -c Release -- mac-app "dist${S}mac-publish" "skills" "dist${S}mac" "$VERSION" >/dev/null
  rm -rf dist/mac-publish
  echo "✓ $ROOT/dist/mac/AgentAssistant.app"
  echo "✓ $ROOT/dist/mac/agent-assistant-macos-arm64.zip"
fi

if [[ "$TARGET" == release ]]; then
  # The assets install.sh / install.ps1 download from GitHub Releases.
  rm -rf dist/release dist/stage
  mkdir -p dist/release dist/stage/win/skills dist/stage/linux/skills
  cp dist/win/AgentAssistant.exe dist/win/assistant-notify.exe dist/stage/win/
  cp -r skills/assistant-notify dist/stage/win/skills/
  "${DOTNET[@]}" run --project "tools${S}Pack" -c Release -- zip "dist${S}stage${S}win" "dist${S}release${S}agent-assistant-windows-x64.zip" >/dev/null
  cp dist/linux-x64/assistant-notify dist/stage/linux/
  cp -r skills/assistant-notify dist/stage/linux/skills/
  tar -czf dist/release/assistant-notify-linux-x64.tar.gz -C dist/stage/linux \
    --owner=0 --group=0 --mode='u+rwX,go+rX,go-w' assistant-notify skills
  cp dist/mac/agent-assistant-macos-arm64.zip dist/release/
  rm -rf dist/stage
  (cd dist/release && sha256sum -- * > SHA256SUMS)
  echo "✓ $ROOT/dist/release/ (v$VERSION)"
  ls -la dist/release | tail -n +4
fi
