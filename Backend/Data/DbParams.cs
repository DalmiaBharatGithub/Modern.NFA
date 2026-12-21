using System.Data;

namespace NFA.Api.Data;

/// <summary>
/// Explicit parameter bag. Use <see cref="AddList{T}"/> for SQL IN (...) lists – each element becomes its own parameter.
/// Anonymous objects are also accepted by the executor (property name = parameter name).
/// </summary>
public sealed class DbParams
{
    internal readonly List<(string Name, object? Value, DbType? Type, int? Size)> Items = [];

    public DbParams Add(string name, object? value, DbType? type = null, int? size = null)
    {
        Items.Add((name.TrimStart('@'), value, type, size));
        return this;
    }

    /// <summary>Adds @name0, @name1 … and returns the "@name0,@name1" text for an IN clause ("NULL" when empty).</summary>
    public string AddList<T>(string name, IEnumerable<T> values)
    {
        var names = new List<string>();
        var i = 0;
        foreach (var v in values)
        {
            var p = $"{name.TrimStart('@')}{i++}";
            Items.Add((p, v, null, null));
            names.Add("@" + p);
        }
        return names.Count == 0 ? "NULL" : string.Join(",", names);
    }
}
