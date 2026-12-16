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
        RepeatChecks.Run();
    }
}
