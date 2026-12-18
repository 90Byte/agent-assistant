# Agent Assistant 📎

[English](README.md)

코딩 에이전트(Claude Code, Codex)가 권한 승인·질문·작업 완료로 사용자를 기다리면, 오피스 길잡이 스타일 캐릭터가 화면에 튀어나와 말풍선으로 알려 주는 데스크톱 앱입니다.
알림은 사용자가 응답할 때까지 남아서 재촉하므로, 다른 창을 보는 사이 멈춘 에이전트를 놓치지 않습니다.

> 이 문서는 [README.md](README.md)(영어)의 번역입니다. 내용이 다르면 영어판이 기준입니다.

## 설치

**macOS(Apple Silicon)** 와 **WSL** 은 터미널에서:

```bash
curl -fsSL https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.sh | bash
```

**Windows**(WSL 없이 Windows 에서 직접 돌리는 에이전트)는 PowerShell 에서:

```powershell
irm https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.ps1 | iex
```

설치 스크립트가 최신 [릴리즈](https://github.com/90Byte/agent-assistant/releases/latest)를 받아 앱, `assistant-notify` CLI, Claude Code·Codex 스킬과 훅을 모두 설치하고 앱을 실행합니다. 기존 설정 파일은 `.bak-*` 로 백업합니다. 다시 실행하면 업데이트됩니다. .NET 같은 런타임은 필요 없습니다.

- **Codex** 는 새 훅을 한 번 신뢰 승인해야 합니다. `codex` 를 실행해 "hooks need review" 안내에서 승인하세요.
- **WSL** 은 미러 네트워킹이 필요합니다. `%UserProfile%\.wslconfig` 의 `[wsl2]` 에 `networkingMode=mirrored` 를 넣고 `wsl --shutdown` 하세요.
- **macOS**: Apple Developer ID 서명은 없습니다. 설치 스크립트가 ad-hoc 서명을 하고 다운로드 표시를 지우므로 보통 그대로 실행됩니다. 그래도 막히면 **시스템 설정 → 개인정보 보호 및 보안**에서 허용하세요. 앱은 Dock 이 아니라 메뉴 막대에 있습니다.
- 메뉴의 **Windows 시작 시 실행** / **로그인 시 실행**을 켜 두면 편합니다.

**제거** (설정 폴더는 남습니다):

```bash
curl -fsSL https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.sh | bash -s -- --uninstall
```
```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/90Byte/agent-assistant/main/install.ps1))) -Uninstall
```

`--no-stop` (PowerShell 은 `-NoStop`) 을 붙이면 Codex 의 턴 종료 알림을 빼고 설치합니다.

## 동작 방식

에이전트의 훅과 스킬이 `assistant-notify` 를 호출하고, `assistant-notify` 가 로컬 HTTP 포트로 앱에 알림을 보냅니다. **Windows**(WSL 안의 에이전트 포함)와 **macOS(Apple Silicon)** 를 지원합니다. 기본 캐릭터는 코드로 그린 클립 캐릭터 클리퍼(Clipper)이고, 원본 Microsoft Agent 캐릭터 파일이 있으면 그것도 쓸 수 있습니다.

## 어떤 때 알림이 오나

| 에이전트 | 이벤트 | 알림 |
|---|---|---|
| Claude Code | `Notification` (permission_prompt / idle_prompt / elicitation_dialog) | 권한 승인 필요 / 입력 대기 중 / 질문 |
| Codex | `PermissionRequest` | 권한 승인 필요 (명령 표시) |
| Codex | `Stop` (턴 종료) | 작업 완료 + 마지막 응답. 원치 않으면 `./install.sh --no-stop` |
| 둘 다 | 스킬 `assistant-notify` | 에이전트가 직접 요청/질문/완료/오류 알림 |
| 둘 다 | `UserPromptSubmit`, `PostToolUse` | 해당 세션 알림 **자동 정리** (승인했거나 답했으면 사라짐) |

같은 세션의 알림은 하나만 유지됩니다.

## 직접 보내기

```bash
assistant-notify -t "배포 확인" -k question -s claude "staging 에 배포할까요?"
assistant-notify --ping          # 앱 상태
assistant-notify --clear         # 전부 지우기
curl -s 127.0.0.1:47823/notify -H 'Content-Type: application/json' \
     -d '{"title":"hi","message":"from curl","kind":"request","source":"script"}'
```

`kind`: `request` · `permission` · `question` · `idle` · `done` · `error` · `info`

## 조작

- **말풍선 클릭**: 현재 알림 닫기(다음 알림 표시)
- **캐릭터 드래그**: 위치 이동(저장됨)
- **Ctrl + 휠** (macOS 는 ⌘ + 스크롤): 캐릭터 크기를 10%씩 조절합니다. 메뉴의 **크기**에서 75~300% 를 고를 수도 있고, 크기는 캐릭터마다 따로 저장됩니다.
- **캐릭터 우클릭 / 트레이 아이콘(macOS 는 메뉴 막대)**: 테스트 알림, 캐릭터, 크기, 언어, 소리, 알림 없을 때 숨기기, 시작 시 실행, 설정 폴더, 종료

## 설정 — `config.json`

설정 폴더는 Windows 에서 `%APPDATA%\AgentAssistant\`, macOS 에서 `~/Library/Application Support/AgentAssistant/` 입니다. 메뉴의 **설정 폴더 열기**로 바로 열 수 있습니다. 항목 설명은 [영어판](README.md#settings-configjson)을 참고하세요.

포트를 바꾸면 CLI 쪽에도 `AGENT_ASSISTANT_URL=http://127.0.0.1:<port>` 를 설정하세요.

## 언어

메뉴와 앱 자체 문구는 **영어**와 **한국어**를 내장하고 있습니다. 에이전트가 보낸 메시지는 그대로 표시합니다.

- `"language": "auto"` 는 OS 표시 언어를 따르고, 지원하지 않는 언어면 영어를 씁니다. 메뉴의 **언어 (Language)** 에서 바꿀 수 있습니다.
- 훅 알림에는 제목이 없고, 앱이 현재 언어로 제목을 만듭니다(예: "Codex 승인 대기 중").
- 다시 빌드하지 않고 언어를 추가하려면 템플릿을 만들어 번역합니다.
  ```bash
  AgentAssistant --export-lang en ja.json
  ```
  `strings` 를 번역하고 `name` 을 바꾼 뒤 설정 폴더의 `lang/ja.json` 으로 넣으면 됩니다. 빠진 키는 영어로 표시됩니다.
- 앱에 내장하려면 `src/AgentAssistant/Strings.cs` 에 사전을 추가하세요. 모든 언어의 키와 자리표시자가 같은지 단위 테스트가 확인합니다.

## 캐릭터: 클리퍼와 원조 Microsoft Agent

기본 캐릭터는 코드로 그린 클립 **클리퍼(Clipper)** 입니다. 원조가 그리우면 **Microsoft Agent 캐릭터 파일(`.acs`)** 을 넣으면 됩니다. 원본 애니메이션과 효과음을 MS Agent 규칙대로 재생합니다.

- 이 캐릭터들(클리피는 `CLIPPIT.ACS`, 그 밖에 Merlin, Genie, Peedy, Robby, Rover, Links…)은 Microsoft 와 Office 97–2003 이 배포했습니다. **저작권이 Microsoft 에 있어서 이 프로젝트는 파일을 포함하지도, 사본으로 링크하지도 않습니다.** 갖고 있는 파일을 자기 PC 에서 쓰세요.
- `.acs` 파일을 **캐릭터 위로 끌어다 놓거나**, 첫 실행 말풍선의 **[.acs 파일 선택]**, 또는 메뉴의 **캐릭터 → 캐릭터 파일(.acs) 가져오기…** 를 쓰면 됩니다. 파일은 설정 폴더의 `characters` 로 복사되고 캐릭터 메뉴에 나타납니다.
- Windows 에 MS Agent 가 설치돼 있으면 `C:\Windows\msagent\chars\` 의 캐릭터가 자동으로 나옵니다.
- 첫 실행 안내는 메뉴의 **원본 캐릭터 적용 안내** 에서 다시 볼 수 있습니다.

| 상황 | 애니메이션 |
|---|---|
| 등장 | `Showing` 상태 (`Show`) |
| 평소 | 8~20초마다 `IdlingLevel1/2/3` 중 무작위 |
| 승인·요청·질문·오류 알림, 재촉 | `GetAttention` |
| 작업 완료 | `Congratulate` |

### 직접 그린 캐릭터 (PNG 팩)

`characters/_template` 을 설정 폴더의 `characters/<이름>/` 으로 복사하고 `character.json` 을 채우면 됩니다. 상태는 `idle`(필수), `alert`, `done` 이고, 상태마다 `fps`, `loop`, `then` 을 지정할 수 있습니다.

## 소스에서 빌드

[.NET 10 SDK](https://dotnet.microsoft.com/download) 가 필요합니다. 코드는 모두 C# 이고, 셸 스크립트는 `dotnet` 호출과 파일 복사만 합니다.

```bash
./build.sh          # Windows 앱, macOS 앱, WSL 용 CLI (WSL 에서는 Windows 의 dotnet 사용)
./build.sh release  # 위 전부 + dist/release/ 에 릴리즈 파일
./build.sh test     # 단위 테스트 (dotnet test AgentAssistant.slnx 와 같음)
```

WSL 없이 Windows 에서는 `build.cmd` 를 씁니다. 저장소 안에서 `./install.sh` 나 `.\install.ps1` 을 실행하면 릴리즈 대신 로컬 빌드를 설치합니다. 저장소 구성은 [영어판](README.md#building-from-source)을 참고하세요.

## 라이선스

[GPL-3.0-or-later](LICENSE). 개인이나 회사에서 설치해 쓰는 것, 자기 용도로 고쳐 쓰는 것에는 제한이 없습니다. 수정한 버전을 배포할 때만 같은 라이선스로 소스를 공개해야 합니다.
`.acs` 파서는 vivify(MIT)를 옮긴 것입니다. 자세한 내용은 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 를 참고하세요.
Microsoft Agent, Clippy, Office 길잡이 캐릭터는 Microsoft 의 상표 또는 저작물이며, 이 프로젝트는 Microsoft 와 관련이 없습니다.
