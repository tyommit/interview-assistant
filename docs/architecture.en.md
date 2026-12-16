[Русский](architecture.md) / **English** · [Home](README.en.md) · [Testing](testing.en.md) · [Privacy](SECURITY.en.md)

# How Interview Assistant works

## Shared code and platforms

[Linux and macOS](desktop.en.md) use an [Avalonia window](../desktop/App/Ui/) on .NET 10. Both compile Audio, Realtime, Session, VoiceRepeat and Language from the [shared C# folder](../outputs/InterviewAssistant/src/). The `PORTABLE_DESKTOP` symbol separates platform dependencies. [DesktopController](../desktop/App/DesktopController.cs) handles connections and pauses, rejects stale events and clears history on stop.

[NativeAudio](../desktop/App/Core/NativeAudio.cs) starts a separate process per source. On Linux the [Python helper](../desktop/native/linux/) connects the selected PipeWire stream to a private input. On macOS the [Swift helper](../desktop/native/macos/) uses ScreenCaptureKit for Zoom and AVFoundation for the independent microphone. Once the helper reports readiness, the app reads 24 kHz mono PCM16LE from the output pipe. The test question uses speech synthesis without opening either capture source.

## Windows client

The rest of this page covers Windows. The app runs as a single process. The system C# compiler packages the WPF window, session logic and Realtime client in one executable, with XAML embedded as a resource. The app has no backend of its own and no conversation database.

## Language in version 1.4.0

By default, the [build script](../outputs/InterviewAssistant/build.ps1) creates `InterviewAssistant.exe`, which starts in Russian. With `-Language en`, it creates `InterviewAssistant.en.exe`, which starts in English. Both builds support both languages.

Before starting a session or after selecting **Stop**, use **English** or **Русский** to change the interface language and the language requested for question headings and answers. **Test GPT** uses the corresponding sample question and Windows voice. The switch is disabled during a session, while paused and during a test. Relaunching restores the build’s default language. The setup wizard has its own language switch and uses one key file for both builds.

## Data flow

```mermaid
flowchart LR
    Z["Zoom.exe and child processes"] --> A["WASAPI"]
    A --> G["Silence filter"]
    G --> R["Realtime client"]
    M["Windows microphone"] -.-> V["Hold F3 or Auto"]
    V -.-> R
    R -->|PCM and context| O["OpenAI Realtime"]
    O -->|Events and text| R
    R --> W["WPF window"]
```

## How a question becomes an answer

1. **Start Zoom** selects the desktop client’s processes in the current Windows session. The app captures 16-bit mono PCM at 24 kHz. If multiple sources are available, it may select the louder signal.
2. The app shortens long stretches of digital silence. If Zoom stops producing packets after speech, the app adds a short stretch of silence to help the server detect the end of the turn. The queue holds 60 blocks of 40 ms each. The client sends up to three available blocks per write without waiting for more.
3. Audio travels to OpenAI over a WebSocket. The server detects speech boundaries. Once the audio item is confirmed, the client requests a response with instructions for the selected language, filter and length. The model decides whether to answer and writes the question heading.
4. In **Technical only** mode, the client can keep the beginning of an unfinished question and include it with the next turn. Microphone repeats are sent separately. For follow-ups, the client includes up to three recent pairs of completed question headings and answers.
5. The window displays the answer as it arrives. Cancelling a draft restores the last completed answer. Changing the answer length takes effect on the next request.

## Session lifecycle

| Action | Audio and connection | Context |
| --- | --- | --- |
| Open the app | Capture is off | History is empty |
| Start Zoom | Connects to Realtime and captures Zoom audio | Completed answers enter history |
| Pause | Closes both audio sources and the connection | Completed answers stay in memory |
| Resume | Opens a new connection. Audio from the pause is never replayed | Recent history is available for follow-ups |
| Stop | Ends capture and returns the microphone mode to **Off** | Clears history. Use **Clear** to remove the visible answer |

## Code map

| File | Responsibility |
| --- | --- |
| [Main.cs](../outputs/InterviewAssistant/src/Main.cs) and [Window.xaml](../outputs/InterviewAssistant/src/Window.xaml) | Window layout, controls, status, answer display and reconnection |
| [Language.cs](../outputs/InterviewAssistant/src/Language.cs) | WPF language switching and translated messages |
| [Audio.cs](../outputs/InterviewAssistant/src/Audio.cs) | Process selection, WASAPI capture and audio block processing |
| [Session.cs](../outputs/InterviewAssistant/src/Session.cs) | Session lifecycle, silence padding and synthesis of the test question |
| [Realtime.cs](../outputs/InterviewAssistant/src/Realtime.cs) | Key access, WebSocket, history, model requests and event handling |
| [VoiceRepeat.cs](../outputs/InterviewAssistant/src/VoiceRepeat.cs) | Repeat controls, microphone modes and F3 handling |
| [Setup-Interview.ps1](../outputs/Setup-Interview.ps1) | Initial key check and storage in the Windows profile |
