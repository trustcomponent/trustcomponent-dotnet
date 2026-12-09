using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace TrustComponent.Client
{
    /// <summary>Reads a value this SDK does not know yet as UnknownDefaultOpenApi instead of failing the call.</summary>
    public class UnknownTolerantStringEnumConverter : StringEnumConverter
    {
        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            try
            {
                return base.ReadJson(reader, objectType, existingValue, serializer);
            }
            catch (JsonSerializationException)
            {
                return Enum.Parse(Nullable.GetUnderlyingType(objectType) ?? objectType, "UnknownDefaultOpenApi");
            }
        }
    }
}
