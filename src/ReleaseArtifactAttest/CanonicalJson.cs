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
                node.WriteTo(writer);
                break;
        }
    }
}
