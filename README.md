# Agent Assistant 📎

[한국어](README.ko.md)

A desktop app that tells you when your coding agent (Claude Code, Codex) is waiting on you: an Office Assistant–style character pops up with a speech balloon for permission prompts, questions and finished tasks.
The notification stays, and nags, until you respond, so a blocked agent never sits unnoticed while you are in another window.

## Installation

**macOS (Apple Silicon)** and **WSL**, in a terminal:

```bash
curl -fsSL https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.sh | bash
```

**Windows** (agents running natively, without WSL), in PowerShell:

```powershell
irm https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.ps1 | iex
```

The installer downloads the latest [release](https://github.com/90Byte/agent-assistant/releases/latest) and sets up everything:
the app, the `assistant-notify` CLI, the skill for Claude Code and Codex, and their hooks (your settings files are backed up
as `.bak-*`). Then it starts the app. Run it again to update. No .NET or other runtime is needed.

- **Codex** asks you to trust new hooks once: run `codex` and approve them when it says "hooks need review".
- **WSL** needs mirrored networking so that `127.0.0.1` in WSL reaches Windows: set `networkingMode=mirrored` under
  `[wsl2]` in `%UserProfile%\.wslconfig`, then run `wsl --shutdown`.
- **macOS**: the app is not signed with an Apple Developer ID. The installer signs it ad hoc and clears the download
  flag, so it starts normally; if macOS still complains, allow it in **System Settings → Privacy & Security**.
  The app lives in the menu bar, not the Dock.
- Turn on **Start with Windows** / **Open at login** in the menu so it is always there.

Where things go:

| | macOS | WSL | Windows |
|---|---|---|---|
| App | `~/Applications/AgentAssistant.app` | `%LOCALAPPDATA%\Programs\AgentAssistant` | `%LOCALAPPDATA%\Programs\AgentAssistant` |
| CLI | `~/.local/bin/assistant-notify` | `~/.local/bin/assistant-notify` | same folder as the app (added to `PATH`) |
| Settings | `~/Library/Application Support/AgentAssistant` | `%APPDATA%\AgentAssistant` | `%APPDATA%\AgentAssistant` |

**Uninstall** (your settings folder is kept):

```bash
curl -fsSL https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.sh | bash -s -- --uninstall
```
```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.ps1))) -Uninstall
```

Option: `--no-stop` (PowerShell: `-NoStop`) leaves out the Codex notification at the end of every turn.

## How it works

Hooks and a skill in your agents call `assistant-notify`, which sends the notification to the app over a local HTTP port.
Runs on **Windows** (including agents in WSL) and **macOS (Apple Silicon)**. The default character is Clipper, a paperclip
drawn in code; the original Microsoft Agent characters work too if you have their files.

```
Agents (terminal / WSL)                          Desktop
┌─────────────────────────┐  HTTP POST /notify   ┌──────────────────────────────────┐
│ Claude Code hooks/skill │ ───────────────────▶ │ Agent Assistant (Avalonia)       │
│ Codex hooks/skill       │   127.0.0.1:47823    │  transparent topmost window      │
│ any script (curl)       │                      │  balloon · sound · nag · .acs    │
└─────────────────────────┘                      └──────────────────────────────────┘
           assistant-notify (cross-agent CLI)
```

## When does it speak up?

| Agent | Event | Notification |
|---|---|---|
| Claude Code | `Notification` (permission_prompt / idle_prompt / elicitation_dialog) | Needs approval / Waiting for input / Question |
| Codex | `PermissionRequest` | Needs approval (shows the command) |
| Codex | `Stop` (turn finished) | Done, with the last reply. Skip it with `./install.sh --no-stop` |
| Both | the `assistant-notify` skill | The agent asks for something, asks a question, reports a result or an error |
| Both | `UserPromptSubmit`, `PostToolUse` | The session's notification is **cleared** (you approved or answered) |

Each session keeps one notification at a time.

## Sending notifications yourself

```bash
assistant-notify -t "Deploy?" -k question -s claude "Deploy to staging now?"
assistant-notify --ping          # is the app running?
assistant-notify --clear         # clear everything
curl -s 127.0.0.1:47823/notify -H 'Content-Type: application/json' \
     -d '{"title":"hi","message":"from curl","kind":"request","source":"script"}'
```

`kind`: `request` · `permission` · `question` · `idle` · `done` · `error` · `info`

## Controls

- **Click the balloon**: dismiss it (shows the next one).
- **Drag the character**: move it (the position is saved).
- **Ctrl + wheel** (macOS: ⌘ + scroll) over the character: resize in 10% steps. The **Size** menu has presets
  from 75% to 300%. Each character remembers its own size.
- **Right-click the character / tray icon (macOS: menu bar)**: test notification, character, size, language, sound,
  hide when idle, start at login, settings folder, quit.

## Settings: `config.json`

The settings folder is `%APPDATA%\AgentAssistant\` on Windows and `~/Library/Application Support/AgentAssistant/`
on macOS. **Open settings folder** in the menu takes you there.

```jsonc
{
  "port": 47823,
  "character": "clipper",        // character name
  "language": "auto",           // "auto" | "en" | "ko" | a code added in the lang folder
  "sound": true,
  "soundFile": null,            // custom .wav
  "nagIntervalSeconds": 45,     // 0 turns nagging off
  "nagSound": false,
  "hideWhenIdle": false,
  "scale": 1.0,                 // default size of the built-in Clipper and PNG packs
  "acsScale": 1.5,              // default size of .acs characters (their frames are small)
  "characterScales": {},        // per-character sizes, saved from the menu / wheel
  "characterSounds": true,      // the .acs characters' own sounds
  "acsReverseLayers": false
}
```

If you change the port, set `AGENT_ASSISTANT_URL=http://127.0.0.1:<port>` for the CLI as well.

## Languages

The menus and the app's own messages are built in for **English** and **Korean**. Agent messages are shown as sent.

- `"language": "auto"` follows the OS display language and falls back to English. Change it from the **Language** menu.
- Hook notifications carry no title; the app writes one in the current language (e.g. "Codex is waiting for approval").
- To add a language without rebuilding, create a template and translate it:
  ```bash
  AgentAssistant --export-lang en ja.json
  ```
  Translate `strings`, set `name`, and save it as `lang/ja.json` in the settings folder. Missing keys fall back to English.
  The same file format can override single strings of a built-in language (e.g. `lang/en.json`).
- To build a language into the app, add a dictionary to `src/AgentAssistant/Strings.cs`. A unit test checks that every
  language has the same keys and placeholders.

## Characters: Clipper and the original Microsoft Agents

The default character is **Clipper**, a paperclip drawn in code. It blinks, looks around, and raises its eyebrows
when something happens. If you miss the real thing, the app plays **Microsoft Agent character files (`.acs`)**,
with their original animations and sounds, following the MS Agent playback rules.

- The characters (Clippy is `CLIPPIT.ACS`; also Merlin, Genie, Peedy, Robby, Rover, Links, …) were distributed by
  Microsoft and with Office 97–2003. **Microsoft owns them, so this project does not include them or link to
  copies.** If you have the files, use them on your own machine.
- **Drag an `.acs` file onto the character**, or use **[Choose .acs file]** in the first-run balloon, or
  **Character → Import character file (.acs)…** in the menu. The file is copied to `characters` in the settings
  folder and appears in the character menu.
- On Windows with MS Agent installed, characters in `C:\Windows\msagent\chars\` show up automatically.
- The first-run balloon can be reopened from the menu: **How to use the original characters**.

| Situation | Animation |
|---|---|
| Appearing | the `Showing` state (`Show`) |
| Idle | a random `IdlingLevel1/2/3` animation every 8–20 s |
| Approval, request, question, error, nag | `GetAttention` |
| Task finished | `Congratulate` |

- Turn the characters' own sounds off with `characterSounds`.
- If a character's layers look wrong, try `acsReverseLayers: true`.

### Your own character (PNG pack)

Copy `characters/_template` to `characters/<name>/` in the settings folder and fill in `character.json`.
States: `idle` (required), `alert`, `done`; each can set `fps`, `loop` and `then`.

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download). Everything is C#; the shell scripts only call
`dotnet` and copy files.

```bash
./build.sh          # Windows app, macOS app and the WSL CLI (from WSL it uses the Windows dotnet)
./build.sh win      # dist/win/AgentAssistant.exe + assistant-notify.exe
./build.sh linux    # dist/linux-x64/assistant-notify (the CLI for WSL)
./build.sh mac      # dist/mac/AgentAssistant.app
./build.sh release  # all of the above plus the release assets in dist/release/
./build.sh test     # unit tests (same as: dotnet test AgentAssistant.slnx)
```

On Windows without WSL, `build.cmd` builds the Windows version. Running `./install.sh` or `.\install.ps1` from the
repository installs your local build instead of downloading a release.

| Path | What it is |
|---|---|
| `src/AgentAssistant/` | The overlay app (Avalonia, .NET 10) for Windows and macOS, with a tiny HTTP server bound to `127.0.0.1` |
| `src/AssistantNotify/` | `assistant-notify`, the cross-agent CLI: notifications, hook adapter (`--hook claude\|codex`), hook installer, app autostart |
| `tests/AgentAssistant.Tests/` | Unit tests (xUnit): `.acs` parser against a synthetic character, hook mapping, hook installer, CLI options, translations |
| `tools/Pack/` | Packaging: the macOS app bundle and the release archives |
| `skills/assistant-notify/` | The skill that lets agents ask for your attention themselves |
| `characters/_template/` | Template for custom PNG character packs |
| `install.sh`, `install.ps1` | Installers (macOS/WSL, Windows) |

### Developer tools

- `AgentAssistant --acs-dump <file.acs> <output dir> [animations...]` writes the states and animations to `dump.txt`
  and the first frames as BMP files.
- The tests build a synthetic `.acs` file (plain shapes) in `tests/AgentAssistant.Tests/AcsSynth.cs`.

## HTTP API

| Method | Path | Body |
|---|---|---|
| GET | `/health` | – |
| POST | `/notify` | `{title?, message, kind, source, session?, project?}` |
| POST | `/clear` | `{session?}` / `{id?}` / `{}` (all) |

POST requires `Content-Type: application/json`, which stops web pages from sending notifications behind your back.

## License

[GPL-3.0-or-later](LICENSE). Installing and using it, at home or at work, and modifying it for yourself are
unrestricted; if you distribute a modified version, you must share its source under the same license.
The `.acs` parser is ported from vivify (MIT); see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
Microsoft Agent, Clippy and the Office Assistant characters are trademarks or works of Microsoft. This project is
not affiliated with Microsoft.
