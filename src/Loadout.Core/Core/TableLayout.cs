using System.Text.Json;

namespace Loadout.Core;

/// <summary>
/// What a table remembers between runs: its column order and the widths the user set by hand,
/// by column id. Stored as <c>{"order":["art","discId",...],"widths":{"title":340}}</c>, with
/// <c>"shown":{"cover":false,"folder":true}</c> once the user showed or hid a column.
/// </summary>
public sealed record TableLayout(IReadOnlyList<string> Order, IReadOnlyDictionary<string, double> Widths)
{
    /// <summary>
    /// The columns the user showed (true) or hid (false), by id; the others are as the table has them at first, as every
    /// column of a layout stored before columns could be hidden is.
    /// </summary>
    public IReadOnlyDictionary<string, bool> Shown { get; init; } = new Dictionary<string, bool>();

    /// <summary>Whether the column shows: as the user left it, else <paramref name="atFirst"/>.</summary>
    public bool Shows(string id, bool atFirst)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Shown.TryGetValue(id, out var shown) ? shown : atFirst;
    }

    /// <summary>
    /// Every column's id in its place, after the user moved one of those shown: <paramref name="shown"/> in its order, each
    /// hidden one after the column it followed in <paramref name="before"/> (or the nearest before that), or first.
    /// </summary>
    public static IReadOnlyList<string> WithHidden(IReadOnlyList<string> before, IReadOnlyList<string> shown)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(shown);
        var order = shown.ToList();
        for (var at = 0; at < before.Count; at++)
        {
            if (order.Contains(before[at], StringComparer.Ordinal))
            {
                continue;
            }

            // The nearest before it, which is in the new order already, as each hidden one is put there in turn.
            var after = at == 0 ? -1 : order.IndexOf(before[at - 1]);
            order.Insert(after + 1, before[at]);
        }

        return order;
    }

    public string ToJson() => JsonSerializer.Serialize(new Stored { Order = [.. Order], Widths = new Dictionary<string, double>(Widths), Shown = Shown.Count == 0 ? null : new Dictionary<string, bool>(Shown) });

    /// <summary>Null when the text is missing or not a layout.</summary>
    public static TableLayout? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(json);
            if (stored is null)
            {
                return null;
            }

            var widths = (stored.Widths ?? [])
                .Where(pair => double.IsFinite(pair.Value) && pair.Value > 0)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            return new TableLayout((stored.Order ?? []).Where(id => !string.IsNullOrEmpty(id)).ToArray(), widths) { Shown = stored.Shown ?? [] };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The ids in the saved order. Ids the table no longer has are dropped, and ids the saved
    /// order lacks keep their default place after the ones it names.
    /// </summary>
    public IReadOnlyList<string> Arrange(IReadOnlyList<string> defaultOrder)
    {
        ArgumentNullException.ThrowIfNull(defaultOrder);
        var known = Order.Where(defaultOrder.Contains).Distinct(StringComparer.Ordinal).ToList();
        known.AddRange(defaultOrder.Where(id => !known.Contains(id, StringComparer.Ordinal)));
        return known;
    }

    private sealed class Stored
    {
        [System.Text.Json.Serialization.JsonPropertyName("order")]
        public List<string>? Order { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("widths")]
        public Dictionary<string, double>? Widths { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("shown")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, bool>? Shown { get; set; }
    }
}
