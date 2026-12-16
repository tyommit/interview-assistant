using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Interview;

internal sealed class AudioFailure(int code) : IOException
{
    public int Code { get; } = code;
}

// One child per source. It receives a fixed mode and a language, never a key,
// conversation data, a meeting identifier or an arbitrary command line.
internal sealed class NativeAudio : IDisposable
{
    readonly Process child;
    readonly Stream pcm;
    readonly Task<bool> ready;
    readonly byte[] buffer = new byte[8192];
    Task<int> read;
    int carry;

    internal static ProcessStartInfo Command(string mode, string language, bool linux, string folder)
    {
        if (mode is not ("zoom" or "mic" or "test") || language is not ("ru" or "en"))
            throw new ArgumentException();
        var args = new ProcessStartInfo(linux ? "/usr/bin/python3" : Path.Combine(folder, "ia-audio"))
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, CreateNoWindow = true
        };
        // An unrelated credential in the desktop session must not reach a helper.
        args.Environment.Clear();
        foreach (var name in new[] { "HOME", "TMPDIR", "LANG", "LC_ALL", "LC_CTYPE", "USER",
            "XDG_RUNTIME_DIR", "XDG_CONFIG_HOME", "PIPEWIRE_RUNTIME_DIR", "PIPEWIRE_REMOTE" })
            if (Environment.GetEnvironmentVariable(name) is { } value) args.Environment[name] = value;
        args.Environment["PATH"] = "/usr/bin:/bin";
        if (linux)
        {
            args.ArgumentList.Add("-I");
            args.ArgumentList.Add("-B");
            args.ArgumentList.Add(Path.Combine(folder, "ia-audio.py"));
        }
        args.ArgumentList.Add(mode);
        if (mode == "test") args.ArgumentList.Add(language);
        return args;
    }

    internal NativeAudio(string mode, string language = "ru")
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) throw new AudioFailure(4);
        try
        {
            var command = Command(mode, language, OperatingSystem.IsLinux(), AppContext.BaseDirectory);
            if (OperatingSystem.IsLinux() && !File.Exists(command.ArgumentList[2])) throw new AudioFailure(4);
            child = Process.Start(command) ?? throw new AudioFailure(4);
        }
        catch (Win32Exception) { throw new AudioFailure(4); }
        child.StandardInput.Close();
        pcm = child.StandardOutput.BaseStream;
        ready = WaitForMarker(child.StandardError);
    }

    // No native diagnostic text crosses into the user interface.
    static async Task<bool> WaitForMarker(StreamReader stderr)
    {
        while (await stderr.ReadLineAsync().ConfigureAwait(false) is { } line)
            if (line == "IA_READY")
            {
                _ = stderr.BaseStream.CopyToAsync(Stream.Null);
                return true;
            }
        return false;
    }

    AudioFailure Ended()
    {
        if (child.WaitForExit(500)) return new AudioFailure(child.ExitCode);
        return new AudioFailure(5);
    }

    internal bool WaitReady(CancellationToken token, Func<bool> stillWanted = null)
    {
        var watch = Stopwatch.StartNew();
        while (!ready.IsCompleted)
        {
            token.ThrowIfCancellationRequested();
            if (stillWanted != null && !stillWanted()) return false;
            if (watch.Elapsed.TotalSeconds >= 45) throw new AudioFailure(3);
            token.WaitHandle.WaitOne(12);
        }
        token.ThrowIfCancellationRequested();
        if (!ready.GetAwaiter().GetResult()) throw Ended();
        return true;
    }

    // Poll without blocking a release event. A pipe can split a 16-bit sample.
    internal byte[] Next(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        read ??= pcm.ReadAsync(buffer.AsMemory(carry), token).AsTask();
        if (!read.IsCompleted) return null;
        int n = read.GetAwaiter().GetResult();
        read = null;
        if (n == 0) throw Ended();
        return Align(buffer, n, ref carry);
    }

    internal static byte[] Align(byte[] data, int n, ref int carry)
    {
        int bytes = n + carry;
        var result = data.AsSpan(0, bytes & ~1).ToArray();
        carry = bytes & 1;
        if (carry != 0) data[0] = data[bytes - 1];
        return result.Length == 0 ? null : result;
    }

    internal async Task<byte[]> Sample(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        using var data = new MemoryStream();
        while (true)
        {
            var n = await pcm.ReadAsync(buffer.AsMemory(), deadline.Token).ConfigureAwait(false);
            if (n == 0) break;
            if (data.Length + n > 20 * 48000) throw new AudioFailure(4);
            data.Write(buffer, 0, n);
        }
        await child.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
        if (child.ExitCode != 0 || data.Length < 4800 || data.Length % 2 != 0) throw new AudioFailure(4);
        return data.ToArray();
    }

    public void Dispose()
    {
        try
        {
            if (!child.HasExited) child.Kill();
            child.WaitForExit(2000);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        finally
        {
            pcm.Dispose();
            child.StandardError.Dispose();
            child.Dispose();
            Array.Clear(buffer);
        }
    }
}

internal interface IReadyMicInput : IMicInput
{
    bool WaitReady(CancellationToken token, Func<bool> wanted);
}

internal sealed class Microphone : IReadyMicInput
{
    readonly NativeAudio source;
    internal Microphone(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        source = new NativeAudio("mic");
    }
    public bool WaitReady(CancellationToken token, Func<bool> wanted) => source.WaitReady(token, wanted);
    public void Read(Action<byte[]> receive, CancellationToken token)
    {
        if (source.Next(token) is { } block) receive(block);
    }
    public void Dispose() => source.Dispose();
}

internal partial class Session
{
    internal async Task RunPortable(string key, string model, bool test, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        byte[] sample = null;
        if (test)
        {
            State("Готовлю тест");
            using var speech = new NativeAudio("test", DemoLanguage);
            sample = await speech.Sample(token).ConfigureAwait(false);
        }
        token.ThrowIfCancellationRequested();
        using var api = new Realtime();
        await Serve(api, test, ct => api.Open(model, ct, Prior, key), ct =>
        {
            if (test) TestSource(api, sample, ct);
            else CaptureZoom(api, ct);
        }, token).ConfigureAwait(false);
    }

    void CaptureZoom(Realtime api, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var audio = new NativeAudio("zoom");
        audio.WaitReady(token);
        State("Слушаю Zoom");
        var clock = Stopwatch.StartNew();
        var tail = new ZoomTail();
        long nextLevel = 0;
        int peak = 0;
        while (!token.IsCancellationRequested)
        {
            var packet = audio.Next(token);
            var value = packet == null ? 0 : Audio.Peak(packet);
            var now = clock.ElapsedMilliseconds;
            var frame = tail.Next(packet, value, now, token);
            token.ThrowIfCancellationRequested();
            if (frame != null) api.Gate.Feed(frame);
            peak = Math.Max(peak, value);
            if (now >= nextLevel)
            {
                Level(peak);
                peak = 0;
                nextLevel = now + 80;
            }
            if (packet == null) token.WaitHandle.WaitOne(8);
        }
    }
}
