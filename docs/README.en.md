<div align="center">

[Русский](../README.md) &nbsp; / &nbsp; **English**

<img src="assets/cover.svg" width="100%" alt="Interview Assistant · Zoom + Realtime">

# Interview Assistant

**Practice technical interviews in Zoom with live prompts in English or Russian.**

[![Windows CI](https://github.com/tyommit/interview-assistant/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/tyommit/interview-assistant/actions/workflows/windows.yml)
[![Linux + macOS builds](https://github.com/tyommit/interview-assistant/actions/workflows/desktop.yml/badge.svg?branch=main)](https://github.com/tyommit/interview-assistant/actions/workflows/desktop.yml)
[![Apple Silicon startup](https://github.com/tyommit/interview-assistant/actions/workflows/apple-silicon.yml/badge.svg?branch=main)](https://github.com/tyommit/interview-assistant/actions/workflows/apple-silicon.yml)
![Windows x64](https://img.shields.io/badge/Windows-1.4.0-3578bd)
![Linux + macOS](https://img.shields.io/badge/Linux_%C2%B7_macOS-1.5.0_preview-55d6b6)

[Windows](#quick-start) · [Linux and macOS](desktop.en.md) · [Switch languages](#switch-languages) · [User guide](../outputs/InterviewAssistant/Guide.en.md) · [Testing](testing.en.md) · [Architecture](architecture.en.md)

</div>

Join a Zoom meeting with a practice partner and try answering their questions in your own words. Interview Assistant summarizes each question and streams a suggested answer into a window above the meeting. It never posts replies to Zoom.

> [!IMPORTANT]
> Use this only where AI assistance is allowed and everyone has agreed to send audio to OpenAI. API usage costs money. Even speech that the **Technical only** filter skips can incur charges.

## Choose a platform

| Platform | Build | Requirements |
| --- | --- | --- |
| [Windows x64](#quick-start) | 1.4.0 · EXE | .NET Framework 4.8. Your key is stored in your Windows profile. |
| [Linux x64 and ARM64](desktop.en.md#linux) | 1.5.0 preview · TAR.GZ | PipeWire, X11 or XWayland and a compatible Zoom desktop client. |
| [macOS · Apple Silicon and Intel](desktop.en.md#macos) | 1.5.0 preview · ZIP | macOS 15 or later. Allow system audio capture. |

The [Linux and macOS guide](desktop.en.md) covers setup, permissions and building from source. Each preview includes both languages. Enter your key when you launch the app. F2 and F3 work while the assistant window is active. Live meeting behavior is still unverified.

## See it in action

Your partner asks why you would use a savepoint in a database transaction. Then they ask, “Do the earlier changes survive?” The assistant uses recent context so you can continue without restating the topic.

<p align="center">
  <img src="assets/savepoint-en.png" width="800" alt="Interview Assistant 1.4.0 showing a savepoint example. The language switch is next to Always on top.">
  <br>
  <sub>The actual app window with a sample answer. No meeting or microphone was active.</sub>
</p>

| During practice | What to do |
| --- | --- |
| Get a short answer | Keep **Standard answer** selected. The target is 3–4 sentences, up to 70 words. |
| Explore an example | Select **Extended answer** before the next question for 5–7 sentences, up to 130 words. |
| Repeat a missed question | Select **Hold F3**, hold <kbd>F3</kbd> while speaking and release the key to send your voice. |
| Take a break | Press <kbd>F2</kbd> and wait for **Paused**. Press again to resume with recent context. |
| End the session | Select **Stop** or press <kbd>Esc</kbd> with the assistant in focus to clear the session history. |

## Switch languages

Click **Русский** or **English** in the title bar before starting or after clicking **Stop**. This changes the interface, the language requested for future question summaries and answers, and the voice used by **Test GPT**. Previously displayed answers stay in their original language. The switch is disabled during a session, while paused and during a test.

On Linux and macOS, pass `--ru` or `--en` at launch. On Windows, the executable sets the initial language.

| Startup language | Executable | Build command from the app folder |
| --- | --- | --- |
| English | `InterviewAssistant.en.exe` | `.\build.ps1 -Language en` |
| [Русский](../README.md) | `InterviewAssistant.exe` | `.\build.ps1` |

On Windows, you only need one build. Both support both languages and share the same key in your Windows profile. Each app starts in its default language when reopened.

## Quick start

Use **Windows x64** with .NET Framework 4.8, WPF and System.Speech. You need the Zoom Workplace desktop client and an OpenAI API project with Realtime access. The app uses the system C# compiler. Browser meetings are unsupported.

### 1. Build the English app

Open PowerShell in your projects folder. If you do not have Git, [download the source ZIP](https://github.com/tyommit/interview-assistant/archive/refs/heads/main.zip), extract it, open PowerShell in the folder containing the root README and run only the last command.

```powershell
git clone https://github.com/tyommit/interview-assistant.git
Set-Location interview-assistant
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\outputs\InterviewAssistant\build.ps1 -Language en
```

`RemoteSigned` applies to this PowerShell process only. If Windows blocks scripts extracted from a downloaded ZIP, use `git clone`. Follow your organization's policies on managed devices.

### 2. Set up your key once

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy RemoteSigned -File .\outputs\Setup-Interview.ps1 -Language en
```

Paste your [API key](https://platform.openai.com/api-keys) into the setup window and click **Verify and save**. Setup needs Models Read permission to check the model list. It uses Windows DPAPI to encrypt the key for the current user and will not overwrite an existing file. [Key storage and privacy](SECURITY.en.md).

### 3. Start the app

```powershell
.\outputs\InterviewAssistant\InterviewAssistant.en.exe
```

Audio capture is off when the app opens. **Test GPT** sends one billable synthetic question without using Zoom or the microphone. It needs a Windows voice for the selected language.

For a practice session, join computer audio in Zoom, click **Start Zoom** and wait for **Listening to Zoom**. Leave **My voice → OpenAI** set to **Off** unless you want the assistant to use your microphone. The assistant’s microphone works independently of Zoom mute.

> [!TIP]
> If the answer stays the same, check the status at the bottom. The previous answer can remain visible when a question is skipped. [Troubleshoot audio and connection issues](../outputs/InterviewAssistant/Guide.en.md#testing-and-troubleshooting).

## What has been tested

Offline checks cover both builds, the language switch, the WPF window and simulated Realtime requests. We have not measured live Zoom accuracy or latency in either language for 1.4.0. The historical measurements are for the Russian version of 1.3.5.

[Methods, limits and known issues](testing.en.md) · [Changelog](CHANGELOG.en.md)

## Development

The [Linux and macOS app](../desktop/App/) and [its tests](../desktop/Tests/) use .NET 10. Run `dotnet run --project desktop/Tests/DesktopTests.csproj` from the repository root.

Run the Windows offline suite with PowerShell 7. It requires no API key, audio device or Zoom meeting.

```powershell
pwsh -NoProfile -File .\scripts\check-offline.ps1
```

[Source and tests](../outputs/InterviewAssistant/src/) · [Architecture](architecture.en.md) · [Contributing](CONTRIBUTING.en.md) · [Report an issue](https://github.com/tyommit/interview-assistant/issues/new/choose)

## License

No open-source license has been granted.
