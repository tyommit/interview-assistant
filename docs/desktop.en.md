[Русский](desktop.md) / **English** · [Home](README.en.md)

# Interview Assistant for Linux and macOS

**1.5.0-preview** summarizes your practice partner’s Zoom question and streams a suggested answer in English or Russian. It never posts replies to Zoom. Live calls with these builds remain unverified.

> [!IMPORTANT]
> Use the assistant only where AI is allowed and everyone agrees to send audio to OpenAI. API charges apply even when the filter skips a question without displaying an answer.

## Get a build

Open [Desktop ports in GitHub Actions](https://github.com/tyommit/interview-assistant/actions/workflows/desktop.yml). Select a successful manual run (`workflow_dispatch`). If you have permission, you can start one with **Run workflow**. Download your platform’s build under **Artifacts**. If GitHub wraps the archive in another ZIP, extract the outer ZIP first. Artifacts are kept for one day. There is no separate GitHub Release.

| System | Archive |
|---|---|
| Linux x64 | `InterviewAssistant-1.5.0-preview-linux-x64.tar.gz` |
| Linux ARM64 | `InterviewAssistant-1.5.0-preview-linux-arm64.tar.gz` |
| macOS 15 or later, Apple Silicon | `InterviewAssistant-1.5.0-preview-osx-arm64.zip` |
| macOS 15 or later, Intel | `InterviewAssistant-1.5.0-preview-osx-x64.zip` |

The artifact name includes the platform, for example `InterviewAssistant-linux-x64`. A checksum file accompanies each archive. Before extracting the app, run `sha256sum -c InterviewAssistant-1.5.0-preview-linux-x64.tar.gz.sha256` on Linux or `shasum -a 256 -c InterviewAssistant-1.5.0-preview-osx-arm64.zip.sha256` on macOS, substituting your filename. Do not run the app if the checksum fails.

Each archive includes the .NET runtime and both languages. The app starts in Russian on Russian-language systems and English elsewhere. Use `--en` or `--ru` to override the default. You can also switch languages in the window before starting a session or after stopping it.

For Apple Silicon, download `InterviewAssistant-osx-arm64-cross` from **Desktop ports**. An Intel Mac builds this archive and verifies the architecture and signature after extraction. The separate [Apple Silicon startup](https://github.com/tyommit/interview-assistant/actions/workflows/apple-silicon.yml) workflow builds on ARM, tests the audio helper and opens the app in both languages. A successful manual run saves `InterviewAssistant-osx-arm64`. Check that both runs refer to the same commit.

## Linux

These instructions assume Ubuntu Desktop 24.04 with a working PipeWire session and X11 or XWayland. Install Python 3, the PipeWire tools, the test speech synthesizer and Avalonia’s desktop libraries. Run these commands from the folder containing the x64 archive. For ARM64, replace `linux-x64` with `linux-arm64`.

```bash
sudo apt update
sudo apt install python3 pipewire-bin espeak-ng libx11-6 libxext6 libxrandr2 libxi6 libxcursor1 libice6 libsm6 libfontconfig1 libfreetype6
tar -xzf InterviewAssistant-1.5.0-preview-linux-x64.tar.gz
./InterviewAssistant/InterviewAssistant --en
```

Run the assistant as your regular desktop user. Keep the whole folder together, including `ia-audio.py`. Calls require a compatible Zoom desktop client that exposes a PipeWire playback stream from the `zoom` process. Check client availability for your architecture, particularly on ARM64. If the stream is missing, join meeting audio and restart the assistant session. There is no fallback to capturing all system audio.

For voice repeats, set a physical microphone (ALSA or Bluetooth) as your system’s default input. Virtual sources and output monitors are unsupported.

## macOS

Extract the ZIP and open **Interview Assistant.app**. The app has an ad hoc signature and has not been notarized by Apple. macOS may block it. If you cannot verify the download’s origin, build from source. To select a language in Terminal, quit the app and run this command from the folder containing it.

```bash
open "Interview Assistant.app" --args --en
```

When you first connect to Zoom, allow screen and system audio recording in **System Settings → Privacy & Security**. ScreenCaptureKit supplies only audio from the Zoom app (`us.zoom.xos`), without video. Allow microphone access separately if you use voice repeats. Quit and reopen the assistant if macOS asks you to. The synthetic test requires a system voice in the selected language.

## First session

<img src="assets/desktop-en.png" width="800" alt="The assistant before key entry, with the microphone off.">

1. Choose a language and model. Paste an OpenAI API key with Realtime access and check the consent box. The key stays in memory until you close the window.
2. Optionally select **Test GPT**. This paid request sends a synthetic question to check the model connection without capturing Zoom or microphone audio.
3. Join a meeting and connect to audio in the Zoom desktop app. The web client is unsupported. Select **Start Zoom** in the assistant, wait for the connection and ask your partner to pause after their question.
4. Choose the answer length and switch between **Technical only** and **All questions**. You can pin the window above others and resize the answer text.

**Shortcuts require focus in the assistant window, outside the key field.** F2 pauses or resumes the session. Esc stops it. If your keyboard maps function keys to system controls, try holding Fn with the function key.

Under **My voice → OpenAI**, leave **Off** selected for Zoom audio only. To repeat a question manually, select **Hold F3**. Once connected, hold F3, wait for the prompt to speak, repeat the question, pause briefly and release to send. Switching windows while recording cancels the repeat. **Auto** can send one phrase after a question even when you are muted in Zoom.

If you switch windows while holding F2, release F2 in the assistant before pressing it again to resume. You can also click **Resume**. A delayed F3 release can cancel a repeat. The app excludes the last 125 ms of manual capture to reduce the risk of sending speech after key release.

## Build from source

Install the .NET 10 SDK. Run the commands from the repository root on the target system. For Linux, use `linux-x64` or `linux-arm64`.

```bash
dotnet publish desktop/App/InterviewAssistant.csproj -c Release -r linux-x64 --self-contained true -o out/InterviewAssistant
./out/InterviewAssistant/InterviewAssistant --en
```

On macOS, you also need Swift and the macOS SDK from Xcode with command line tools. This example targets Apple Silicon. For Intel, replace `osx-arm64` with `osx-x64` and pass `x86_64` instead of `arm64` to `build.sh`. Choose a fresh `.app` path outside the `publish` directory for each build.

```bash
dotnet publish desktop/App/InterviewAssistant.csproj -c Release -r osx-arm64 --self-contained true -o out/publish
bash desktop/native/macos/build.sh out/ia-audio arm64
bash desktop/native/macos/bundle.sh out/publish out/ia-audio "out/Interview Assistant.app"
open "out/Interview Assistant.app" --args --en
```
