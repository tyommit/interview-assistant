#nullable enable

using System;
using Avalonia.Automation;
using Avalonia.Controls;

namespace Interview;

internal sealed partial class MainWindow
{
    string L(string ru, string en) => controller.English ? en : ru;

    void Localize()
    {
        language.Content = L("English", "Русский");
        ToolTip.SetTip(language, L("Переключить интерфейс и ответы на английский до начала сеанса.",
                                  "Switch the interface and answers to Russian before starting a session."));
        ToolTip.SetTip(pin, L("Закрепить или открепить окно", "Keep this window on top or unpin it"));
        AccessibleHint(smaller, L("Уменьшить шрифт ответа", "Decrease answer text size"));
        AccessibleHint(larger, L("Увеличить шрифт ответа", "Increase answer text size"));
        clear.Content = L("Очистить", "Clear");
        ToolTip.SetTip(clear, L("Убрать текст с экрана", "Clear the text on screen"));
        ToolTip.SetTip(filter, L("Сменить фильтр со следующего вопроса", "Switch the filter for the next question"));
        ToolTip.SetTip(model, L("Сменить модель до начала сеанса", "Switch models before starting a session"));
        voiceLabel.Text = L("Мой голос → OpenAI", "My voice → OpenAI");
        micOff.Content = L("Выкл", "Off");
        micKey.Content = L("Удерживать F3", "Hold F3");
        micAuto.Content = L("Авто", "Auto");
        ToolTip.SetTip(micOff, L("Слушать только Zoom. Отменить запись микрофона.", "Listen to Zoom only. Cancel microphone recording."));
        ToolTip.SetTip(micKey, HoldWarning);
        ToolTip.SetTip(micAuto, AutoWarning);
        keyLabel.Text = L("Ключ API OpenAI", "OpenAI API key");
        AutomationProperties.SetName(apiKey, keyLabel.Text);
        apiKey.Watermark = L("Вставьте ключ. Он останется только в памяти до закрытия окна.",
                             "Paste your key. It stays in memory only until this window closes.");
        keyHint.Text = L("Ключ введён · Только в памяти до закрытия окна", "Key entered · Kept in memory until this window closes");
        terms.Text = L("API OpenAI платный. Передам звук Zoom и повторы в OpenAI только с согласия участников.",
                       "API charges apply. I’ll send Zoom audio and voice repeats to OpenAI only with everyone’s consent.");
        AutomationProperties.SetName(consent, terms.Text);
        ToolTip.SetTip(pause, L("F2 работает только в окне помощника.", "F2 only works in this window."));
        test.Content = L("Тест GPT", "Test GPT");
        ToolTip.SetTip(test, L("Отправить в OpenAI синтетическую речь без захвата звука Zoom и микрофона. Расходуются API-кредиты.",
                               "Send synthetic speech to OpenAI without capturing Zoom or microphone audio. API charges apply."));
        ShowPin();
        ShowKeyField();
        ShowOptions();
        RenderSnapshot(controller.Snapshot);
    }

    static void AccessibleHint(Button button, string text)
    {
        AutomationProperties.SetName(button, text);
        ToolTip.SetTip(button, text);
    }

    void ShowPin()
    {
        pin.Content = L("Поверх окон", "Always on top") + (Topmost ? "  ✓" : "");
        pin.Foreground = Topmost ? Mint : Secondary;
    }

    void ShowKeyField()
    {
        apiKey.IsVisible = !keyHidden;
        keyHint.IsVisible = keyHidden;
        keyToggle.Content = keyHidden ? L("Изменить ключ", "Edit key") : L("Скрыть поле", "Hide field");
    }

    void ShowOptions()
    {
        model.Content = controller.Mini ? "GPT Realtime 2.1 Mini  ⇄" : "GPT Realtime 2.1  ⇄";
        detail.Content = controller.Expanded ? L("Расширенный ответ  ⇄", "Extended answer  ⇄") :
                                              L("Обычный ответ  ⇄", "Standard answer  ⇄");
        ToolTip.SetTip(detail, controller.Expanded
            ? L("5–7 фраз с примером. Нажмите для обычных ответов со следующего вопроса.",
                "5–7 sentences with an example. Click for standard answers from the next question.")
            : L("3–4 фразы. Нажмите для расширенных ответов со следующего вопроса.",
                "3–4 sentences. Click for extended answers from the next question."));
        filter.Content = controller.AllQuestions ? L("Все вопросы  ⇄", "All questions  ⇄") :
                                                   L("Только технические  ⇄", "Technical only  ⇄");
        answerTitle.Text = controller.AllQuestions ? L("ОТВЕТ GPT", "GPT ANSWER") :
                                                     L("ТЕХНИЧЕСКИЙ ОТВЕТ", "TECHNICAL ANSWER");
        ShowText(controller.Snapshot);
    }

    string HoldWarning => L("Удерживайте F3 в окне помощника. Отпустите, чтобы отправить фразу в OpenAI.",
                            "Hold F3 in this window. Release to send your voice to OpenAI.");
    string AutoWarning => L("Авто может отправить одну фразу в OpenAI, даже если микрофон в Zoom выключен.",
                            "Auto can send one phrase to OpenAI even when you are muted in Zoom.");

