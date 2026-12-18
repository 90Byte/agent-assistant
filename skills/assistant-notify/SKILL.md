---
name: assistant-notify
description: Get the user's attention through the Agent Assistant desktop character when you need them to do something — answer a question, make a decision, approve an action outside your permissions, do a manual step (log in, plug in a device, check a UI, provide a secret), or look at a finished long-running task. Use it right before you stop and wait on the user, especially when the user may not be watching the terminal.
---

# assistant-notify

The user runs **Agent Assistant**, a desktop overlay that pops up a character (Clipper the paperclip by default) with a speech balloon. Use it whenever you are about to block on the user, because they often miss terminal output.

## When to use

- You need a decision, answer, or confirmation before continuing.
- You need the user to do a manual step (log in, run an interactive command, check something on screen, provide credentials).
- A long task finished and the user asked to be told, or the result needs their review.
- Something failed in a way only the user can fix.

Do not use it for routine progress updates. Send one notification per blocking moment.

## How

Run the command, then stop and ask your question in the chat as usual. The notification only points the user back here. It does not replace the question.

```bash
assistant-notify --source <claude|codex> --kind <kind> --title "<short title>" "<one or two sentences: what you need from the user>"
```

- `--source`: your own agent name (`claude` or `codex`).
- `--kind`: `request` (they need to do something), `question` (they need to answer or decide), `done` (finished and waiting for review), `error` (blocked by a failure).
- `--title`: 40 characters or fewer, in the user's language.
- message: specific and actionable, in the user's language. Say what to do, not only that something happened.

Example:

```bash
assistant-notify --source claude --kind question --title "Deploy target?" "Should I deploy to staging or production? Please answer in the terminal."
```

If `assistant-notify` is not on PATH, use `~/.local/bin/assistant-notify`. If the command fails because the app is not running, carry on normally. Never let a notification failure block your work.
