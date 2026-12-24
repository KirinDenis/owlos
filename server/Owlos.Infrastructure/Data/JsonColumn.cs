using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Owlos.Infrastructure.Data;

/// <summary>
/// A list kept as one jsonb column (a controller's wiring, a dashboard's
/// tiles): it is always read, checked and written whole. The JSON is the
/// web's: camelCase names.
/// </summary>
public static class JsonColumn
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static ValueConverter<IReadOnlyList<T>, string> Converter<T>() =>
        new(list => JsonSerializer.Serialize(list, Json),
            text => JsonSerializer.Deserialize<List<T>>(text, Json) ?? new List<T>());

    /// <summary>Two lists are the same when their JSON is.</summary>
    public static ValueComparer<IReadOnlyList<T>> Comparer<T>() =>
        new((a, b) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json),
            list => JsonSerializer.Serialize(list, Json).GetHashCode(),
            list => JsonSerializer.Deserialize<List<T>>(JsonSerializer.Serialize(list, Json), Json) ?? new List<T>());
}
