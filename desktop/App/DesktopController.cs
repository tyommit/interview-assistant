using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;

namespace Interview;

internal enum RunState { Idle, Running, Pausing, Paused, Stopping }

internal sealed record DesktopSnapshot(RunState State, bool Test, bool Ready, string Question, string Answer,
    string Status, string Outcome, string VoiceStatus, bool Recording, double Level, TimeSpan Elapsed, int Answers,
    bool TestPassed = false);

// Only the UI thread changes the current meeting. Each connection has its own
// cancellation boundary. Outdated callbacks must never update a later session.
internal sealed class DesktopController
{
    readonly Action<Action> post;
    readonly Func<Session,string,string,bool,CancellationToken,Task> run;
    readonly Queue<string[]> history = new();
    readonly Stopwatch clock = new();
    readonly Stopwatch connection = new();
    CancellationTokenSource lifetime;
    Session active;
    VoiceRepeat listener;
    string key, lastQ = "", lastA = "";
    bool english;
    volatile bool all, more, held;
    VoiceMode voice;
    int retries;
    // Avalonia KeyUp has no cross-platform hardware timestamp. Drop a short
    // tail and reject the whole phrase if input dispatch stopped responding.
    const int InputTolerance = 125;
    int lastInput, lastSignal;
    internal bool ZoomSilent { get; private set; }

    internal DesktopController(Action<Action> post, Func<Session,string,string,bool,CancellationToken,Task> run = null)
    {
        this.post = post;
        this.run = run ?? ((s, secret, model, test, token) => s.RunPortable(secret, model, test, token));
    }

    internal DesktopSnapshot Snapshot { get; private set; } = new(RunState.Idle, false, false, "", "",
        "Остановлено", "", "", false, 0, TimeSpan.Zero, 0);
    internal event Action<DesktopSnapshot> Changed;
    internal bool AllQuestions { get => all; set => all = value; }
    internal bool Expanded { get => more; set => more = value; }
    internal bool Mini { get; set; }
    internal bool English
    {
        get => english;
        set
        {
            if (Snapshot.State != RunState.Idle) return;
            english = value;
            Publish(Snapshot with { Status = L("Остановлено", "Stopped"), Outcome = "", VoiceStatus = "" });
        }
    }

    internal VoiceMode Voice
    {
        get => voice;
        set
        {
            if (Snapshot.State != RunState.Idle && (Snapshot.State != RunState.Running || Snapshot.Test)) return;
            CancelRepeat();
            voice = value;
            listener?.Select(Snapshot.Ready ? value : VoiceMode.Off);
            Publish(Snapshot with { VoiceStatus = "", Recording = false });
        }
    }

    string L(string ru, string en) => english ? en : ru;
    string Message(string message) => SessionMessages.Translate(message, english);

    void Publish(DesktopSnapshot snapshot)
    {
        Snapshot = snapshot with { Elapsed = clock.Elapsed };
        Changed?.Invoke(Snapshot);
    }

    internal void PressRepeat()
    {
        if (!Snapshot.Ready || Snapshot.State != RunState.Running || Snapshot.Test ||
            listener == null || voice != VoiceMode.Key || held) return;
        lastInput = Environment.TickCount;
        held = true;
        listener.Press(() => held);
        // Press retires the previous feedback revision. A tap released before
        // the next worker poll will produce no feedback of its own.
        if (Snapshot.Recording || Snapshot.VoiceStatus.Length > 0)
            Publish(Snapshot with { Recording = false, VoiceStatus = "" });
    }

    internal void ReleaseRepeat()
    {
        if (!held) return;
        var now = Environment.TickCount;
        if (!CheckInput(now)) return;
        listener?.KeyReleased(unchecked(now - InputTolerance));
        held = false;
    }

    bool CheckInput(int now)
    {
        if (unchecked((uint)(now - lastInput)) <= InputTolerance) return true;
        CancelRepeat();
        Publish(Snapshot with { Recording = false, VoiceStatus = "",
            Outcome = L("Запись отменена из-за задержки. Повторите с F3.",
                        "Recording cancelled due to input delay. Repeat with F3.") });
        return false;
    }

    internal void Pulse(int now)
    {
        if (Snapshot.State != RunState.Running) return;
        if (held && CheckInput(now)) lastInput = now;
        bool silent = Snapshot.Ready && unchecked((uint)(now - lastSignal)) >= 15000;
        if (ZoomSilent == silent && (int)clock.Elapsed.TotalSeconds == (int)Snapshot.Elapsed.TotalSeconds) return;
        ZoomSilent = silent;
        Publish(Snapshot);
    }

