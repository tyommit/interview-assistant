using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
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

    sealed class SyntheticInput(Action afterRead) : IMicInput
    {
        public void Read(Action<byte[]> emit, CancellationToken token)
        {
            var tone = new byte[24000];
            for (int i = 0; i < tone.Length / 2; i++)
                BitConverter.TryWriteBytes(tone.AsSpan(i * 2), (short)(2000 * Math.Sin(i * .09)));
            emit(tone);
            afterRead();
        }

        public void Dispose() { }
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
        var voice = (VoiceRepeat)s.RepeatCapture.Target;
        var time = Environment.TickCount;
        int reads = 0, sends = 0;
        voice.Open = _ => new SyntheticInput(() =>
        {
            if (++reads > 1) throw new Exception("Capture continued after a delayed release");
            c.Pulse(unchecked(time + 320));
            c.ReleaseRepeat();
        });
        c.PressRepeat();
        voice.Poll(() => 0, (_, _, _) => { sends++; return Task.FromResult(true); }, CancellationToken.None);
        Dispatcher.UIThread.RunJobs();
        Check(reads == 1 && sends == 0 && !c.Snapshot.Recording && c.Snapshot.Outcome.Contains("F3"),
              "delayed key release discards synthetic speech without submitting");
        c.Pulse(unchecked(time + 16000));
        Check(c.ZoomSilent, "show missing audio after prolonged silence");
        s.Level(600);
        Pump(() => c.Snapshot.Level > 0);
        Check(!c.ZoomSilent, "signal clears silence warning");
        Check(s.English == !english && s.AllQuestions() && s.Expanded(), "language and response options reach transport");
        s.Text("Topic", "Answer", true);
        Pump(() => c.Snapshot.Answer == "Answer");
        s.Text("Topic", "Unfinished", false);
        Pump(() => c.Snapshot.Answer == "Unfinished");
        void F2(bool down) => w.RaiseEvent(new KeyEventArgs { Key = Key.F2,
            RoutedEvent = down ? InputElement.KeyDownEvent : InputElement.KeyUpEvent });
        F2(true);
        Pump(() => c.Snapshot.State == RunState.Paused);
        typeof(WindowBase).GetMethod("HandleDeactivated", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.Invoke(w, null);
        w.Activate();
        F2(true);
        F2(false);
        Check(c.Snapshot.State == RunState.Paused, "one repeat after focus loss cannot resume capture");
        s.Text("Late", "Ignored", true);
        Dispatcher.UIThread.RunJobs();
        Check(c.Snapshot.Answer == "Answer" && !c.Snapshot.Recording && !B("MicAuto").IsEnabled &&
              !B("Language").IsEnabled, "pause restores final and ignores stale events");
        F2(true);
        F2(false);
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
    public static int Main()
    {
        try
        {
            CoreTests.Run();
            AppBuilder.Configure<DesktopApp>().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
            ControllerAuditTests.Run();
            CheckWindow(false);
            CheckWindow(true);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
