[Русский](Инструкция.md) / **English** · [Home](../../docs/README.en.md) · [Testing](../../docs/testing.en.md) · [Privacy](../../docs/SECURITY.en.md)

# Interview Assistant 1.4.0

Use the assistant only where AI assistance is allowed and everyone has agreed to send audio to OpenAI. Audio capture is off when the app opens. Listening to a meeting and running **Test GPT** incur API charges.

## First launch and language selection

1. If you have not set up a key yet, open PowerShell at the repository root and run the [setup wizard](../Setup-Interview.ps1) with the command below. Omit `-Language en` to open it in Russian. You can also switch languages in the upper-right corner of the wizard.

   ```powershell
   powershell.exe -NoProfile -STA -ExecutionPolicy RemoteSigned -File .\outputs\Setup-Interview.ps1 -Language en
   ```

2. Paste your OpenAI project key into the wizard and select **Verify and save**. The wizard requests the model list without sending audio. This check requires Models Read permission. The app also needs access to Realtime. Once the key is saved, select **Done**. Both builds use the same key in your Windows profile.
3. Launch one instance of the app from `outputs/InterviewAssistant/`. On each launch, `InterviewAssistant.en.exe` opens in English and `InterviewAssistant.exe` in Russian. If you do not have an executable yet, [build the app](#building-and-testing).

The **Русский** or **English** button in the top bar shows the language you can switch to. Switch before starting a session or after selecting **Stop**. The button is disabled while listening, while paused and during a test. The selection changes the interface, the language requested for new question headings and answers, and the sample question and Windows voice used for the test. An answer already on screen stays in its original language.

## During a meeting

1. Open Zoom Workplace for Windows, join a meeting and connect to audio. Select **Start Zoom** once. Wait for **Listening to Zoom**.
2. A short summary of the question appears at the top. GPT’s answer appears below as it arrives. Leave the assistant running between questions. In **Technical only** mode, it tries to skip logistics, small talk, greetings and HR questions. The filter runs at OpenAI, so speech on any topic can be sent to the API and incur charges while the assistant is listening.
3. To stop sending audio temporarily, select **Pause** or press **F2**. Wait for **Paused** and **Capture off**. Pausing closes both audio streams and the connection. The last completed answer stays on screen. Processing of previously sent audio may continue.
4. Select **Resume** or press **F2** again. Wait for **Listening to Zoom**. Reconnecting takes a few seconds. Audio from the gap is not buffered for later transmission. For follow-ups, the assistant can send up to three recent pairs of completed question headings and answers from the meeting.
5. At the end of the meeting, select **Stop** or press **Esc** with the assistant window focused. This clears the conversation history. Select **Clear** to remove the visible answer. Leaving a meeting can leave Zoom processes running. Always stop the assistant manually.

**F2** also works while Zoom has focus if Windows lets the assistant register the shortcut. If the F2 label disappears when you start, use the button or press F2 in the assistant window. The pause button is visible but disabled before you start. Minimizing the window or muting yourself in Zoom does not stop the assistant.

## Filter and answer length

**Question filter.** The app starts in **Technical only** mode. To try a wider range of questions, click that button above the answer to switch to **All questions**. You can change the filter during a call.

**Answer length.** The button next to the filter shows the current setting. Click it to switch.

- **Standard answer** is the default. The assistant asks for 3–4 sentences of up to 70 words in total.
- **Extended answer** asks for 5–7 sentences of up to 130 words in total, with an example or an important exception. The full answer may take longer and cost more.

The new length applies to the next request, including a repeat with F3. Switching does not submit a new request or change an answer in progress. The setting survives a pause or stop until you close the app. Lengths are guidelines for the model. Both modes ask for conversational answers that explain only the conditions that matter. When asked about unfamiliar work, the model may offer a hypothetical example. Check any claims about your experience against your actual work.

Repeating a question verbatim with F3 after an answer appears may be treated as a duplicate. For more detail, select **Extended answer** and ask a follow-up such as “Can you show me how an INNER JOIN works with customers and orders?”

The window hides the opening phrases “Direct answer”, “I would say” and “I'd say” when a colon and whitespace separate them from the answer. The Russian equivalents are “Прямой ответ” and “Я бы сказал так”. Capitalization is preserved. If an answer begins with code, its first line may lose its indentation.

## If the assistant misses a question

**My voice → OpenAI** defaults to **Off**, so the assistant listens only to Zoom. To repeat a question, allow microphone access in Windows. The assistant uses the default Windows microphone independently of the microphone selection and mute setting in Zoom. The assistant does not change Zoom settings. If you are unmuted in Zoom, participants may hear your repeat too.

**Hold F3** lets you decide when to send each phrase.

1. Select **Hold F3**, start listening and wait for **Listening to Zoom**. You can also choose this mode during a call.
2. Hold down **F3**. When **Speak, then release F3** appears, repeat the question in your own words or begin an answer. For example, “The difference between INNER JOIN and a plain JOIN is…” You do not need to sound like you are asking a question.
3. Release the key to send one phrase to OpenAI. Keep it under eight seconds. The assistant filters out silence and very short sounds. If the status says **F3 only in this window**, bring the assistant window to the front and keep it focused until you release F3.

Press F3 on its own. Pressing Shift, Ctrl, Alt or the Windows key while holding F3 cancels the phrase. If Windows does not confirm the key release, the assistant discards the phrase. If an upload is in progress, wait for it to finish and press F3 again. When global F3 is enabled, the assistant receives system keyboard events. While F3 is held, it checks for release and modifier keys. It does not save or transmit typed text.

**Auto** lets you speak without holding a key. Wait for **Listening for one repeat**. After a recent Zoom turn, the assistant may open the microphone while waiting for GPT to decide whether to answer. It listens for up to eight seconds, including time spent waiting for you to speak. A pause of about 0.64 seconds ends the phrase. Use F3 if you need longer pauses.

If the original question gets an answer, the assistant discards the pending automatic repeat. A missed or unfinished turn allows one attempt within 15 seconds of the end of that turn. If the server detects no speech, the assistant uses the Zoom audio level as a fallback. Noise can trigger it. If there is no signal at all, use F3. Wear headphones to keep the other speaker’s voice out of your microphone.

In **Auto** mode, a filter reduces some 50 Hz and 60 Hz hum and isolated clicks. Other noise and nearby speech may still be sent for classification. The model decides whether to answer after receiving the audio. The app filters out some exact duplicates locally. The model may skip a paraphrase or treat it as a new question. Check the suggestions.

**Off** cancels the current microphone capture and keeps listening to Zoom. **F2** pauses both sources and retains the selected mode for when you resume. **Stop** resets the mode to **Off**. You cannot recall data already sent.

## Short follow-ups

With either filter, a follow-up should ask about a new aspect of the topic. If you start holding F3 on one topic and the speaker moves to another, the assistant marks the original answer in the history as long as it is among the last three. Naming the subject in your repeat takes precedence. If the question is skipped or unclear, the previous answer may stay on screen. Check the status at the bottom of the window.

The assistant sends the model up to three recent pairs of question headings and answers. The model writes the headings. For a short follow-up with a pronoun, the assistant asks the model to check the most recent topic first. If the answer is off topic or the status says **The question is unclear**, hold F3 and name the subject explicitly. For example, “Do I need to change the CNAME when the target’s IP address changes?” Between unrelated conversations, select **Stop** and start a new session.

GPT Realtime 2.1 uses `low` reasoning effort. If transmission falls behind, the assistant combines up to three audio blocks that are already available. A single block goes out without waiting for another. For complex questions, check the assumptions and conclusions carefully. Mini uses the server defaults. Response time depends on audio quality, the network and the model.

## What gets sent

The assistant captures audio from `Zoom.exe` processes in the current Windows session and their child processes. This can include other participants’ voices, Zoom sounds and audio played by Zoom during screen sharing. With multiple clients, the louder signal may be selected. Keep one client open for a single meeting. The browser version of Zoom is unsupported. **Hold F3** and **Auto** also use the Windows microphone for repeats, which incur API charges. The app does not use the camera or save audio recordings or transcripts to disk.

The model can make mistakes in technical answers and when classifying a turn. A short “Why?” can work if the recent technical context makes the subject clear. The assistant does not use your résumé. The last answer stays on screen between questions.

## Testing and troubleshooting

- **Test GPT** sends a single synthetic question about the difference between an HDD and an SSD in the selected language. It uses neither Zoom audio nor your microphone. The test needs a Windows voice in that language. Zoom audio works without it. The test ends after the answer. Selecting **Resume** after a pause sends the sample again from the beginning.
- **Testing with a phone.** On your PC, mute yourself in Zoom, keep incoming audio on and select **Off** under **My voice → OpenAI**. Join the same test meeting from a phone. Select **Start Zoom** on the PC, wait for **Listening to Zoom**, then ask on the phone, “What is the difference between an HDD and an SSD?” Pause. The bottom of the window shows speech detection, progress and the filter result. You can also ask a consenting participant to speak instead of using a phone.
- If **Microphone unavailable** appears, check the default input device and Windows microphone permissions for desktop apps. Once fixed, press F3 again in **Hold F3** mode. You can keep using the assistant with **Off** selected if microphone access is disabled.
- If the meter is flat, make sure you can hear the other participant in Zoom Workplace. The assistant tries to reconnect up to four times after temporary network errors, changes to running Zoom processes or an audio device disconnect. It can miss speech between attempts. After the last attempt, select **Resume**. If all Zoom processes closed, start a new session.
- Before starting, you can switch between **GPT Realtime 2.1** and **Mini**. Use the top bar to toggle **Always on top** or change the text size. Scroll to read long answers. Check [API usage](https://platform.openai.com/usage) for charges at current rates. The app has no spending cap.

## Building and testing

Building the app requires Windows x64 and .NET Framework 4.8 with WPF and System.Speech. Zoom audio capture requires WASAPI process loopback support. Close any instances running from your working directory and run these commands in PowerShell 7 from the repository root. The first builds the Russian version, the second builds the English version and the third runs offline checks without an API key, network access or audio hardware.

```powershell
pwsh -NoProfile -File .\outputs\InterviewAssistant\build.ps1
pwsh -NoProfile -File .\outputs\InterviewAssistant\build.ps1 -Language en
pwsh -NoProfile -File .\scripts\check-offline.ps1
```

Neither build contains an API key. Windows protects the key with DPAPI in `%LOCALAPPDATA%\InterviewAssistant\openai.dpapi`. See [how to replace the key](../../docs/SECURITY.en.md#storing-and-replacing-a-key) and [what the tests cover](../../docs/testing.en.md).
