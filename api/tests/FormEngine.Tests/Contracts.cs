using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClinicIntake.FormEngine.Tests;

/// <summary>The shared files in <c>contracts/</c>, copied beside the tests.</summary>
internal static class Contracts
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "contracts");

    public static JsonNode Read(string path) => JsonNode.Parse(File.ReadAllBytes(Path.Combine(Root, path)))!;

    public static IEnumerable<string> List(string folder) => Directory
        .EnumerateFiles(Path.Combine(Root, folder), "*.json", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/'))
        .Order(StringComparer.Ordinal);

    public static T As<T>(this JsonNode? node) => node.Deserialize<T>(FormJson.Options)!;

    public static byte[] Bytes(this JsonNode? node) => JsonSerializer.SerializeToUtf8Bytes(node);

    /// <summary>The valid form of the shape cases, with other items.</summary>
    public static JsonNode FormWith(JsonNode items)
    {
        var form = Read("fixtures/definitions/shape.json")["base"]!;
        form["item"] = items.DeepClone();
        return form;
    }
}
