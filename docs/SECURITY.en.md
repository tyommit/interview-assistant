[Русский](../SECURITY.md) / **English** · [Home](README.en.md) · [User guide](../outputs/InterviewAssistant/Guide.en.md)

# Security and privacy

## Reporting a security issue

If you find a data leak or a way to bypass audio capture controls, select **Report a vulnerability** on the [Security page](https://github.com/tyommit/interview-assistant/security) to file a private report. If the button is unavailable, use Issues to ask the owner for a private contact method. Keep vulnerability details out of public discussions.

Include the app version, interface language, operating system version and architecture, expected behavior and the shortest steps to reproduce the problem with a made-up example. Leave out keys, DPAPI files, screenshots, logs, recordings, transcripts, meeting links and access codes.

## What leaves your computer

Use the assistant only where AI assistance is allowed and everyone has agreed to send audio to OpenAI. Audio capture is off when the app opens. Both language versions handle data the same way.

- **Windows key setup** sends the key in the header of a request for the model list at `api.openai.com`. The local file `work\check-status.txt` records the setup step, result or error type.
- **Start Zoom** opens a connection to OpenAI Realtime. Zoom sounds and audio from shared content can be sent along with other participants’ voices. The model filters questions by topic after receiving the audio. For follow-ups, the app can send up to three recent question summaries and answers.
- **My voice → OpenAI** starts off. In **Hold F3** mode, sending a phrase requires a confirmed key release. **Auto** can open the microphone while the app is waiting for the model’s answer. Both modes use the system microphone independently of Zoom’s mute setting.
- **Test GPT** sends synthetic speech in the selected language without connecting to a meeting or using the microphone. The API request incurs charges.

The app does not save audio recordings or transcripts to disk. [OpenAI’s data controls and policies](https://platform.openai.com/docs/guides/your-data) govern how the API handles data. Monitor [project usage](https://platform.openai.com/usage). The app has no spending cap.

To interrupt transmission, select **Pause** and wait for confirmation that capture is off. Select **Stop** to end the session. Minimizing the window or leaving the Zoom meeting may leave capture active. The assistant cannot recall data already sent.

## Key and audio sources on Linux and macOS

In the [Linux and macOS app](desktop.en.md), enter your key only in the app’s key field. It stays in memory until you close the window, including after **Stop**. Check that the clipboard no longer contains the key. The audio helper receives its mode and, for speech synthesis, the language. Its arguments contain no API key.

On Linux, selection relies on PipeWire stream metadata, which cannot authenticate an app. On macOS, the capture filter selects Zoom and requests no video output. There is no system-wide fallback if Zoom is missing. Microphone access is separate. If the key is exposed, revoke it in the [OpenAI dashboard](https://platform.openai.com/api-keys), check usage and reopen the app to enter a replacement.

## Storing and replacing a key

On Windows, the setup wizard uses DPAPI in `CurrentUser` mode. Both builds use the same file at `%LOCALAPPDATA%\InterviewAssistant\openai.dpapi` in your Windows profile. Switching languages does not require a new key. Encryption does not protect the key from programs running with your user privileges.

If someone else may have obtained your key, revoke it immediately in the [OpenAI dashboard](https://platform.openai.com/api-keys) and review usage. To replace the key, close both builds, remove the old `openai.dpapi` file from the profile folder above and run the [setup wizard](../outputs/Setup-Interview.ps1) again. The wizard creates a new file and will not overwrite an existing one. Enter the new key only in the wizard window.
