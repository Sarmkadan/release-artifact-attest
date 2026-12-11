using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ReleaseArtifactAttest;

/// <summary>
/// Canonical JSON: object keys sorted ordinally, no insignificant whitespace, nulls omitted, UTF-8 without BOM.
/// </summary>
public static class CanonicalJson
{
    private static readonly JsonSerializerOptions s_options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new WellFormedStringConverter() },
    };

    public static JsonSerializerOptions Options => s_options;

    public static byte[] SerializeToUtf8<T>(T value)
    {
        var node = JsonSerializer.SerializeToNode(value, s_options);
        return Canonicalize(node);
    }

    public static string Serialize<T>(T value) => Encoding.UTF8.GetString(SerializeToUtf8(value));

    public static T Deserialize<T>(string json)
    {
        return JsonSerializer.Deserialize<T>(json, s_options)
            ?? throw new InvalidDataException("JSON document is empty.");
    }

    public static byte[] Canonicalize(JsonNode? node)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false, Encoder = s_options.Encoder }))
        {
            Write(writer, node);
        }

        return buffer.ToArray();
    }

    private static void Write(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case null:
                writer.WriteNullValue();
                break;
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (var pair in obj.Where(p => p.Value is not null).OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    EnsureWellFormed(pair.Key);
                    writer.WritePropertyName(pair.Key);
                    Write(writer, pair.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonArray array:
                writer.WriteStartArray();
                foreach (var item in array)
                {
                    Write(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                if (node is JsonValue value && value.TryGetValue(out string? text))
                {
                    EnsureWellFormed(text);
                }

                node.WriteTo(writer);
                break;
        }
    }

    /// <summary>
    /// Applies <see cref="EnsureWellFormed"/> to typed string values, which the serializer would otherwise rewrite
    /// before the canonical writer sees them.
    /// </summary>
    private sealed class WellFormedStringConverter : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetString();

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        {
            EnsureWellFormed(value);
            writer.WriteStringValue(value);
        }
    }

    /// <summary>
    /// Rejects unpaired UTF-16 surrogates. UTF-8 cannot represent them, so the writer would replace them with U+FFFD,
    /// and two different strings would produce the same signed bytes.
    /// </summary>
    private static void EnsureWellFormed(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(text[i]))
            {
                throw new InvalidDataException("A string contains an unpaired UTF-16 surrogate and cannot be written as canonical JSON.");
            }
        }
    }
}
