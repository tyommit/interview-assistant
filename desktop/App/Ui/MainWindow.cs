#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Interview;

internal sealed partial class MainWindow : Window
{
    readonly DesktopController controller;
    enum PauseKey { Up, Down, LostFocus, ConfirmOnRelease }
    PauseKey f2;
    bool closing, keyHidden, f3Down, repeating, showingAnswer;

    internal MainWindow(bool english, DesktopController controller)
    {
        this.controller = controller;
        controller.English = english;
        Title = "Interview Assistant 1.5.0 preview";
        Width = 800;
        Height = 680;
        MinWidth = 720;
        MinHeight = 590;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        Background = CanvasColor;
        Foreground = TextColor;
        Content = LayoutContent();

        language.Click += (_, _) =>
        {
            if (controller.Snapshot.State != RunState.Idle) return;
            controller.English = !controller.English;
            Localize();
        };
        pin.Click += (_, _) => { Topmost = !Topmost; ShowPin(); };
        smaller.Click += (_, _) => ResizeAnswer(-2);
        larger.Click += (_, _) => ResizeAnswer(2);
        clear.Click += (_, _) => controller.Clear();
        detail.Click += (_, _) => { controller.Expanded = !controller.Expanded; ShowOptions(); };
        filter.Click += (_, _) => { controller.AllQuestions = !controller.AllQuestions; ShowOptions(); };
        model.Click += (_, _) => { controller.Mini = !controller.Mini; ShowOptions(); };
        micOff.Click += (_, _) => ChooseVoice(VoiceMode.Off);
        micKey.Click += (_, _) => ChooseVoice(VoiceMode.Key);
        micAuto.Click += (_, _) => ChooseVoice(VoiceMode.Auto);

        // Hiding the editor never unmasks the key. Keep normal paste shortcuts.
        apiKey.CopyingToClipboard += (_, e) => e.Handled = true;
        apiKey.CuttingToClipboard += (_, e) => e.Handled = true;
        apiKey.TextChanged += (_, _) => UpdateSetup();
        consent.IsCheckedChanged += (_, _) => UpdateSetup();
        keyToggle.Click += (_, _) =>
        {
            keyHidden = !keyHidden;
            ShowKeyField();
            if (!keyHidden) apiKey.Focus();
        };
        start.Click += (_, _) =>
        {
            if (controller.Snapshot.State == RunState.Idle) Begin(false);
            else controller.Stop();
        };
        test.Click += (_, _) => Begin(true);
        pause.Click += (_, _) => TogglePause();

        AddHandler(KeyDownEvent, OnShortcutDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnShortcutUp, RoutingStrategies.Tunnel);
        Deactivated += (_, _) =>
        {
            if (f2 != PauseKey.Up) f2 = PauseKey.LostFocus;
            CancelHold();
        };
        Closing += OnClosingRequested;
        var pulse = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(32) };
        pulse.Tick += (_, _) => controller.Pulse(Environment.TickCount);
        Opened += (_, _) => pulse.Start();
        Closed += (_, _) =>
        {
            pulse.Stop();
            controller.Changed -= RenderSnapshot;
            apiKey.Text = null;
        };
        controller.Changed += RenderSnapshot;
        Localize();
    }

    void ResizeAnswer(int delta)
    {
        answer.FontSize = Math.Clamp(answer.FontSize + delta, 16, 38);
        smaller.IsEnabled = answer.FontSize > 16;
        larger.IsEnabled = answer.FontSize < 38;
    }

    bool CanStart => !closing && controller.Snapshot.State == RunState.Idle &&
                     consent.IsChecked == true && !string.IsNullOrWhiteSpace(apiKey.Text);

    void UpdateSetup()
    {
        UpdateActions();
        ShowText(controller.Snapshot);
    }

    void Begin(bool synthetic)
    {
        if (!CanStart) return;
        start.Focus();
        controller.Start(apiKey.Text!.Trim(), synthetic);
    }

    void TogglePause()
    {
        if (!pause.IsEnabled || closing) return;
        CancelHold();
        controller.TogglePause();
    }

    void ChooseVoice(VoiceMode mode)
    {
        if (!micOff.IsEnabled || controller.Voice == mode) return;
        CancelHold();
        controller.Voice = mode;
        ShowVoice(controller.Snapshot);
    }

    void OnShortcutDown(object? sender, KeyEventArgs e)
    {
        // Require a fresh press after a modifier, focus loss or canceled recording.
        // An auto-repeat after focus returns must never start the microphone.
        bool repeated = e.Key == Key.F3 && f3Down;
        if (e.Key == Key.F3) f3Down = true;
        if (e.KeyModifiers != KeyModifiers.None || e.Key is Key.LeftShift or Key.RightShift
            or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            if (e.Key == Key.F2 || f2 == PauseKey.ConfirmOnRelease) f2 = PauseKey.Down;
            CancelHold();
            return;
        }
        if (closing || apiKey.IsKeyboardFocusWithin) return;
        switch (e.Key)
        {
            case Key.Escape when controller.Snapshot.State != RunState.Idle:
                e.Handled = true;
                CancelHold();
                controller.Stop();
                break;
            case Key.F2:
                e.Handled = true;
                // Avalonia may not deliver KeyUp outside this window. After losing
                // focus mid-press, require one local tap to resume. Repeats cancel it.
                if (f2 == PauseKey.LostFocus && controller.Snapshot.State == RunState.Paused)
                {
                    f2 = PauseKey.ConfirmOnRelease;
                    return;
                }
                bool alreadyDown = f2 is PauseKey.Down or PauseKey.ConfirmOnRelease;
                f2 = PauseKey.Down;
                if (alreadyDown) return;
                TogglePause();
                break;
            case Key.F3:
                e.Handled = true;
                if (repeated)
                {
                    if (!repeating) ShowVoice(controller.Snapshot);
                    return;
                }
                if (controller.Voice != VoiceMode.Key ||
                    controller.Snapshot is not { State: RunState.Running, Ready: true, Test: false }) return;
                repeating = true;
                controller.PressRepeat();
                break;
        }
    }

    void OnShortcutUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2)
        {
            bool resume = f2 == PauseKey.ConfirmOnRelease && e.KeyModifiers == KeyModifiers.None;
            f2 = PauseKey.Up;
            if (resume && controller.Snapshot.State == RunState.Paused) TogglePause();
            return;
        }
        if (e.Key != Key.F3) return;
        f3Down = false;
        if (!repeating)
        {
            ShowVoice(controller.Snapshot);
            return;
        }
        e.Handled = true;
        repeating = false;
        if (e.KeyModifiers == KeyModifiers.None && !closing) controller.ReleaseRepeat();
        else controller.CancelRepeat();
    }

    void CancelHold()
    {
        if (!repeating) return;
        repeating = false;
        controller.CancelRepeat();
        ShowVoice(controller.Snapshot);
    }

    void OnClosingRequested(object? sender, WindowClosingEventArgs e)
    {
        if (controller.Snapshot.State == RunState.Idle) return;
        e.Cancel = true;
        if (closing) return;
        closing = true;
        CancelHold();
        controller.Stop();
    }

    void RenderSnapshot(DesktopSnapshot s)
    {
        if (closing && s.State == RunState.Idle)
        {
            // Stop can complete synchronously inside Closing. Avoid re-entering that event.
            Dispatcher.UIThread.Post(Close);
            return;
        }
        if (s.State != RunState.Running || !s.Ready || s.Test) CancelHold();
        UpdateSetup();
        ShowVoice(s);
        ShowStatus(s);
    }

    void UpdateActions()
    {
        var s = controller.Snapshot;
        bool idle = s.State == RunState.Idle;
        bool paused = s.State == RunState.Paused;
        setup.IsVisible = language.IsEnabled = model.IsEnabled = idle;
        keyToggle.IsEnabled = !string.IsNullOrWhiteSpace(apiKey.Text) || keyHidden;
        start.IsEnabled = idle ? CanStart : !closing && s.State != RunState.Stopping;
        test.IsEnabled = CanStart;
        start.Content = idle ? L("Начать Zoom", "Start Zoom") : L("Стоп  ·  Esc", "Stop  ·  Esc");
        start.Background = idle ? Primary : Peach;
        start.Foreground = PrimaryInk;
        pause.IsEnabled = !closing && s.State is RunState.Running or RunState.Paused;
        pause.Content = paused ? L("Продолжить  ·  F2", "Resume  ·  F2") : L("Пауза  ·  F2", "Pause  ·  F2");
        pause.Background = paused ? Primary : PauseColor;
        pause.Foreground = paused ? PrimaryInk : Amber;
    }

    void ShowText(DesktopSnapshot s)
    {
        bool testQuestion = s.Test && (s.State != RunState.Idle || s.Question.Length != 0);
        questionTitle.Text = testQuestion ? L("ТЕСТОВЫЙ ВОПРОС", "TEST QUESTION") : L("ВОПРОС", "QUESTION");
        string summary = s.Question.Length != 0 ? s.Question :
            L("Здесь появится суть вопроса собеседника", "The question summary will appear here");
        bool hasAnswer = s.Answer.Length != 0;
        if (question.Text != summary || showingAnswer != hasAnswer)
        {
            questionScroll.ScrollToHome();
            answerScroll.ScrollToHome();
        }
        showingAnswer = hasAnswer;
        question.Text = summary;
        answer.Text = hasAnswer ? s.Answer : s.State switch
        {
            RunState.Paused => L("Пауза. Звук не передаётся.", "Paused. No audio is being sent."),
            RunState.Running when s.Test => L("Проверяю голосовой запрос и текстовый ответ…", "Testing voice input and text output…"),
            RunState.Running when controller.AllQuestions => L("Жду вопроса из Zoom…", "Waiting for a question from Zoom…"),
            RunState.Running => L("Жду технического вопроса…", "Waiting for a technical question…"),
            RunState.Stopping or RunState.Pausing => s.Status,
            _ when !CanStart => L("Чтобы слушать Zoom или запустить «Тест GPT», введите ключ API и подтвердите согласие ниже.",
                                  "To start listening or run Test GPT, enter your API key and confirm consent below."),
            _ => L("Откройте встречу в Zoom и нажмите «Начать Zoom». Для проверки без звонка нажмите «Тест GPT».",
                   "Join a meeting and click Start Zoom. To try the assistant without a call, click Test GPT.")
        };
        answer.Foreground = hasAnswer ? TextColor : Secondary;
    }
}
