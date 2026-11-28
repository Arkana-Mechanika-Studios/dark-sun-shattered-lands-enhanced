using DarkSun.Core.Scripting;

namespace DarkSun.Core.Objects;

/// <summary>
/// The search behind the Search opcode: for an object (or each party member) it takes the references in a range of the
/// object's record, walks the graph of objects each one leads to, reads a field of every object reached, and folds the
/// values into seven results, of which the test picks one.
/// </summary>
// orig: vm_search_fields exe 0xA0C8 (the part after the operands), object_collect_values exe 0xD9A4,
// object_collect_graph exe 0xDA6B, the child pusher exe 0xDC15, its stack exe 0xDBC0 and 0xDC96, and
// object_accumulate_field exe 0xDD04; tests: ObjectSearchTests, WorldSearchReplayTests
public sealed class ObjectSearch(ObjectStore store)
{
    private const int Tests = 7;
    private const byte FirstPlainType = 0x10;

    // orig: the template at DS:ac3156 the results start as: minimum 99999999, then six zeros
    private static readonly int[] InitialResults = [99_999_999, 0, 0, 0, 0, 0, 0];

    /// <summary>The query's result: the chosen test's value, reduced over the party if the object is the party.</summary>
    // DIVERGENCE: a test above 6 reads the original's stack past its results; here it is refused
    public int Run(ObjectSearchQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Test >= Tests)
        {
            throw new ScriptUnsupportedException($"Search test {query.Test} is not one of the seven tests.");
        }
        var party = (short)query.Object == ScriptSelector.Party;
        var current = party || (short)query.Object < 0 ? ObjectStore.NoObject : (short)query.Object;
        var result = query.Test == 0 ? int.MaxValue : 0;
        var first = true;
        while (true)
        {
            if (party)
            {
                current = store.Party.Next(store, current);
            }
            else if (!first)
            {
                break;
            }
            if (current == ObjectStore.NoObject)
            {
                break;
            }
            first = false;
            result = Reduce(query.Test, result, current, query);
        }
        return result;
    }

    /// <summary>Folds one object's result into the running one: minimum, maximum, sum (also of counts) or bitwise or.</summary>
    // orig: the switch of vm_search_fields (jump table cs:0B04: tests 0, 1, 2 and 3, 4 to 6)
    private int Reduce(byte test, int result, int obj, ObjectSearchQuery query)
    {
        var from = query.Start == 0 ? 0 : store.Layout.Offset(store.Entry(obj).Kind, query.Start);
        var to = query.End == 0 ? 1 : store.Layout.Offset(store.Entry(obj).Kind, query.End);
        if (from < 0 || to < 0)
        {
            return result;
        }
        var value = CollectValues(obj, from, to, query);
        return test switch
        {
            0 => Math.Min(result, value),
            1 => Math.Max(result, value),
            2 or 3 => unchecked(result + value),
            _ => result | value,
        };
    }

    /// <summary>
    /// Collects over the references in the byte range [from, to) of an object's record, two bytes at a time (the object
    /// itself when from is 0), and returns the chosen result.
    /// </summary>
    // orig: object_collect_values exe 0xD9A4 matched
    // C: with from 0 the range is not read; the object itself is collected once for every two bytes of the range
    // orig: sub_185A4 exe 0xD9A4
    internal int CollectValues(int obj, int from, int to, ObjectSearchQuery query)
    {
        var results = (int[])InitialResults.Clone();
        for (var at = from; at < to; at += 2)
        {
            var reference = from != 0 ? store.ReadWordAt(obj, at) : obj;
            if (reference != ObjectStore.NoObject)
            {
                CollectGraph(reference, query, results);
            }
        }
        return results[query.Test];
    }

    /// <summary>
    /// Reads the query's field of an object, accumulates it, then does the same for every object it leads to through
    /// its kind's traversal descriptor (depth first, on a stack of 32).
    /// </summary>
    // orig: object_collect_graph exe 0xDA6B (symbolic assembly)
    // C: when the path is keyed (below 0) the second path field is read only if the first field's value equals the key;
    // otherwise the read fails with error -1, and the walk goes on
    // UNCERTAIN: the original's path array and walk stack start as stack garbage; the words past the path read as 0 here
    // and the stack's entries start as 0
    internal void CollectGraph(int obj, ObjectSearchQuery query, int[] results)
    {
        var stack = new ObjectGraph.Stack(store);
        var kind = store.Entry(obj).Kind;
        var comparison = query.Comparison;
        while (true)
        {
            int value;
            if (query.PathMode == 0)
            {
                value = store.ReadField(obj, PathWord(query, 0));
            }
            else if (query.PathMode > 0)
            {
                value = store.ReadPath(obj, query.Path.Select(w => (byte)w).ToArray(), query.PathMode);
            }
            else
            {
                value = store.ReadField(obj, PathWord(query, 0));
                if (query.Comparison == value)
                {
                    value = store.ReadField(obj, PathWord(query, 1));
                    comparison = PathWord(query, 2);
                }
                else
                {
                    store.LastError = -1;
                }
            }
            Accumulate(value, results, comparison);
            ObjectGraph.PushChildren(store, obj, query.PathMode, stack, 0);
            obj = stack.Pop(out var field, out _);
            var type = store.Layout.Type(field);
            if (type == ObjectStore.NextItemType)
            {
                // a next-item link is a record index of the kind being walked: it is made a handle in the reference slot
                store.SetEntry(ObjectStore.ReferenceHandle, kind, obj);
                obj = ObjectStore.ReferenceHandle;
            }
            else if (type >= FirstPlainType && obj != ObjectStore.NoObject)
            {
                kind = store.Entry(obj).Kind;
            }
            if (obj == ObjectStore.NoObject)
            {
                return;
            }
        }
    }

    /// <summary>The path word at an index (0 past what the reader collected).</summary>
    private static int PathWord(ObjectSearchQuery query, int index) => index < query.Path.Count ? query.Path[index] : 0;

    /// <summary>Folds a value read into the seven results, unless the read failed.</summary>
    // orig: object_accumulate_field exe 0xDD04 matched
    internal void Accumulate(int value, int[] results, int comparison)
    {
        if (store.LastError != 0)
        {
            return;
        }
        results[0] = Math.Min(results[0], value);
        results[1] = Math.Max(results[1], value);
        results[2] = unchecked(results[2] + value);
        results[3]++;
        if (value == comparison)
        {
            results[4] = 1;
        }
        if (value > comparison)
        {
            results[5] = 1;
        }
        if (value < comparison)
        {
            results[6] = 1;
        }
    }
}
