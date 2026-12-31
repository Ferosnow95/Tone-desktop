using System.Collections;
using System.Runtime.CompilerServices;

namespace Tone.Core;

/// <summary>A read-only list that compares by content, so records holding one do too.</summary>
[CollectionBuilder(typeof(EqList), nameof(EqList.Create))]
public sealed class EqList<T> : IReadOnlyList<T>, IEquatable<EqList<T>>
{
    private readonly T[] _a;
    internal EqList(T[] a) => _a = a;
    public static readonly EqList<T> Empty = new([]);
    public T this[int i] => _a[i];
    public int Count => _a.Length;
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_a).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _a.GetEnumerator();
    public bool Equals(EqList<T>? o) => o != null && _a.AsSpan().SequenceEqual(o._a, EqualityComparer<T>.Default);
    public override bool Equals(object? o) => Equals(o as EqList<T>);
    public override int GetHashCode() { var h = new HashCode(); foreach (var x in _a) h.Add(x); return h.ToHashCode(); }
}

public static class EqList
{
    public static EqList<T> Create<T>(ReadOnlySpan<T> a) => new(a.ToArray());
    public static EqList<T> ToEqList<T>(this IEnumerable<T> s) => new(s.ToArray());
}

/// <summary>A read-only map that keeps insertion order and compares by content.</summary>
public sealed class EqMap<TK, TV> : IReadOnlyDictionary<TK, TV>, IEquatable<EqMap<TK, TV>> where TK : notnull
{
    private readonly List<KeyValuePair<TK, TV>> _order = [];
    private readonly Dictionary<TK, TV> _d = [];
    public EqMap() { }
    public EqMap(IEnumerable<KeyValuePair<TK, TV>> s) { foreach (var (k, v) in s) Put(k, v); }
    public static readonly EqMap<TK, TV> Empty = new();
    private void Put(TK k, TV v)
    {
        if (_d.ContainsKey(k)) _order[_order.FindIndex(p => EqualityComparer<TK>.Default.Equals(p.Key, k))] = new(k, v);
        else _order.Add(new(k, v));
        _d[k] = v;
    }
    public EqMap<TK, TV> With(TK k, TV v) { var m = new EqMap<TK, TV>(_order); m.Put(k, v); return m; }
    public TV this[TK k] => _d[k];
    public IEnumerable<TK> Keys => _order.Select(p => p.Key);
    public IEnumerable<TV> Values => _order.Select(p => p.Value);
    public int Count => _order.Count;
    public bool ContainsKey(TK k) => _d.ContainsKey(k);
    public bool TryGetValue(TK k, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TV v) => _d.TryGetValue(k, out v);
    public IEnumerator<KeyValuePair<TK, TV>> GetEnumerator() => _order.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _order.GetEnumerator();
    public bool Equals(EqMap<TK, TV>? o) => o != null && o.Count == Count && _d.All(p => o._d.TryGetValue(p.Key, out var v) && EqualityComparer<TV>.Default.Equals(p.Value, v));
    public override bool Equals(object? o) => Equals(o as EqMap<TK, TV>);
    public override int GetHashCode() => _d.Keys.Aggregate(0, (h, k) => h ^ k.GetHashCode());
}
