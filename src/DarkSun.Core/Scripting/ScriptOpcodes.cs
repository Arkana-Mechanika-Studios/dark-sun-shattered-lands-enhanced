namespace DarkSun.Core.Scripting;

/// <summary>The script opcodes' names (descriptive names of this rewrite's own choosing, one per slot of the opcode table).</summary>
// orig: opcode table DS:00C0; the names describe what each handler does, they are not the original's
public static class ScriptOpcodes
{
    private static readonly string[] Names =
    [
        "ClearCell", "DivideLong", "DecrementByte", "DecrementWord", "DecrementLong", "IncrementByte", "IncrementWord", "IncrementLong", "ChaseOrder", "BindEventTile",
        "CopyText", "DamagePercent", "AdjustMoney", "AssignVariable", "NotAccumulator", "StoryStatus", "LineOfSight", "MultiplyLong",
        "BranchTo", "CallLocal", "CallGlobal", "ReturnLocal", "LoadCell", "CompareValues", "SetAccumulator", "ReturnGlobal", "NearestObject",
        "VisibleTrigger", "HiddenTrigger", "ClearVisibility", "NegateNameId", "NegateIdName", "TestBits", "GrantExperience", "GameRequest",
        "TraceSource", "OpenShop", "SpawnActors", "Unassigned", "CompareIf", "TraceVariable", "CompareOr", "ClearPicture", "ContinuePrompt",
        "WriteLog", "DamageObject", "TraceLine", "DropItems", "PassTime", "ExitScript", "FetchOrder", "SearchObjects", "NextPartyMember", "StartFight",
        "FleeOrder", "FollowOrder", "AskYesNo", "GiveItems", "GoToObject", "ReadBigNumber", "GoToTile", "ReadOrderKind", "BeginIf", "BeginElse", "SetRecordField",
        "SetOtherObject", "ReadText", "ReadNumber", "ReadMoney", "PartyJoin", "PartyLeave", "LockDoorFlag", "ShowMenu",
        "NextHeldItem", "Unassigned", "TraceParams", "Unassigned", "Unassigned", "Unassigned",
        "PrintText", "PrintValue", "NewLine", "RandomNumber", "Unassigned", "ShowPicture", "Unassigned", "Unassigned",
        "Unassigned", "RollSkill", "RollAbility", "CompareText", "MatchText", "TakeItems", "PlaySound", "Teleport", "PlayMusic",
        "Unassigned", "EndCompare", "WaitOrder", "BeginWhile", "EndWhile", "AttackList", "LookList", "EndIf",
        "MoveTileList", "DoorTileList", "MoveBoxList", "DoorBoxList", "PickupList", "UseList",
        "TalkList", "NoOrdersList", "UseWithList", "Unassigned", "Unassigned", "Unassigned",
        "Unassigned", "Unassigned", "AddByte", "SubtractByte", "MultiplyByte", "DivideByte",
        "AddWord", "SubtractWord", "MultiplyWord", "DivideWord", "AddLong", "SubtractLong",
        "RangeBetween",
    ];

    public static string Name(byte opcode) => opcode < Names.Length ? Names[opcode] : $"Illegal{opcode:X2}";
}
