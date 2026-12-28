using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VisualMCP.Execution;

/// <summary>Turns what a tool returns into the JSON a client would see: camelCase, unset members left out.</summary>
internal static class PlanJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // 'expect' compares text, not \u escapes
    };

    public static JsonElement ToElement(object? value) => JsonSerializer.SerializeToElement(value, Options);
}
