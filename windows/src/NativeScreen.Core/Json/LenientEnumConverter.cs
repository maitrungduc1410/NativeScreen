using System.Text.Json;
using System.Text.Json.Serialization;

namespace NativeScreen.Core;

/// <summary>
/// Reads a value a later version may add as the default instead of failing the whole project (spec/02). Set on a property:
/// the type itself keeps the normal converter, which this one uses.
/// </summary>
public class LenientEnumConverter<T>(T fallback) : JsonConverter<T>
    where T : struct, Enum
{
    public LenientEnumConverter()
        : this(default)
    {
    }

    public override bool HandleNull => true;

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader;
        reader.Skip();
        try
        {
            return value.TokenType == JsonTokenType.String ? JsonSerializer.Deserialize<T>(ref value, options) : fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, options);
}
