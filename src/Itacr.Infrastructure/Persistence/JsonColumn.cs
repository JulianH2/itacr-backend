using System.Text.Json;

namespace Itacr.Infrastructure.Persistence;

/// <summary>Reads the JSON arrays that the procedures return as text columns.</summary>
internal static class JsonColumn
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>The items of the array in <paramref name="json"/>; empty when the column is null or holds the JSON null.</summary>
    public static List<T> ReadList<T>(string? json) =>
        json is null ? [] : JsonSerializer.Deserialize<List<T>>(json, Options) ?? [];
}
