using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace BiSGear.Core;

public sealed record Origin(IReadOnlyList<string> Duties, string Note = "", bool Gone = false)
{
    public static readonly Origin None = new([]);
}

public static class Origins
{
    public static IReadOnlyDictionary<uint, Origin> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateObject().ToDictionary(entry => uint.Parse(entry.Name), entry => new Origin(
            entry.Value.TryGetProperty("duty", out var duties) ? duties.EnumerateArray().Select(d => d.GetString()!).ToList() : [],
            entry.Value.TryGetProperty("note", out var note) ? note.GetString()! : "",
            entry.Value.TryGetProperty("gone", out var gone) && gone.GetBoolean()));
    }
}
