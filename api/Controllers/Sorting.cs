using System.Linq.Expressions;

namespace SivayaanCrm.Api.Controllers;

/// <summary>Column sorting for list endpoints: <c>?sort=&lt;column&gt;&amp;dir=asc|desc</c>.
/// Empty values (null) always go last, whichever direction. Unknown columns fall back to the list's default order.</summary>
public static class Sorting
{
    public static bool Desc(string? dir) => string.Equals(dir, "desc", StringComparison.OrdinalIgnoreCase);

    /// <summary>Wraps a typed key selector so keys of different types can share one dictionary.</summary>
    public static LambdaExpression Key<T, TKey>(Expression<Func<T, TKey>> key) => key;

    /// <summary>Sorts a database query by a named column; <paramref name="tieBreak"/> keeps paging stable.</summary>
    public static IQueryable<T> Apply<T>(IQueryable<T> q, string? sort, string? dir, IReadOnlyDictionary<string, LambdaExpression> keys,
        Func<IQueryable<T>, IQueryable<T>> fallback, LambdaExpression tieBreak)
    {
        if (string.IsNullOrEmpty(sort) || !keys.TryGetValue(sort, out var key)) return fallback(q);
        var desc = Desc(dir);
        IOrderedQueryable<T> ordered;
        var type = key.ReturnType;
        // Text sorts ignore case (SQLite compares bytes otherwise, putting "apple" after "Zebra").
        if (type == typeof(string))
            key = Expression.Lambda(Expression.Call(key.Body, typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)!), key.Parameters);
        if (!type.IsValueType || Nullable.GetUnderlyingType(type) != null)
        {
            // (value == null) ascending puts empty values last, then the value itself.
            var isNull = Expression.Lambda(Expression.Equal(key.Body, Expression.Constant(null, type)), key.Parameters);
            ordered = Call<T>("OrderBy", q, isNull);
            ordered = Call<T>(desc ? "ThenByDescending" : "ThenBy", ordered, key);
        }
        else ordered = Call<T>(desc ? "OrderByDescending" : "OrderBy", q, key);
        return Call<T>("ThenBy", ordered, tieBreak);
    }

    static IOrderedQueryable<T> Call<T>(string method, IQueryable<T> q, LambdaExpression key) =>
        (IOrderedQueryable<T>)typeof(Queryable).GetMethods()
            .Single(m => m.Name == method && m.GetParameters().Length == 2)
            .MakeGenericMethod(typeof(T), key.ReturnType)
            .Invoke(null, [q, key])!;

    /// <summary>Sorts rows already in memory by a named column. Text compares case-insensitively.</summary>
    public static IEnumerable<T> Apply<T>(IEnumerable<T> rows, string? sort, string? dir, IReadOnlyDictionary<string, Func<T, object?>> keys)
    {
        if (string.IsNullOrEmpty(sort) || !keys.TryGetValue(sort, out var key)) return rows;
        var sign = Desc(dir) ? -1 : 1;
        // Pair each row with its position so equal values keep their original order (a stable sort).
        var list = rows.Select((r, i) => (r, i, k: key(r))).ToList();
        list.Sort((a, b) =>
        {
            if (a.k is null || b.k is null) return a.k is null && b.k is null ? a.i - b.i : a.k is null ? 1 : -1;
            var c = a.k is string sx && b.k is string sy ? string.Compare(sx, sy, StringComparison.OrdinalIgnoreCase) : Comparer<object>.Default.Compare(a.k, b.k);
            return c != 0 ? sign * c : a.i - b.i;
        });
        return list.Select(x => x.r);
    }

    /// <summary>Builds the column map for in-memory rows (works with anonymous row types).</summary>
    public static Dictionary<string, Func<T, object?>> Keys<T>(IEnumerable<T> rows, params (string name, Func<T, object?> key)[] keys) =>
        keys.ToDictionary(k => k.name, k => k.key);

    /// <summary>Priority as a rank (Critical first) so it sorts by urgency, not alphabetically.</summary>
    public static int PriorityRank(string? p) => p switch { "Critical" => 0, "High" => 1, "Medium" => 2, "Low" => 3, _ => 4 };
}
