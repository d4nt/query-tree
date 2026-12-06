using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QueryTree.Engine
{
    /// <summary>
    /// Central JSON entry point for the Engine. Query JSON stores enum values as
    /// numeric strings (e.g. "AggFunctions": ["1"]), so the options below accept
    /// both numbers and numeric strings for enums and integral types.
    /// </summary>
    public static class EngineJson
    {
        public static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            NumberHandling = JsonNumberHandling.AllowReadingFromString
        };

        static EngineJson()
        {
            Options.Converters.Add(new StringNumberEnumConverter<AggregationFunction>());
            Options.Converters.Add(new StringNumberEnumConverter<GroupByFunction>());
            Options.Converters.Add(new StringNumberEnumConverter<FilterOperator>());
            Options.Converters.Add(new StringNumberEnumConverter<JoinType>());
            Options.Converters.Add(new StringNumberEnumConverter<ExtractStartTypes>());
            Options.Converters.Add(new StringNumberEnumConverter<ExtractEndTypes>());
        }

        public static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
    }

    /// <summary>
    /// Reads enum values from either JSON numbers (1) or numeric strings ("1").
    /// </summary>
    public class StringNumberEnumConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    return (T)Enum.Parse(typeof(T), reader.GetString());
                case JsonTokenType.Number:
                    return (T)Enum.ToObject(typeof(T), reader.GetInt64());
                default:
                    throw new JsonException($"Unexpected token {reader.TokenType} for enum {typeof(T).Name}");
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            // Query JSON stores enums as numeric strings; preserve that format. ("D" is the
            // enum format for the underlying number: "F0" isn't a valid enum format and threw.)
            writer.WriteStringValue(value.ToString("D"));
        }
    }
}
