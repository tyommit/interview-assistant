using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Interview;

// The shared response parser expects JSON objects as dictionaries, arrays as
// IList, and small integers as Int32, just like the .NET Framework client.
internal sealed class WireJson
{
    static readonly JsonSerializerOptions Reader = new() { Converters = { new ValueReader() } };

    // Match the UTF-8 text used by the original client, including Russian
    // titles in nested JSON history. This payload is never embedded in HTML.
    static readonly JsonSerializerOptions Writer = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
    };

    internal string Serialize(object value) => JsonSerializer.Serialize(value, Writer);

    internal T Deserialize<T>(string json)
    {
        try { return JsonSerializer.Deserialize<T>(json, Reader) ?? throw new FormatException(); }
        catch (JsonException ex) { throw new FormatException("Invalid JSON", ex); }
    }

    sealed class ValueReader : JsonConverter<object>
    {
        public override object Read(ref Utf8JsonReader reader, Type target, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    return JsonSerializer.Deserialize<Dictionary<string, object>>(ref reader, options);
                case JsonTokenType.StartArray:
                    return JsonSerializer.Deserialize<object[]>(ref reader, options);
                case JsonTokenType.True: return true;
                case JsonTokenType.False: return false;
                case JsonTokenType.Number:
                    if (reader.TryGetInt32(out var n)) return n;
                    if (reader.TryGetInt64(out var l)) return l;
                    return reader.GetDouble();
                case JsonTokenType.String: return reader.GetString();
                default: throw new JsonException();
            }
        }

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
            throw new NotSupportedException();
    }
}
