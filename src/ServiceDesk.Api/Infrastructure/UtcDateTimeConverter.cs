using System.Text.Json;
using System.Text.Json.Serialization;

namespace ServiceDesk.Api.Infrastructure;

/// <summary>
/// Every DateTime the API receives is stored and compared as UTC. A value with an offset ("2026-11-25T10:00:00+03:00")
/// arrives as local time and one without any zone as unspecified; both are turned into UTC here (no zone = UTC), so no
/// service sees a non-UTC value. Output is always written as UTC ("…Z").
/// </summary>
public sealed class UtcDateTimeConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        // "…Z" reads as Utc, "…+03:00" as Local (already shifted to this machine's zone), no zone as Unspecified.
        var value = reader.GetDateTime();
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Kind == DateTimeKind.Local ? value.ToUniversalTime()
            : value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value);
}
