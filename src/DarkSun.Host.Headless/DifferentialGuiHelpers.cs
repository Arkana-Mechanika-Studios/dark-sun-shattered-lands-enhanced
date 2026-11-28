using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DarkSun.Host.Headless;

/// <summary>The helpers the GUI differential adapters (waves 3 and 4) share: reading typed values from a case's JSON, and the quiet-path doubles that reject every external call.</summary>
internal static class DifferentialGuiHelpers
{
    /// <summary>The case's number named <paramref name="name"/>.</summary>
    public static long ReadNumber(JsonObject state, string name) => state[name]!.GetValue<long>();

    /// <summary>The number as a 16-bit value; an overflow throws.</summary>
    public static short ReadShort(JsonObject state, string name) => checked((short)ReadNumber(state, name));

    /// <summary>The number as an unsigned 32-bit value; an overflow throws.</summary>
    public static uint ReadUInt(JsonObject state, string name) => checked((uint)ReadNumber(state, name));

    /// <summary>The array of numbers as 16-bit values.</summary>
    public static short[] ReadWords(JsonObject state, string name) => state[name]!.AsArray().Select(x => checked((short)x!.GetValue<long>())).ToArray();

    /// <summary>Writes the numbers as the case's array named <paramref name="name"/>.</summary>
    public static void PutNumbers(JsonObject state, string name, IEnumerable<int> values) => state[name] = JsonSerializer.SerializeToNode(values.ToArray());

    /// <summary>A double of an interface that rejects every call (<see cref="RejectCalls"/>).</summary>
    public static T Reject<T>() where T : class => DispatchProxy.Create<T, RejectCalls>();

    /// <summary>A snapshot of an object's owned state, leaving out the named fields and every field that holds a rejecting double.</summary>
    public static string Snapshot(object value, params string[] omitted) => DifferentialOwnedState.Snapshot(value,
        omitted.Concat(value.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(f => f.GetValue(value) is RejectCalls).Select(f => f.Name)).ToArray());

    /// <summary>Sets a property by name.</summary>
    public static void SetProperty(object target, string name, object value) => target.GetType().GetProperty(name)!.SetValue(target, value);

    /// <summary>The object a handle number stands for: null for 0.</summary>
    public static object? Token(uint value) => value == 0 ? null : value;

    /// <summary>The handle number of a token: 0 for null.</summary>
    public static uint Pointer(object? value) => value is null ? 0 : (uint)value;
}
