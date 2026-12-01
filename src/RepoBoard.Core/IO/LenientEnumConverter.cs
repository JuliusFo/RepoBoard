using System.Text.Json;
using System.Text.Json.Serialization;

namespace RepoBoard.Core.IO;

/// <summary>
/// An enum in an own JSON file that a person may edit by hand (code review WP-28): written as its camelCase name like
/// <see cref="JsonStringEnumConverter"/>, but a name it does not know (<c>"language": "de"</c>) reads as an undefined value
/// instead of throwing – the store's normalize step puts the default there. With the plain converter one unknown word made
/// the whole file "broken": the board started empty and the next change saved the empty list.
/// </summary>
public sealed class LenientEnumConverter<T> : JsonConverter<T>
    where T : struct, Enum
{
    /// <summary>What an unknown name reads as: no member has it, so <c>Enum.IsDefined</c> is false.</summary>
    private static readonly T Unknown = (T)Enum.ToObject(typeof(T), -1);

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var value) && Enum.IsDefined(value) ? value : Unknown;
            case JsonTokenType.Number when reader.TryGetInt32(out var number):
                return (T)Enum.ToObject(typeof(T), number);
            default:
                // An object or a list is read to its end: a converter that stops early makes the whole file broken (second
                // pass of the code review WP-28).
                reader.Skip();
                return Unknown;
        }
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(JsonNamingPolicy.CamelCase.ConvertName(value.ToString()));
    }
}
