using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NativeScreen.Core;

/// <summary>
/// A JSON value whose object keys keep the order they were given, for text the user reads in a diff
/// (spec/06 ADR-112, OrderedJSON in MCPAgentInstaller.swift).
/// </summary>
public abstract record OrderedJson
{
    public sealed record Str(string Value) : OrderedJson;

    public sealed record Bool(bool Value) : OrderedJson;

    public sealed record Arr(IReadOnlyList<OrderedJson> Items) : OrderedJson
    {
        public bool Equals(Arr? other) => other is not null && Items.SequenceEqual(other.Items);

        public override int GetHashCode() => Items.Count;
    }

    public sealed record Obj(IReadOnlyList<KeyValuePair<string, OrderedJson>> Members) : OrderedJson
    {
        public bool Equals(Obj? other) => other is not null && Members.Count == other.Members.Count
            && Members.Zip(other.Members).All(pair => pair.First.Key == pair.Second.Key && pair.First.Value == pair.Second.Value);

        public override int GetHashCode() => Members.Count;
    }

    public static Obj Object(params (string Key, OrderedJson Value)[] members) =>
        new(members.Select(member => new KeyValuePair<string, OrderedJson>(member.Key, member.Value)).ToList());

    public static Arr Array(params OrderedJson[] items) => new(items);

    /// <summary>Pretty text. Arrays of plain values stay on one line; <paramref name="indent"/> is the indentation of the line the value starts on.</summary>
    public string Text(string indent, string unit, string newline = "\n")
    {
        switch (this)
        {
            case Str s:
                return Quote(s.Value);
            case Bool b:
                return b.Value ? "true" : "false";
            case Arr a when a.Items.All(item => item is not Obj and not Arr):
                return "[" + string.Join(", ", a.Items.Select(item => item.Text(indent, unit, newline))) + "]";
            case Arr a:
            {
                var inner = indent + unit;
                return "[" + newline + string.Join("," + newline, a.Items.Select(item => inner + item.Text(inner, unit, newline))) + newline + indent + "]";
            }

            case Obj o when o.Members.Count == 0:
                return "{}";
            case Obj o:
            {
                var inner = indent + unit;
                return "{" + newline
                    + string.Join("," + newline, o.Members.Select(member => inner + Quote(member.Key) + ": " + member.Value.Text(inner, unit, newline)))
                    + newline + indent + "}";
            }

            default:
                throw new InvalidOperationException();
        }
    }

    /// <summary>The same value with every object's keys sorted, to compare values whatever their key order.</summary>
    public OrderedJson SortedKeys() => this switch
    {
        Arr a => new Arr(a.Items.Select(item => item.SortedKeys()).ToList()),
        Obj o => new Obj(o.Members.Select(member => new KeyValuePair<string, OrderedJson>(member.Key, member.Value.SortedKeys()))
            .OrderBy(member => member.Key, StringComparer.Ordinal).ToList()),
        _ => this
    };

    /// <summary>Reads a parsed value, or null for one this type cannot hold (numbers, null): such a value never matches.</summary>
    public static OrderedJson? From(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                return new Str(element.GetString() ?? "");
            case JsonValueKind.True:
                return new Bool(true);
            case JsonValueKind.False:
                return new Bool(false);
            case JsonValueKind.Array:
            {
                var items = new List<OrderedJson>();
                foreach (var item in element.EnumerateArray())
                {
                    if (From(item) is not { } value)
                    {
                        return null;
                    }

                    items.Add(value);
                }

                return new Arr(items);
            }

            case JsonValueKind.Object:
            {
                var members = new List<KeyValuePair<string, OrderedJson>>();
                foreach (var property in element.EnumerateObject())
                {
                    if (From(property.Value) is not { } value)
                    {
                        return null;
                    }

                    members.Add(new(property.Name, value));
                }

                return new Obj(members);
            }

            default:
                return null;
        }
    }

    public static string Quote(string text)
    {
        var builder = new StringBuilder("\"");
        foreach (var c in text)
        {
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case < ' ': builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); break;
                default: builder.Append(c); break;
            }
        }

        return builder.Append('"').ToString();
    }
}
