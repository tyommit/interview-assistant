[Русский](testing.md) / **English** · [Home](README.en.md) · [Architecture](architecture.en.md) · [User guide](../outputs/InterviewAssistant/Guide.en.md)

# Testing and limitations

## Linux and macOS · 1.5.0 preview

With .NET 10 SDK installed, run `dotnet run --project desktop/Tests/DesktopTests.csproj`. Tests cover event parsing, split audio samples, language switching, consent, shortcuts after focus loss, pausing and history. The UI tests use a simulated session.

[Desktop ports](../.github/workflows/desktop.yml) tests two synthetic streams in an isolated PipeWire instance on Linux and checks app filtering and audio conversion on Mac. On both Linux architectures and Intel Mac it extracts the archive and launches each language. On Linux it also reads synthesized speech. Intel Mac verifies both macOS builds’ architectures and signatures. [Apple Silicon startup](../.github/workflows/apple-silicon.yml) separately checks native ARM startup and runs the helper self-test.

Device permissions, physical keyboards, the installed Zoom client and OpenAI behavior during a real call remain unverified. [Setup and limitations](desktop.en.md).

## Windows offline checks

On Windows x64 with .NET Framework 4.8, WPF and System.Speech, open PowerShell 7 at the repository root. Close any instances running from the working directory before rebuilding.

```powershell
pwsh -NoProfile -File ./outputs/InterviewAssistant/build.ps1
pwsh -NoProfile -File ./outputs/InterviewAssistant/build.ps1 -Language en
pwsh -NoProfile -File ./scripts/check-builds.ps1
pwsh -NoProfile -File ./scripts/check-offline.ps1
```

The first two commands build `InterviewAssistant.exe` and `InterviewAssistant.en.exe`. The [build check](../scripts/check-builds.ps1) reads the `DefaultEnglish` property to verify the startup language of both executables without opening any windows.

The [offline script](../scripts/check-offline.ps1) compiles test programs in a temporary directory and runs them without an API key, audio capture or network access. The script stops if compilation or a check fails. It builds the offscreen WPF tests with each startup language as `View` and `EnglishView`. The tests inject a function that simulates key availability without accessing the key file.

On December 17, 2026, a clean checkout of `10406ad` passed 581 Windows checks, 330 DesktopTests checks and 16 Linux tests. These suites overlap. The table breaks down the Windows results. Added cases cover expired and redelivered events and F3 context. In a separate local test, both Windows voices synthesized the sample question in memory without playback or network transmission.

| Group | Turns | Session | View | EnglishView | Voice | Boundary |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Checks | 119 | 21 | 78 | 6 | 346 | 11 |

To check the translations, open each build in turn. You can verify the startup language, switch in both directions and inspect button labels and tips without connecting to Zoom or OpenAI. Close the app and reopen the same executable. The Russian build should start in Russian and the English build in English.

The [additional app test script](../outputs/InterviewAssistant/check.ps1) opens WASAPI to check audio from its own process. It is separate from the offline CI suite. Its online mode and the **Test GPT** button incur API charges.

## Historical results for Russian version 1.3.5

[Version 1.3.5 showing an answer to synthetic speech](assets/savepoint.png)

All figures below are for the Russian version of 1.3.5. They do not establish how 1.4.0 performs in either language. This report contains no measurements from paid API calls or live Zoom sessions on 1.4.0.

### Offline checks

| Suite | Coverage | Checks in 1.3.5 |
| --- | --- | ---: |
| Turns | Turn boundaries, continuations, response parsing and duplicate suppression | 119 |
| Session | State changes, gaps between audio packets and cancellation | 20 |
| View | WPF display, mode changes, drafts and pause | 63 |
| Voice | Repeats, F3 events, signal levels and automatic mode | 273 |
| Boundary | Cancellation at different stages of a session, context transfer and resource cleanup | 11 |
| **Total** | | **486** |

### Answers to synthetic speech

On December 15, 2026, a test client sent synthetic Russian speech directly to GPT Realtime 2.1. It used the **Technical only** filter, `low` reasoning effort and a 460 ms silence threshold for end-of-speech detection. The text events were replayed in the final 1.3.5 window. The test used no physical microphone, Zoom meeting or audio from real participants.

| Result from one run | Standard answer | Extended answer |
| --- | ---: | ---: |
| Fully correct answers | 21 of 25 | 6 of 7 |
| Partially correct answers | 4 of 25 | 1 of 7 |
| Fully correct follow-ups within those answers | 10 of 10 | 2 of 2 |
| Nontechnical turns with no suggestion | 3 of 3 | 1 of 1 |
| Median time until first text was ready to display | 2.172 s | 2.233 s |
| 95th percentile time until first text was ready to display | 3.653 s | 2.498 s |
| First text ready within 2 seconds | 2 of 25 | 0 of 7 |
| Median time to a completed answer | 2.950 s | 3.763 s |

Reviewers evaluated the meaning of both the heading and the answer. For example, the model proposed a window function for a running total but did not specify how to order rows with the same date. That answer received partial credit. The extended run repeated a subset of the standard questions with separate history. The sample is too small to establish which mode is more accurate.

Timing started when the test client submitted the last block containing active speech. The first text was considered ready at the first event the window would display when replaying the stream. Each block contained 40 ms of audio. The median of the per-utterance average delivery intervals was about 49 ms. The test did not measure when pixels appeared on screen during a live call. Most answers missed the two-second target in this run.

## Stability check on December 17, 2026

The [regression tests](../outputs/InterviewAssistant/src/RepeatChecks.cs) use synthetic events and controlled clocks. In a scenario with a three-second delay before server confirmation, the same sound no longer triggers a second microphone upload. A separate simulated session returned 900 final answers to 900 questions. The harness processed an hour of synthetic audio in 29 seconds, so this does not establish stability during an hour-long call. No OpenAI requests were made.

## What can go wrong

- **A repeat between parts of a question.** Holding F3 from a previous topic now preserves the beginning of the new question until its original deadline. Switching to **All questions** drops the fragment. Repeat the entire question if the topics get mixed up.
- **Auto mode and noise.** Background noise or closely spaced turns can make it hard to associate a late event with the right question. Choose Hold F3 for manual control of each repeat.
- **A delayed speech start event.** When an earlier answer is visible and the server has yet to confirm a new turn, F3 can associate the repeat with the earlier topic. Name the subject explicitly.
- **Formatting.** The first line may lose its indentation if an answer begins with code. Two answers with different introductions can look identical after display processing and still count as two answers.
- **An older answer stays visible.** If a turn is unclear or skipped, the last answer may remain on screen. Check the status line.

The frequency of these cases during calls is unknown. Offline tests cannot establish speech recognition quality, model availability, physical key handling or desktop Zoom audio capture on a particular computer.
