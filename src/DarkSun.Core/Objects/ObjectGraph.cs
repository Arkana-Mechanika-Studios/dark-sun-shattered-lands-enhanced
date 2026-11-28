namespace DarkSun.Core.Objects;

/// <summary>
/// The walk over the graph of objects an object leads to (a combatant to its character and equipment, an item to the next
/// item and to what it holds): the child pusher and the stack of objects still to visit, which the Search opcode and the
/// contents lists share.
/// </summary>
// orig: the child pusher exe 0xDC15 (symbolic assembly), the push exe 0xDC96 and the pop exe 0xDBC0 (matched); tests:
// ObjectSearchTests, ObjectContentsTests
public static class ObjectGraph
{
    private const int StackSize = 32;

    /// <summary>
    /// Pushes the objects an object's fields lead to: the kind's descriptor from its highest index down (only indexes 1
    /// and 0 for a positive path mode), skipping field 0 and fields holding no object (9999). Each is pushed with the field that
    /// led to it and a tag the caller chooses.
    /// </summary>
    // C: a field that cannot be read gives object 0, which is pushed like any other
    public static void PushChildren(ObjectStore store, int obj, int pathMode, Stack stack, int tag)
    {
        var kind = store.Entry(obj).Kind;
        for (var index = pathMode <= 0 ? store.Layout.HighestEdge(kind) : 1; index >= 0; index--)
        {
            var field = store.Layout.Edge(kind, index);
            if (field == 0)
            {
                continue;
            }
            var child = (short)store.ReadField(obj, field);
            if (child != ObjectStore.NoObject)
            {
                stack.Push(child, field, tag);
            }
        }
    }

    /// <summary>
    /// The walk's stack of objects still to visit, with the field that led to each and the tag it was pushed with. The reference
    /// handle's entry is saved with it, since reading any reference rewrites that entry.
    /// </summary>
    // C: a push on a full stack (31 entries held) overwrites the last entry and sets the overflow flag; a pop on an empty
    // stack still reports the field and tag of entry 0 as it was left
    public sealed class Stack(ObjectStore store)
    {
        private readonly int[] _objects = new int[StackSize];
        private readonly int[] _fields = new int[StackSize];
        private readonly int[] _tags = new int[StackSize];
        private readonly (ObjectKind Kind, int Index)[] _saved = new (ObjectKind, int)[StackSize];
        private int _count;

        // test hooks: the walk stack's depth and entries, so a replay of a recorded entry state (the recorded function entries, sub_18896 exe 0xDC96) can compare them with the
        // original's static stack
        internal int Count => _count;

        internal (int Object, int Field, int Tag) At(int index) => (_objects[index], _fields[index], _tags[index]);

        /// <summary>Pushes the object, field and tag the walk is leaving; for a reference handle the catalog entry is saved too.</summary>
        public void Push(int obj, int field, int tag)
        {
            _objects[_count] = obj;
            _fields[_count] = field;
            _tags[_count] = tag;
            if (obj == ObjectStore.ReferenceHandle)
            {
                _saved[_count] = store.Entry(obj);
            }
            if (_count < StackSize - 1)
            {
                _count++;
            }
            else
            {
                store.TraversalOverflowed = true;
            }
        }

        /// <returns>the object popped, or no object; <paramref name="field"/> and <paramref name="tag"/> are those kept at the new top</returns>
        public int Pop(out int field, out int tag)
        {
            var obj = ObjectStore.NoObject;
            if (_count > 0)
            {
                _count--;
                obj = _objects[_count];
                if (obj == ObjectStore.ReferenceHandle)
                {
                    store.SetEntry(obj, _saved[_count].Kind, _saved[_count].Index);
                }
            }
            field = _fields[_count];
            tag = _tags[_count];
            return obj;
        }
    }
}
