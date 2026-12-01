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

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var value) && Enum.IsDefined(value) ? value : Unknown,
        JsonTokenType.Number when reader.TryGetInt32(out var number) => (T)Enum.ToObject(typeof(T), number),
        _ => Unknown,
    };

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(JsonNamingPolicy.CamelCase.ConvertName(value.ToString()));
    }
}
