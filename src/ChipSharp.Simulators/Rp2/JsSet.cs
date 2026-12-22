using System.Collections;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// JavaScript's Set, as the ported rp2040js code keeps its listeners in one (a pin's listeners, the chip's clock
/// listeners), so that they are called in the same order and with the same calls: items in the order they were added
/// (ECMA-262's Set keeps a list of its entries); one already there is not added again; an item added while the set is
/// being iterated is reached by that iteration, and one deleted before its turn is not; one deleted and added again goes
/// to the end. Items are compared as .NET compares them (a delegate equals another of the same method and target), where
/// JavaScript compares functions by identity: the same lambda evaluated twice is two functions in JavaScript, but C# can
/// give a lambda that captures nothing as the same delegate each time.
/// </summary>
public sealed class JsSet<T> : IEnumerable<T>
    where T : class
{
    // the entries in insertion order; a deleted one is null while an iteration is going on, so that the others keep their
    // places, and taken out once none is
    private readonly List<T?> _entries = [];
    private int _iterations;
    private bool _holes;

    /// <summary>The number of items: JavaScript's set.size.</summary>
    public int Size { get; private set; }

    /// <summary>JavaScript's set.add: the item at the end, unless it is there already.</summary>
    public JsSet<T> Add(T item)
    {
        if (IndexOf(item) < 0)
        {
            _entries.Add(item);
            Size++;
        }

        return this;
    }

    /// <summary>JavaScript's set.delete: whether the item was there.</summary>
    public bool Delete(T item)
    {
        var index = IndexOf(item);
        if (index < 0)
        {
            return false;
        }

        Size--;
        if (_iterations > 0)
        {
            _entries[index] = null;
            _holes = true;
        }
        else
        {
            _entries.RemoveAt(index);
        }

        return true;
    }

    /// <summary>JavaScript's set.has.</summary>
    public bool Has(T item) => IndexOf(item) >= 0;

    /// <summary>JavaScript's set.clear.</summary>
    public void Clear()
    {
        if (_iterations > 0)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                _entries[i] = null;
            }

            _holes = true;
        }
        else
        {
            _entries.Clear();
        }

        Size = 0;
    }

    /// <summary>The items in JavaScript's order, as for (const item of set) reaches them.</summary>
    public IEnumerator<T> GetEnumerator()
    {
        _iterations++;
        try
        {
            // the count is read at each step, so an item added during the iteration is reached
            for (var i = 0; i < _entries.Count; i++)
            {
                if (_entries[i] is { } item)
                {
                    yield return item;
                }
            }
        }
        finally
        {
            _iterations--;
            if (_iterations == 0 && _holes)
            {
                _entries.RemoveAll(entry => entry is null);
                _holes = false;
            }
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private int IndexOf(T item)
    {
        var comparer = EqualityComparer<T>.Default;
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i] is { } entry && comparer.Equals(entry, item))
            {
                return i;
            }
        }

        return -1;
    }
}
