# ALCT Client

C# .NET 8 WPF overlay for real-time game translation (WPF-UI 3.1, xUnit in `Tests/`).
- **Chat**: hotkey → screen capture → on-device OCR → translation → overlay
- **Voice**: Windows Live Captions → UI Automation polling (`CaptionMonitorService`) → translation → subtitle overlay
- **Voice (auto-detect, opt-in)**: PC sound (`LoopbackCapture`) → Gemini transcription (`LiveTranscriber`) → same `CaptionMonitorService` splitter → per-sentence language guess → Gemini Live → subtitle overlay
- **Input**: user copies text in their own language → hotkey → translate → result written back to clipboard (user pastes manually; no auto-paste)

## Layout
- `src/MainWindow.{Caption,Hotkeys,Onboarding,Overlays,Settings}.cs` — partial classes per concern
- `src/Core/` services, `src/Core/Translation/` engines (DeepL/Gemini/MyMemory/Langbly + glossary), `src/Views/{Modals,Overlays,Windows}/`
- `Views/Overlays/` is for overlay Windows only; reusable UserControls go to `Utils/`
- `GlobalUsings.cs`: ambiguous type references use aliases, never inline FQN
- User data in `%APPDATA%\ALCT\`: appsettings.json (API keys DPAPI-encrypted; MyMemory email stored plaintext — not a bug), usersettings.json, glossary cache, alct.log
- `BuildConstants.cs`: SERVER_URL placeholder (GitHub Pages base for glossary/version.json) replaced by CI at build

## Gotchas (not obvious from code)
- `TranslationEngineFactory.Create()` wraps every engine in `GlossaryTranslationDecorator`; two engine slots: voice vs text
- `TranslationCoordinator` owns all translation state (per-engine credentials, voice/text engine selection + service instances, voice quota block); MainWindow/Settings/Onboarding mutate it via `UpdateCredential`/`SetVoiceEngine`/`SetTextEngine`, never raw fields
- MyMemory deletes inline Korean from responses — `<x>` segments are split out, preserved, reassembled
- Glossary terms must match what STT/OCR actually outputs (check `[Glossary]` log lines), not pronunciation
- Glossary load priority: GitHub Pages `/glossary.json` → `%APPDATA%` cache → embedded resource (rebuild needed after editing `assets/glossary_data.json`)
- Live Captions restart watched via WMI — `Process.EnableRaisingEvents`/`WaitForExitAsync` do NOT work for UWP
- No synthetic input anywhere (no `SendInput`/auto-paste) — anti-cheat constraint. Input translation only reads the clipboard and writes the result back; the user does all copy/paste with real keypresses. UIA can't read game-rendered (DirectX) text, so clipboard is the only viable path — don't reintroduce SendInput. `ClipboardHelper` (Utils) wraps STA clipboard read/write with retry on `ExternalException`.
- `CaptionService` is the only place that starts/stops/switches the two voice sources; change settings, then call `MainWindow.SyncCaptionsAsync()`. Never start a source directly
- Auto-detect sends all PC sound to Google: it must stay off by default and only turn on through `AutoDetectConsentModal`. If what is sent changes, update that modal, `PRIVACY.md` and both READMEs. Never log transcribed text or the socket URL (it contains the API key)
- `LiveTranscriber` counts time in 100ms chunks and handles everything on one loop; its constants come from experiments with real recordings, so re-check with 2+ minutes of audio after changing them
- Server connection errors are silent by design (no overlay)
- Running app locks the exe — builds fail with MSB3026/3027 until it's closed
- Tests inject `HttpClient` via `internal` constructors

## Code Style
camelCase variables, UPPER_SNAKE_CASE constants, one function = one responsibility, prefer LINQ.
Log messages (`Logger.Info`/`Logger.Error`) are always English.
UI strings live in `src/Locales/Strings.{ko,en,ja,zh}.xaml` — use `{DynamicResource Key}` in XAML and `L.T("Key")` in code, and change all four languages together (`Tests/LocalizationTests.cs` checks keys and placeholders). Korean uses 해요체. Code-built text must be rebuilt on `L.LocaleChanged`.
