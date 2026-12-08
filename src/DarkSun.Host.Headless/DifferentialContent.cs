using System.Text.Json.Nodes;
using DarkSun.Content.Graphics;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>Product-method adapter for the image-resource differential batch (the recorder (not published), contracts/differential/content-v1-3): the recolour, the frame removal and the leading dword, each run on the case's whole observed resource.</summary>
// orig: content_* entries (sub_20FA4, sub_5E2AD, sub_1FF17); tests: DifferentialContentTests
internal static class DifferentialContent
{
    public static bool Supports(string key) => key.StartsWith("content_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var resource = Bytes(s, "resource");
        switch (key)
        {
            case "content_recolor":
                var table = Bytes(s, "table");
                var before = (byte[])table.Clone();
                BitmapRecolor.Apply(resource, table);
                if (!before.AsSpan().SequenceEqual(table))
                {
                    throw new InvalidDataException("The recolour changed its table.");
                }
                break;
            case "content_frame_removal":
                BitmapFrameRemoval.Remove(resource, checked((ushort)ReadNumber(a, "frame")));
                break;
            case "content_leading":
                return Bitmap.Read(resource).Leading;
            default:
                throw new NotSupportedException("Unknown function " + key);
        }
        PutNumbers(s, "resource", resource.Select(b => (int)b));
        return 0;
    }

    private static byte[] Bytes(JsonObject s, string name) => s[name]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();
}
