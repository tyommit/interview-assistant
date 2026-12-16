[Русский](../CONTRIBUTING.md) / **English** · [Home](README.en.md) · [Testing](testing.en.md) · [Security](SECURITY.en.md)

# Contributing to Interview Assistant

Choose an [issue template](https://github.com/tyommit/interview-assistant/issues/new/choose) to report a bug or suggest a feature. Include the app version, platform, architecture, executable name and the language the window was using when the problem occurred. Describe one scenario, what you expected and what happened. For a follow-up question, include the order of the turns. For a pause issue, say when you paused.

## Privacy

Issues, discussions and pull requests are public. Make up examples from scratch. Use simulated events and synthetic data for tests.

- Keep API keys, DPAPI files, personal information, meeting links and access codes private.
- Leave out audio, transcripts, screenshots and logs. Describe what you saw in your own words.
- Review all new files and commits before submitting. If a secret has already been published, revoke it with the provider immediately.
- Use the [private reporting process](SECURITY.en.md#reporting-a-security-issue) for data leaks or ways to bypass capture controls.

## Linux and macOS

The [app](../desktop/App/) and [tests](../desktop/Tests/) use .NET 10. Run `dotnet run --project desktop/Tests/DesktopTests.csproj` from the repository root. Test shared code on all platforms. [Build and run](desktop.en.md) · [Audio and window checks](testing.en.md).

## Local checks on Windows

[Application code and tests](../outputs/InterviewAssistant/src/) target Windows x64 with .NET Framework 4.8, WPF and System.Speech. Run the commands below in PowerShell 7 from the repository root.

The offline CI checks require no API key, Zoom meeting or audio hardware.

```powershell
pwsh -NoProfile -File ./scripts/check-offline.ps1
```

Before building both versions, close any instances running from your working directory. The first command creates or replaces `InterviewAssistant.exe`. The second does the same for `InterviewAssistant.en.exe`. Both files are in `outputs/InterviewAssistant/`. The third command checks the startup language of both executables without opening any windows.

```powershell
pwsh -NoProfile -File ./outputs/InterviewAssistant/build.ps1
pwsh -NoProfile -File ./outputs/InterviewAssistant/build.ps1 -Language en
pwsh -NoProfile -File ./scripts/check-builds.ps1
```

## Changes and tests

Keep each pull request focused on one task. For a bug fix, add a test that fails before the fix and passes afterwards. Choose checks that cover the area you changed.

| Area | What to check |
| --- | --- |
| Language | Check both builds and switch in both directions before starting and after stopping. The switch is disabled during a session, while paused and during the test. Startup language depends on the Windows executable, system language or launch flags. |
| Text and voice | Check labels, tips and errors in both languages. Use test doubles to verify the instructions for the question heading and answer, and the language selected for the synthetic question. |
| Questions | A short pause in speech preserves the start of a question. Follow-ups stay on topic, and a new topic does not bring back an old answer. Delivering an event twice produces one answer. |
| Pause and stop | Pausing closes both audio sources and removes the draft. Up to three recent question and answer pairs remain available after resuming. Stopping clears the history for the next session. |
| Voice repeats | The microphone starts off. A manual repeat requires a confirmed F3 release. An answer to the original question cancels a pending automatic repeat. |
| Answer length and display | Check both filters and both lengths. A length change applies to the next request. Long answers scroll, and cancelling a draft restores the last completed answer. |

In the pull request, list the commands you ran, the results and anything you could not verify. Call out changes to audio access, data sent or the number of API calls. If the app’s behavior changes, update the [Russian guide](../outputs/InterviewAssistant/Инструкция.md) and the [English guide](../outputs/InterviewAssistant/Guide.en.md). Save the documents as UTF-8 and check the links between translations.