    void ShowVoice(DesktopSnapshot s)
    {
        bool enabled = s.State == RunState.Idle || s.State == RunState.Running && !s.Test;
        var selected = enabled ? controller.Voice : VoiceMode.Off;
        void StyleChoice(Button button, VoiceMode mode)
        {
            button.IsEnabled = enabled;
            button.Background = selected == mode ? Selected : Tile;
            button.Foreground = selected == mode ? Mint : Secondary;
        }
        StyleChoice(micOff, VoiceMode.Off);
        StyleChoice(micKey, VoiceMode.Key);
        StyleChoice(micAuto, VoiceMode.Auto);
        voiceHint.IsVisible = selected != VoiceMode.Off;
        voiceHint.Text = selected == VoiceMode.Auto ? AutoWarning : HoldWarning;
        voiceHint.Foreground = selected == VoiceMode.Auto ? Amber : Secondary;
        micState.Foreground = s.Recording ? Amber : Secondary;
        micState.Text = selected switch
        {
            _ when !s.Test && controller.Voice != VoiceMode.Off && s.State is RunState.Pausing or RunState.Stopping =>
                L("Отключаю микрофон…", "Stopping microphone…"),
            VoiceMode.Off => L("Микрофон выключен", "Microphone off"),
            VoiceMode.Key when f3Down && !repeating && s.Ready =>
                L("Отпустите F3 в этом окне и нажмите снова", "Release F3 in this window, then press again"),
            _ when s.VoiceStatus.Length > 0 => s.VoiceStatus,
            VoiceMode.Key when s.State == RunState.Idle => L("F3 доступна после старта", "F3 available after start"),
            _ when s.State == RunState.Idle => L("Авто включится после старта", "Auto enabled after start"),
            _ when !s.Ready => L("Ожидаю подключения", "Waiting for connection"),
            VoiceMode.Key => L("Удерживайте F3 для повтора", "Hold F3 to repeat"),
            _ => L("Жду повтор после вопроса", "Waiting for a repeat")
        };
    }

    void ShowStatus(DesktopSnapshot s)
    {
        status.Text = s.Status;
        bool error = s.State == RunState.Idle && s.Outcome.Length > 0;
        dot.Fill = error ? Peach : s.State == RunState.Idle ? Caption : s.Ready ? Primary : Amber;
        timer.Text = $"{(int)s.Elapsed.TotalMinutes:00}:{s.Elapsed.Seconds:00}";
        meter.Width = MeterWidth * Math.Clamp(s.Level, 0, 1);
        source.Text = s.State switch
        {
            RunState.Running when controller.ZoomSilent => L("Нет звука Zoom", "No Zoom audio"),
            RunState.Pausing or RunState.Stopping => L("Отключаю захват", "Stopping capture"),
            RunState.Paused => L("Захват выключен", "Capture off"),
            _ when s.Test && s.State != RunState.Idle => L("Синтез речи  ·  без Zoom", "Synthetic speech  ·  No Zoom"),
            RunState.Idle when s.Test && s.Answers > 0 => L("Звук Zoom не передавался", "No Zoom audio sent"),
            RunState.Idle when s.Answers > 0 => L("Ответов за сеанс — ", "Session answers: ") + s.Answers,
            _ when controller.Voice == VoiceMode.Off => L("Zoom  ·  без микрофона", "Zoom  ·  Mic off"),
            _ => L("Звук Zoom", "Zoom audio")
        };
        result.Foreground = error ? Peach : Secondary;
        result.Text = s.Outcome.Length > 0 ? s.Outcome : s.State switch
        {
            RunState.Idle when s.Test && s.Answers > 0 => L("Тест GPT завершён.", "GPT test complete."),
            RunState.Idle => L("«Тест GPT» отправляет синтетическую речь без захвата звука Zoom и микрофона.",
                               "Test GPT sends synthetic speech without capturing Zoom or microphone audio."),
            RunState.Running when s.Test => L("Проверяю голосовой запрос…", "Testing voice input…"),
            RunState.Running when !s.Ready => L("Подключаюсь к GPT…", "Connecting to GPT…"),
            RunState.Running => L("Задайте вопрос и сделайте паузу.", "Ask a question and pause."),
            _ => L("Получено ответов — ", "Answers received: ") + s.Answers
        };
        info.Text = s.State switch
        {
            RunState.Idle when OperatingSystem.IsMacOS() =>
                L("macOS запросит доступ к записи экрана и системного звука. Приложение использует только звук Zoom, без видео.",
                  "macOS may request screen and system audio recording permission. Only Zoom audio is captured, without video."),
            RunState.Idle => L("Ключ хранится только в памяти. Клавиши Esc, F2 и F3 работают только в окне помощника.",
                               "Your key stays in memory only. Esc, F2 and F3 only work in this window."),
            RunState.Paused when f2 == PauseKey.LostFocus =>
                L("Пауза. Отпустите F2 в этом окне и нажмите снова или выберите «Продолжить».",
                  "Paused. Release F2 in this window and press it again, or select Resume."),
            RunState.Paused when s.Test => L("«Продолжить» повторит синтетический вопрос без захвата звука Zoom.",
                                              "Resume replays the synthetic question without capturing Zoom audio."),
            RunState.Paused => L("Передача звука остановлена. Нажмите F2 в окне помощника, чтобы продолжить.",
                                 "Audio transmission stopped. Press F2 in this window to resume."),
            _ when s.Test => L("Тест использует синтетическую речь и API-кредиты. Звук Zoom и микрофона не захватывается.",
                               "The test uses synthetic speech and API credits. Zoom and microphone audio are not captured."),
            _ => L("Звук Zoom и повторы идут в OpenAI. API платный. Esc, F2 и F3 работают только в этом окне.",
                   "Zoom audio and voice repeats go to OpenAI. API charges apply. Esc, F2 and F3 only work in this window.")
        };
    }
}
