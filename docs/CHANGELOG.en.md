[Русский](../CHANGELOG.md) / **English** · [Home](README.en.md)

# Changelog

## Unreleased · tested December 17, 2026

- In Auto mode, late speech confirmation after silence no longer opens a second repeat. The client rechecks whether a repeat is still current before requesting an answer.
- Holding F3 from an earlier topic preserves an interrupted Zoom question for its continuation. Replay protection now remembers the last 2,048 audio IDs.
- Linux discards audio available in the pipe before source confirmation. Linux and macOS show more accurate feedback on microphone startup timeout and test cancellation.
- Packaging and [native Apple Silicon startup](../.github/workflows/apple-silicon.yml) run independently. [Test conditions](testing.en.md).

## 1.5.0 preview · Linux and macOS

- [New x64 and ARM64 apps](desktop.en.md) share answer logic with Windows. Startup language follows your system or the `--ru` and `--en` flags.
- Zoom audio selection via PipeWire or ScreenCaptureKit, independent microphone controls, an in-memory key and a consent check before starting.
- The [build workflow](../.github/workflows/desktop.yml) tests and packages each architecture. Windows stays at 1.4.0.

## 1.4.0 · December 16, 2026

- Added an [English build](README.en.md). Both builds let you switch the interface and future answers between English and Russian before a session or after **Stop**.
- English mode requests English question summaries and answers, including follow-ups and voice repeats. **Test GPT** uses an English sample question and a matching Windows voice.
- The setup wizard opens in English or Russian. Switching languages keeps the key field masked and preserves what you typed.
- CI builds both versions and checks their startup languages. [How we test](testing.en.md).

## 1.3.5 · December 15, 2026

- Updated handling of short follow-ups and questions covering several topics. F3 repeats include a hint about the original topic while it remains in recent history.
- The window hides two common Russian introductions if an answer follows.
- Expanded tests for repeats and streaming text. [Results and limitations](testing.en.md).

## 1.3.4

- Introduced two answer lengths. Standard requests 3–4 sentences. Extended requests 5–7 sentences with an example or important exception. The change applies to the next request.

## 1.3.3

- Restored the main model’s standard reasoning level of `low`.
- During send delays the client groups up to three ready audio blocks. A single block is sent immediately.

## 1.3

- Added optional voice repeats using the Windows microphone. Select **Hold F3** or **Auto**. The microphone is off by default.
