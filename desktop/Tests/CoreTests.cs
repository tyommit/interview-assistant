using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Interview;

public static class CoreTests
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("OK " + label);
    }

    public static void Run()
    {
        var codec = new WireJson();
        const string data = "{\"session\":{\"modes\":[\"text\"],\"limit\":450},\"done\":false}";
        var evt = codec.Deserialize<Dictionary<string, object>>(data);
        var nested = (Dictionary<string, object>)evt["session"];
        Check((int)nested["limit"] == 450 && (string)((System.Collections.IList)nested["modes"])[0] == "text" &&
            !(bool)evt["done"], "Realtime event shape and primitive types");
        Check(codec.Deserialize<string[][]>(codec.Serialize(new[] { new[] { "Вопрос", "Answer" } }))[0][0] == "Вопрос",
            "bilingual history survives round trip");
        bool invalid = false;
        try { codec.Deserialize<Dictionary<string,object>>("{"); } catch (FormatException) { invalid = true; }
        Check(invalid, "malformed server message enters the existing safe error path");
        Check(SessionMessages.Translate("Слушаю Zoom", true) == "Listening to Zoom", "shared English status");
        Check(SessionMessages.DisplayBody("Direct answer: Hello", true, true) == "Hello", "shared answer formatting");
        Check(Audio.Peak(new byte[] { 0, 128 }) == 32768, "signed 16-bit PCM peak");
        var data1 = new byte[] { 10, 20, 30, 0 };
        int carry = 0;
        Check(NativeAudio.Align(data1, 3, ref carry).SequenceEqual(new byte[] { 10, 20 }) && carry == 1, "split PCM frame");
        data1[1] = 40;
        Check(NativeAudio.Align(data1, 1, ref carry).SequenceEqual(new byte[] { 30, 40 }) && carry == 0, "recover split sample");
        var command = NativeAudio.Command("zoom", "ru", true, "/tmp/app folder");
        Check(!command.UseShellExecute && command.RedirectStandardError && command.RedirectStandardOutput &&
              command.ArgumentList.SequenceEqual(new[] { "-I", "-B", Path.Combine("/tmp/app folder", "ia-audio.py"), "zoom" }),
              "fixed isolated Linux command");
        Environment.SetEnvironmentVariable("IA_UNRELATED_CREDENTIAL", "fictional");
        try
        {
            foreach (bool linux in new[]{ true, false })
                Check(!NativeAudio.Command("test", "en", linux, "/tmp").Environment.ContainsKey("IA_UNRELATED_CREDENTIAL"),
                      "audio subprocess receives no unrelated credentials");
        }
        finally { Environment.SetEnvironmentVariable("IA_UNRELATED_CREDENTIAL", null); }
        RepeatChecks.Run();
    }
}
