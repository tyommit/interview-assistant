using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Interview;

static class Tests
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("OK " + label);
    }

    static void Pump(Func<bool> condition)
    {
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            if (timeout.Elapsed.TotalSeconds > 6) throw new TimeoutException("Awaiting desktop state");
            Thread.Sleep(10);
        }
    }

    static void Click(Button b)
    {
        Check(b.IsEnabled, b.Name + " enabled");
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static void CheckWindow(bool english)
    {
        var attempts = new System.Collections.Concurrent.ConcurrentQueue<Session>();
        var c = new DesktopController(action => Dispatcher.UIThread.Post(action),
            (session, key, model, test, token) =>
            {
                attempts.Enqueue(session);
                session.State(test ? "Проверка" : "Слушаю Zoom");
                return Task.Delay(-1, token);
            });
        var w = new MainWindow(english, c);
        w.Show();
        var controls = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Control>().ToList();
        T Get<T>(string name) where T : Control => controls.OfType<T>().Single(x => x.Name == name);
        Button B(string name) => Get<Button>(name);
        var key = Get<TextBox>("ApiKey");
        var consent = Get<CheckBox>("Consent");
        Check(!B("Start").IsEnabled && !B("Test").IsEnabled && c.Voice == VoiceMode.Off &&
              key.PasswordChar != default && consent.IsChecked != true, "opt-in only, masked key and mic off");
        Check(B("Start").Content.ToString() == (english ? "Start Zoom" : "Начать Zoom"), "localised startup");
        key.Text = "sk-" + new string('a', 24);
        Dispatcher.UIThread.RunJobs();
        Check(!B("Start").IsEnabled && !B("Test").IsEnabled && attempts.IsEmpty, "key alone cannot start capture");
        consent.IsChecked = true;
        Pump(() => B("Start").IsEnabled);
        Click(B("Language"));
        Click(B("Filter"));
        Click(B("Detail"));
        Click(B("MicKey"));
        Click(B("Start"));
        Pump(() => c.Snapshot.Ready);
        Check(!B("Language").IsEnabled && c.Voice == VoiceMode.Key && attempts.Count == 1, "locked language and explicit repeat");
        var s = attempts.First();
        Check(s.English == !english && s.AllQuestions() && s.Expanded(), "language and response options reach transport");
        s.Text("Topic", "Answer", true);
        Pump(() => c.Snapshot.Answer == "Answer");
        s.Text("Topic", "Unfinished", false);
        Pump(() => c.Snapshot.Answer == "Unfinished");
        Click(B("Pause"));
        Pump(() => c.Snapshot.State == RunState.Paused);
        s.Text("Late", "Ignored", true);
        Dispatcher.UIThread.RunJobs();
        Check(c.Snapshot.Answer == "Answer" && !c.Snapshot.Recording && !B("MicAuto").IsEnabled &&
              !B("Language").IsEnabled, "pause restores final and ignores stale events");
        Click(B("Pause"));
        Pump(() => attempts.Count == 2 && c.Snapshot.Ready);
        Check(attempts.Last().Prior.Contains("Answer") && !attempts.Last().Prior.Contains("Unfinished"), "resume sends final history");
        Click(B("Start"));
        Pump(() => c.Snapshot.State == RunState.Idle);
        Check(c.Voice == VoiceMode.Off && c.Snapshot.Answer == "Answer", "stop disarms voice and keeps last card");
        Click(B("Test"));
        Pump(() => attempts.Count == 3);
        Check(c.Snapshot.Test && !B("MicAuto").IsEnabled && attempts.Last().RepeatCapture == null &&
              string.IsNullOrEmpty(attempts.Last().Prior), "test uses no microphone or old meeting");
        w.Close();
        Pump(() => !w.IsVisible && c.Snapshot.State == RunState.Idle);
        Check(key.Text is null or "", "clears key when closing");
    }

    [STAThread]
    public static void Main()
    {
        CoreTests.Run();
        AppBuilder.Configure<DesktopApp>().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
        CheckWindow(false);
        CheckWindow(true);
    }
}