    internal void CancelRepeat()
    {
        if (held) listener?.KeyCancelled();
        held = false;
    }

    internal void Clear()
    {
        lastQ = lastA = "";
        Publish(Snapshot with { Answer = "", Question = "" });
    }

    internal void Start(string apiKey, bool test)
    {
        if (Snapshot.State != RunState.Idle) return;
        if (string.IsNullOrWhiteSpace(apiKey) || !apiKey.StartsWith("sk-", StringComparison.Ordinal) ||
            apiKey.Length < 18 || apiKey.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
        {
            Publish(Snapshot with { Outcome = L("Проверьте ключ API проекта OpenAI.", "Check your OpenAI project API key.") });
            return;
        }
        key = apiKey;
        lastQ = lastA = "";
        history.Clear();
        clock.Reset();
        Snapshot = Snapshot with { Test = test, TestPassed = false, Answers = 0, Question = "", Answer = "" };
        Begin();
    }

    void Begin()
    {
        retries = 0;
        lifetime = new CancellationTokenSource();
        clock.Start();
        Snapshot = Snapshot with { State = RunState.Running };
        Connect();
    }

    void Connect()
    {
        var test = Snapshot.Test;
        var session = new Session
        {
            English = english,
            AllQuestions = () => all,
            Expanded = () => more,
            Prior = test || history.Count == 0 ? "" : JsonSerializer.Serialize(history.ToArray())
        };
        active = session;
        void UI(Action call) => post(() =>
        {
            if (ReferenceEquals(active, session) && Snapshot.State == RunState.Running) call();
        });
        if (!test)
        {
            var worker = new VoiceRepeat { RequireRelease = true };
            listener = worker;
            worker.Feedback = (revision, msg, recording) => UI(() =>
            {
                if (listener == worker && worker.Revision == revision && voice != VoiceMode.Off)
                    Publish(Snapshot with { VoiceStatus = Message(msg ?? ""), Recording = recording });
            });
            session.RepeatCapture = worker.Run;
        }
        session.State = value => UI(() =>
        {
            bool ready = !test && value == "Слушаю Zoom";
            if (ready && !Snapshot.Ready)
            {
                lastSignal = Environment.TickCount;
                listener?.Select(voice);
            }
            var info = value switch
            {
                "Слышу речь" => L("Слышна речь. Сделайте паузу после вопроса.", "Speech detected. Pause after the question."),
                "Обрабатываю" => L("Жду ответ GPT…", "Waiting for GPT…"),
                _ when ready && !Snapshot.Ready => L("Подключено. Задайте вопрос.", "Connected. Ask a question."),
                _ => Snapshot.Outcome
            };
            Publish(Snapshot with { Status = Message(value), Ready = ready || Snapshot.Ready, Outcome = info });
        });
        session.Level = peak => UI(() =>
        {
            if (peak > 12)
            {
                lastSignal = Environment.TickCount;
                ZoomSilent = false;
            }
            Publish(Snapshot with { Level = Math.Min(1, Math.Sqrt(peak / 15000.0)) });
        });
        session.Outcome = msg => UI(() => Publish(Snapshot with { Outcome = Message(msg) }));
        session.Text = (question, body, final) => UI(() => Display(question, body, final));
        var token = lifetime.Token;
        string secret = key, model = Mini ? "gpt-realtime-2.1-mini" : "gpt-realtime-2.1";
        connection.Restart();
        Publish(Snapshot with
        {
            Status = L("Подключаюсь", "Connecting"), Outcome = "", Ready = false,
            Question = test && lastQ.Length == 0 ? session.DemoQuestion : lastQ, Answer = lastA
        });
        _ = Task.Run(async () =>
        {
            Exception failure = null;
            try { await run(session, secret, model, test, token).ConfigureAwait(false); }
            catch (Exception error) { failure = error; }
            post(() => ConnectionEnded(session, failure));
        });
    }

    void Display(string question, string body, bool final)
    {
        if (!final && string.IsNullOrEmpty(question) && string.IsNullOrEmpty(body))
        {
            Publish(Snapshot with { Question = lastQ, Answer = lastA });
            return;
        }
        var text = SessionMessages.DisplayBody(body, final, english);
        if (string.IsNullOrEmpty(text)) return;
        if (final)
        {
            lastQ = question;
            lastA = text;
            if (!Snapshot.Test)
            {
                history.Enqueue([question, body]);
                while (history.Count > 3) history.Dequeue();
            }
        }
        Publish(Snapshot with { Question = question, Answer = text, Answers = Snapshot.Answers + (final ? 1 : 0) });
    }

    void Disarm()
    {
        CancelRepeat();
        ZoomSilent = false;
        listener?.Select(VoiceMode.Off);
        listener = null;
        Snapshot = Snapshot with { Ready = false, Recording = false, VoiceStatus = "", Level = 0, Question = lastQ, Answer = lastA };
    }

    internal void TogglePause()
    {
        if (Snapshot.State == RunState.Paused) Begin();
        else if (Snapshot.State == RunState.Running) Cancel(true);
    }

    internal void Stop()
    {
        if (Snapshot.State is RunState.Idle or RunState.Stopping) return;
        Cancel(false);
    }

    void Cancel(bool pause)
    {
        clock.Stop();
        Disarm();
        Snapshot = Snapshot with
        {
            State = pause ? RunState.Pausing : RunState.Stopping,
            Status = pause ? L("Включаю паузу","Pausing") : L("Останавливаю","Stopping"),
            Outcome = ""
        };
        lifetime?.Cancel();
        if (active == null) Finish(pause, "");
        else Publish(Snapshot);
    }

    void ConnectionEnded(Session session, Exception error)
    {
        if (!ReferenceEquals(active, session)) return;
        active = null;
        Disarm();
        if (Snapshot.State != RunState.Running)
        {
            Finish(Snapshot.State == RunState.Pausing, "");
            return;
        }
        bool retry = !Snapshot.Test && error is not AudioFailure &&
            (error is IOException or TimeoutException || error is WebSocketException ws &&
             ws.WebSocketErrorCode != WebSocketError.NotAWebSocket);
        if (connection.Elapsed.TotalMinutes >= 1) retries = 0;
        if (retry && retries < 4)
        {
            var seconds = 1 << retries++;
            var source = lifetime;
            Publish(Snapshot with
            {
                Status = L($"Повтор через {seconds} с", $"Retry in {seconds} s"),
                Outcome = L("Связь прервалась. Повторите вопрос после подключения.", "Connection lost. Repeat the question after reconnecting.")
            });
            _ = Task.Delay(TimeSpan.FromSeconds(seconds), source.Token).ContinueWith(_ => post(() =>
            {
                if (ReferenceEquals(lifetime, source) && Snapshot.State == RunState.Running) Connect();
            }), TaskScheduler.Default);
            return;
        }
        Finish(retry, error == null ? "" : Explain(error),
               testPassed: error == null && Snapshot.Test && Snapshot.Answers > 0);
    }

    void Finish(bool pause, string outcome, bool testPassed = false)
    {
        clock.Stop();
        lifetime?.Dispose();
        lifetime = null;
        if (!pause)
        {
            history.Clear();
            voice = VoiceMode.Off;
            key = null;
        }
        var status = pause ? L("Пауза", "Paused") : outcome.Length != 0 ? L("Ошибка", "Error") :
            testPassed ? L("Тест пройден", "Test passed") : L("Остановлено", "Stopped");
        Publish(Snapshot with { State = pause ? RunState.Paused : RunState.Idle, Status = status,
            Outcome = outcome, TestPassed = testPassed });
    }

    string Explain(Exception error) => error switch
    {
        AudioFailure { Code: 2 } => L("Звук Zoom не найден. Подключите звук в настольном клиенте.", "Zoom stream not found. Join computer audio in the desktop client."),
        AudioFailure { Code: 3 } => L("Проверьте разрешение на захват звука.", "Check audio capture permissions."),
        AudioFailure { Code: 4 } => L("Проверьте компоненты захвата и голос выбранного языка.", "Check audio dependencies and the selected system voice."),
        AudioFailure => L("Источник звука недоступен. Проверьте Zoom и разрешения.", "Audio unavailable. Check Zoom and permissions."),
        Failure or RetryableFailure => Message(error.Message),
        WebSocketException => L("Не удалось подключиться к OpenAI. Проверьте сеть, ключ и доступ к модели.", "OpenAI connection failed. Check network, key and model access."),
        _ => L("Сеанс прерван. Проверьте подключение и настройки звука.", "Session interrupted. Check your connection and audio settings.")
    };
}
