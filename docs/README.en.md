<div align="center">

<img src="assets/cover.svg" width="100%" alt="Interview Assistant · Zoom + Realtime">

# Interview Assistant

**Russian-language prompts for technical interview practice in Zoom Workplace on Windows.**

[Русский](../README.md) · [Windows CI](https://github.com/tyommit/interview-assistant/actions/workflows/windows.yml) · [Test results (RU)](testing.md) · [Privacy (RU)](../SECURITY.md)

</div>

Ask a practice partner to pose a technical question. The desktop app listens to audio played by Zoom and streams a short answer into a floating WPF window. Follow-up questions can use up to three recent question summaries and answers. The interface and prompts are in Russian.

> [!IMPORTANT]
> Use this only where AI assistance is allowed and everyone has agreed to send audio to OpenAI. The API is billed separately. Audio may incur charges even if the model decides to skip the question. The app has no spending cap.

![Interview Assistant showing a synthetic follow-up about SQL savepoints](assets/savepoint.png)

## Build and run

Use Windows x64 with .NET Framework 4.8, WPF, System.Speech and process loopback support. You need the desktop Zoom client and an OpenAI API project with Realtime access. From PowerShell, run the following commands.

```powershell
git clone https://github.com/tyommit/interview-assistant.git
Set-Location interview-assistant
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\outputs\InterviewAssistant\build.ps1
powershell.exe -NoProfile -STA -ExecutionPolicy RemoteSigned -File .\outputs\Setup-Interview.ps1
.\outputs\InterviewAssistant\InterviewAssistant.exe
```

Enter your key in the setup window. The script checks the model list and saves the key with Windows DPAPI for the current user. It will not overwrite an existing key. You only need the final command for subsequent launches.

Join a practice meeting with computer audio, click **Начать Zoom** and wait for **Слушаю Zoom**. The optional microphone starts off. If enabled, it operates independently of Zoom mute. Press **F2** to pause or resume, then **Стоп** to end the session and clear its context. The app does not write recordings or transcripts to disk.

## Verification

Run `pwsh -NoProfile -File .\scripts\check-offline.ps1` in PowerShell 7 for the offline suite. No key, meeting or audio hardware is required. Version 1.3.5 has been evaluated with synthetic speech. Live Zoom behavior for this version remains unverified.

## License

No open-source license has been granted.
