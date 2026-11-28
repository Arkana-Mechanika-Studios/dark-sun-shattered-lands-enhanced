namespace DarkSun.Content.Records;

/// <summary>
/// One object as an RDFF chain (a CHAR chunk of CHARSAVE.GFF, an RDFF chunk of SEGOBJEX.GFF): its combat record, its
/// character record and its items, typed, plus every other block kept as read. <see cref="ToChunk"/> rebuilds the
/// chain from the typed records, so a byte-identical chunk checks the record codecs, not a copy.
/// </summary>
/// <param name="Layout">every block in chain order; typed blocks with empty payloads (their bytes come from the typed
/// records), others (markers, unknown types) with their bytes</param>
public sealed record RdffObject(int Id, CombatantRecord? Combatant, CharacterRecord? Character, IReadOnlyList<ItemRecord> Items,
    IReadOnlyList<RdffRecord> Layout)
{
    public static RdffObject Read(int id, ReadOnlySpan<byte> chunk)
    {
        CombatantRecord? combatant = null;
        CharacterRecord? character = null;
        var items = new List<ItemRecord>();
        var layout = new List<RdffRecord>();
        foreach (var r in RdffChain.Parse(chunk))
        {
            if (r.Action != RdffRecord.EndAction && r.Type == RdffRecord.CombatantType && combatant is null
                && r.Payload.Length == CombatantRecord.Size)
            {
                combatant = CombatantRecord.Read(r.Payload);
                layout.Add(r with { Payload = [] });
            }
            else if (r.Action != RdffRecord.EndAction && r.Type == RdffRecord.CharacterType && character is null
                && r.Payload.Length == CharacterRecord.Size)
            {
                character = CharacterRecord.Read(r.Payload);
                layout.Add(r with { Payload = [] });
            }
            else if (r.Action != RdffRecord.EndAction && r.Type == RdffRecord.ItemType && r.Payload.Length == ItemRecord.Size)
            {
                items.Add(ItemRecord.Read(r.Payload));
                layout.Add(r with { Payload = [] });
            }
            else
            {
                layout.Add(r);                       // markers and blocks not interpreted: kept with their bytes
            }
        }
        return new RdffObject(id, combatant, character, items, layout);
    }

    public byte[] ToChunk()
    {
        var items = Items.GetEnumerator();
        var combatant = Combatant;
        var character = Character;
        var records = new List<RdffRecord>(Layout.Count);
        foreach (var h in Layout)
        {
            if (h.Action == RdffRecord.EndAction || h.Payload.Length != 0)
            {
                records.Add(h);
            }
            else if (h.Type == RdffRecord.CombatantType && combatant is not null)
            {
                records.Add(h with { Payload = combatant.ToBytes() });
                combatant = null;
            }
            else if (h.Type == RdffRecord.CharacterType && character is not null)
            {
                records.Add(h with { Payload = character.ToBytes() });
                character = null;
            }
            else if (h.Type == RdffRecord.ItemType && items.MoveNext())
            {
                records.Add(h with { Payload = items.Current.ToBytes() });
            }
            else
            {
                records.Add(h);                      // an empty block of a typed kind (a zero-length marker)
            }
        }
        if (items.MoveNext())
        {
            throw new InvalidOperationException("More items than item blocks.");
        }
        return RdffChain.Encode(records);
    }
}
