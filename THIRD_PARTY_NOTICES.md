# Third-party notices

Agent Assistant is licensed under the GNU General Public License v3.0 or later (see `LICENSE`).
It includes or is derived from the components below, all under licenses compatible with GPL-3.0.

## vivify: `.acs` format parsing and image decompression

The ACS file parsing and the image decompression (bit-stream LZ77) in `src/AgentAssistant/AcsFile.cs` are a C# port
of the `packages/acs` TypeScript code of the vivify project. The playback rules in `src/AgentAssistant/AcsCharacter.cs`
(probabilistic branches, exit branches, ignoring trailing empty frames) follow vivify's
`packages/core/src/playback.ts`.

- https://github.com/kbennett2000/vivify

```
MIT License

Copyright (c) 2026 Kris Bennett

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

---
This project does not bundle or distribute Microsoft Agent character files
(.acs), the Microsoft Speech API 4 runtime, or the Lernout & Hauspie TruVoice
engine. Those components are the property of their respective owners. See
docs/legal-and-assets.md for how to obtain them for personal use.
```

## Avalonia: UI framework

- https://github.com/AvaloniaUI/Avalonia (MIT License, Copyright (c) AvaloniaUI OÜ).
  Release builds include Avalonia and its dependencies (SkiaSharp, HarfBuzzSharp and others, MIT).

## Microsoft Agent characters

This repository contains no Microsoft Agent or Office Assistant character files (`.acs`), and no images or sounds
extracted from them. Clippy (Clippit), Merlin, Genie, Peedy, Robby, Rover and the other characters and their names
belong to Microsoft and their respective owners. The app only reads files that users supply on their own machines.
