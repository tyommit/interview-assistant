using System.Collections.Concurrent;

namespace Interview;

internal static class ControllerAuditTests
{
    sealed class Input(Action read, Func<Func<bool>, bool> wait = null) : IReadyMicInput
    {
        public bool Disposed { get; private set; }
        public bool WaitReady(CancellationToken token, Func<bool> wanted) => wait?.Invoke(wanted) ?? wanted();
        public void Read(Action<byte[]> emit, CancellationToken token) => read();
        public void Dispose() => Disposed = true;
    }

    internal static void Run()
    {
        var failures = new List<string>();
        void Check(bool ok, string label)
        {
            Console.WriteLine((ok ? "OK " : "FAIL ") + label);
            if (!ok) failures.Add(label);
        }

        // Simulate a helper that never sent IA_READY, without an eight-second delay.
        foreach (var (mode, release) in new[] { (VoiceMode.Key, false), (VoiceMode.Auto, false), (VoiceMode.Key, true) })
        {
            var opening = new VoiceRepeat();
            var feedback = new List<(string, bool)>();
            var input = new Input(() => throw new Exception("Read before microphone readiness"), wanted =>
            {
                if (release) opening.KeyReleased();
                if (wanted() == release) throw new Exception("Incorrect microphone readiness predicate");
                return false;
            });
            opening.Open = _ => input;
            opening.Feedback = (_, message, recording) => feedback.Add((message, recording));
            opening.Select(mode);
            if (mode == VoiceMode.Key) opening.Press(() => true);
            opening.Poll(() => 1, (_, _, _) => throw new Exception("Unexpected upload"), CancellationToken.None);
            string final = release ? null : "Микрофон недоступен. Проверьте вход";
            Check(input.Disposed && feedback.SequenceEqual(new[] { ("Открываю микрофон…", true), (final, false) }),
                  $"unready microphone closes without a speech prompt ({mode}, released={release})");
        }

        // Dispatch only when requested, so a second press can overtake queued UI feedback.
        using var pending = new BlockingCollection<Action>();
        void Until(Func<bool> condition)
        {
            while (!condition())
            {
                if (!pending.TryTake(out var action, 5000)) throw new TimeoutException("Controller callback");
                action();
            }
        }
        string key = "sk-" + new string('b', 20);
        var attempts = new ConcurrentQueue<Session>();
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var c = new DesktopController(pending.Add, (session, _, _, test, token) =>
        {
            attempts.Enqueue(session);
            if (test)
            {
                session.Text(session.DemoQuestion, "Answer", true);
                return completed.Task.WaitAsync(token);
            }
            session.State("Слушаю Zoom");
            return attempts.Count == 1 ? disconnected.Task : Task.Delay(-1, token);
        });
        c.English = true;
        c.Voice = VoiceMode.Key;
        c.Start(key, false);
        Until(() => c.Snapshot.Ready);
        var first = attempts.First();
        var voice = (VoiceRepeat)first.RepeatCapture.Target;
        voice.Open = _ => new Input(() =>
        {
            Until(() => c.Snapshot.VoiceStatus == "Speak, then release F3");
            c.ReleaseRepeat();
        });
        void Poll() => voice.Poll(() => 0, (_, _, _) => throw new Exception("Unexpected upload"), CancellationToken.None);
        c.PressRepeat();
        Poll();
        // Before the first recording's completion is rendered, tap and release
        // again. The worker consumes the short tap without opening the input.
        c.PressRepeat();
        c.ReleaseRepeat();
        Poll();
        first.Text("Topic", "Answer", true);
        first.Text("Draft", "Incomplete", false);
        Until(() => c.Snapshot.Answer == "Incomplete");
        Check(!c.Snapshot.Recording && !c.Snapshot.VoiceStatus.Contains("Speak"),
              "a short second F3 press clears the old recording indicator");

        disconnected.SetException(new IOException("Synthetic disconnect"));
        Until(() => c.Snapshot.Status == "Retry in 1 s");
        Check(!c.Snapshot.Ready && c.Snapshot.Answer == "Answer", "disconnect rolls back incomplete text");
        Until(() => c.Snapshot.Ready);
        Check(attempts.Count == 2 && attempts.Last().Prior.Contains("Answer") && !attempts.Last().Prior.Contains("Incomplete"),
              "automatic retry restores only completed answers");
        first.Text("Old", "Late", true);
        attempts.Last().Level(100);
        Until(() => c.Snapshot.Level > 0);
        Check(c.Snapshot.Answer == "Answer", "late text from disconnected session is discarded");
        c.Stop();
        Until(() => c.Snapshot.State == RunState.Idle);

        foreach (bool english in new[] { true, false })
        {
            c.English = english;
            c.Start(key, true);
            Until(() => c.Snapshot.Answers == 1);
            c.Stop();
            Until(() => c.Snapshot.State == RunState.Idle);
            Check(!c.Snapshot.TestPassed && c.Snapshot.Status == (english ? "Stopped" : "Остановлено") &&
                  c.Snapshot.Answer == "Answer",
                  $"stopping before test completion keeps the answer without claiming success ({(english ? "EN" : "RU")})");
        }
        c.Start(key, true);
        completed.SetResult();
        Until(() => c.Snapshot.State == RunState.Idle);
        Check(c.Snapshot.TestPassed && c.Snapshot.Status == "Тест пройден", "successful synthetic test reports completion");

        int connections = 0;
        var retrying = new DesktopController(pending.Add, (session, _, _, _, token) =>
        {
            if (Interlocked.Increment(ref connections) == 1)
                return Task.FromException(new TimeoutException());
            session.State("Слушаю Zoom");
            return Task.Delay(-1, token);
        });
        retrying.Start(key, false);
        Until(() => retrying.Snapshot.Status == "Повтор через 1 с");
        // The delay has elapsed, but its callback is still waiting for the UI.
        if (!pending.TryTake(out var oldRetry, 5000)) throw new TimeoutException("Retry callback");
        retrying.TogglePause();
        Check(retrying.Snapshot.State == RunState.Paused, "pause during retry cancels the pending connection");
        retrying.TogglePause();
        Until(() => retrying.Snapshot.Ready);
        oldRetry();
        Check(retrying.Snapshot.Ready && connections == 2, "a stale retry cannot replace the resumed session");
        retrying.Stop();
        Until(() => retrying.Snapshot.State == RunState.Idle);
        if (failures.Count > 0) throw new Exception(string.Join(", ", failures));
    }
}
