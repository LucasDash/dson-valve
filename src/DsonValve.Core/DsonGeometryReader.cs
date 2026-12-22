#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Position = System.Numerics.Vector3;

namespace DsonValve;

public sealed record DsonGeometrySummary(string Id, int VertexCount, int PolygonCount, int TriangleCount, int MaterialGroupCount);
public sealed record DsonDocumentSummary(string AssetType, string Kind, bool IsGzip, int SceneNodeCount,
    int GeometryReferenceCount, IReadOnlyList<DsonGeometrySummary> Geometries);

public readonly record struct DsonPolygon(int Group, int Material, int A, int B, int C, int? D);
public sealed record DsonBaseGeometry(string Id, string Type, IReadOnlyList<Position> Positions,
    IReadOnlyList<string> Groups, IReadOnlyList<string> Materials, IReadOnlyList<DsonPolygon> Faces);

/// <summary>Inspects local DSON documents and reads explicitly selected, embedded base geometry only.</summary>
public static class DsonGeometryReader
{
    private const int MaxFileBytes = 64 * 1024 * 1024;
    private const int MaxDecodedBytes = 128 * 1024 * 1024;
    private const int MaxElements = 1_000_000;
    private const int MaxGroups = 65_536;

    public static DsonDocumentSummary Inspect(string absolutePath)
    {
        using var input = Open(absolutePath);
        return Inspect(input);
    }

    public static DsonDocumentSummary Inspect(Stream input)
    {
        using var document = ReadDocument(input, out var gzip);
        var root = document.RootElement;
        var type = AssetType(root);
        var kind = Classify(type);
        int nodes = 0, references = 0;
        if (FindScene(root, kind, out var scene))
        {
            foreach (var node in ArrayItems(scene, "nodes"))
            {
                nodes++;
                foreach (var geometry in ArrayItems(node, "geometries"))
                {
                    if (geometry.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("A geometry instance must be an object.");
                    if (Optional(geometry, "url", out var url))
                    {
                        _ = NonEmpty(url, "url");
                        references++;
                    }
                }
            }
        }
        var summaries = new List<DsonGeometrySummary>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in ArrayItems(root, "geometry_library"))
        {
            var geometry = ParseGeometry(definition);
            if (!ids.Add(geometry.Id)) throw new InvalidDataException("Duplicate geometry ID in the same library.");
            summaries.Add(new(geometry.Id, geometry.Positions.Count, geometry.Faces.Count,
                geometry.Faces.Sum(face => face.D.HasValue ? 2 : 1), geometry.Materials.Count));
        }
        return new(type, kind, gzip, nodes, references, summaries.AsReadOnly());
    }

    /// <summary>Reads the exact library ID, without treating a scene instance or a preset as a baked mesh.</summary>
    public static DsonBaseGeometry ReadGeometry(string absolutePath, string geometryId)
    {
        using var input = Open(absolutePath);
        return ReadGeometry(input, geometryId);
    }

    public static DsonBaseGeometry ReadGeometry(Stream input, string geometryId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(geometryId);
        using var document = ReadDocument(input, out _);
        var root = document.RootElement;
        var kind = Classify(AssetType(root));
        if (kind is "preset" or "unknown")
            throw new NotSupportedException("A preset or unknown document cannot supply a standalone mesh.");
        _ = FindScene(root, kind, out _);
        DsonBaseGeometry? result = null;
        foreach (var candidate in ArrayItems(root, "geometry_library"))
        {
            if (Text(candidate, "id") != geometryId) continue;
            if (result is not null) throw new InvalidDataException("Selected geometry ID is ambiguous.");
            result = ParseGeometry(candidate);
        }
        if (result is null) throw new InvalidDataException("The requested geometry is not embedded in this document.");
        if (result.Faces.Count == 0) throw new InvalidDataException("The selected geometry is an empty placeholder.");
        return result;
    }

    private static string AssetType(JsonElement root) => Text(Required(root, "asset_info", JsonValueKind.Object), "type");

    private static bool FindScene(JsonElement root, string kind, out JsonElement scene)
    {
        var present = Optional(root, "scene", out scene);
        if (present && scene.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Expected scene to be an object.");
        if (!present && kind is "scene" or "scene_subset")
            throw new InvalidDataException("Scene documents require a scene object.");
        return present;
    }

    private static string Classify(string type) => type switch
    {
        "scene" => "scene",
        "scene_subset" => "scene_subset",
        "character" or "wearable" or "preset" => "preset",
        _ when type.StartsWith("preset_", StringComparison.Ordinal) => "preset",
        "figure" or "geometry" or "prop" or "modifier" or "uv_set" or "material" => "asset",
        _ => "unknown"
    };

    internal static FileStream Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)
            || path.StartsWith("//", StringComparison.Ordinal))
            throw new ArgumentException("Choose an absolute local file path.", nameof(path));
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    internal static JsonDocument ReadDocument(Stream input, out bool gzip)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var raw = ReadBounded(input, MaxFileBytes);
        var bytes = raw.GetBuffer();
        gzip = raw.Length >= 2 && bytes[0] == 0x1f && bytes[1] == 0x8b;
        using var inflater = gzip ? new GZipStream(raw, CompressionMode.Decompress, leaveOpen: true) : null;
        using var decoded = inflater is null ? null : ReadBounded(inflater, MaxDecodedBytes);
        var source = decoded ?? raw;
        var json = source.GetBuffer().AsMemory(0, (int)source.Length);
        if (json.Span.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) json = json[3..];
        return JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 128 });
    }

    private static MemoryStream ReadBounded(Stream source, int maxBytes)
    {
        var result = new MemoryStream();
        var buffer = new byte[65536];
        int read;
        while ((read = source.Read(buffer)) != 0)
        {
            if (result.Length + read > maxBytes)
                throw new InvalidDataException($"DSON input exceeds the {maxBytes} byte limit.");
            result.Write(buffer, 0, read);
        }
        result.Position = 0;
        return result;
    }

    internal static DsonBaseGeometry ParseGeometry(JsonElement geometry)
    {
        var id = Text(geometry, "id");
        var type = Text(geometry, "type");
        if (type is not ("polygon_mesh" or "subdivision_surface"))
            throw new NotSupportedException("Only polygon meshes and subdivision base cages are supported.");
        var points = Values(geometry, "vertices", MaxElements);
        var positions = new Position[points.GetArrayLength()];
        int index = 0;
        foreach (var point in points.EnumerateArray())
        {
            if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() != 3)
                throw new InvalidDataException("Each vertex needs three finite coordinates.");
            positions[index++] = new(Coordinate(point[0]), Coordinate(point[1]), Coordinate(point[2]));
        }
        var groups = Names(geometry, "polygon_groups");
        var materials = Names(geometry, "polygon_material_groups");
        var polygons = Values(geometry, "polylist", MaxElements);
        var faces = new DsonPolygon[polygons.GetArrayLength()];
        index = 0;
        foreach (var face in polygons.EnumerateArray())
        {
            if (face.ValueKind != JsonValueKind.Array || face.GetArrayLength() is not (5 or 6))
                throw new InvalidDataException("Expected a triangle or quad with group and material indices.");
            var group = Index(face[0], groups.Length, "polygon group");
            var material = Index(face[1], materials.Length, "material group");
            var a = Index(face[2], positions.Length, "vertex");
            var b = Index(face[3], positions.Length, "vertex");
            var c = Index(face[4], positions.Length, "vertex");
            int? d = face.GetArrayLength() == 6 ? Index(face[5], positions.Length, "vertex") : null;
            if (a == b || a == c || b == c || d == a || d == b || d == c)
                throw new InvalidDataException("A polygon repeats a vertex index.");
            faces[index++] = new(group, material, a, b, c, d);
        }
        return new(id, type, Array.AsReadOnly(positions), Array.AsReadOnly(groups), Array.AsReadOnly(materials), Array.AsReadOnly(faces));
    }

    internal static JsonElement Values(JsonElement geometry, string key, int limit)
    {
        var field = Required(geometry, key, JsonValueKind.Object);
        var values = Required(field, "values", JsonValueKind.Array);
        if (!Required(field, "count", JsonValueKind.Number).TryGetInt32(out int count)
            || count != values.GetArrayLength() || count > limit)
            throw new InvalidDataException($"Invalid {key} count, length mismatch or limit exceeded.");
        return values;
    }

    private static string[] Names(JsonElement geometry, string key) =>
        Values(geometry, key, MaxGroups).EnumerateArray().Select(v => NonEmpty(v, key)).ToArray();

    private static float Coordinate(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetSingle(out var number) || !float.IsFinite(number))
            throw new InvalidDataException("A vertex coordinate is missing or outside the finite float range.");
        return number;
    }

    internal static int Index(JsonElement value, int length, string label)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int index) || index < 0 || index >= length)
            throw new InvalidDataException($"Invalid {label} index.");
        return index;
    }

    internal static IEnumerable<JsonElement> ArrayItems(JsonElement parent, string key)
    {
        if (!Optional(parent, key, out var array)) yield break;
        if (array.ValueKind != JsonValueKind.Array) throw new InvalidDataException($"Expected an array for {key}.");
        foreach (var element in array.EnumerateArray()) yield return element;
    }

    internal static string Text(JsonElement element, string key) => NonEmpty(Required(element, key, JsonValueKind.String), key);
    private static string NonEmpty(JsonElement value, string key)
    {
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidDataException($"Expected a nonempty string for {key}.");
        return value.GetString()!;
    }

    // Ignore unrelated repeated vendor metadata, but never pick a winner for fields we consume.
    private static bool Optional(JsonElement element, string key, out JsonElement result)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"Expected an object containing {key}.");
        result = default;
        foreach (var field in element.EnumerateObject())
        {
            if (!field.NameEquals(key)) continue;
            if (result.ValueKind != JsonValueKind.Undefined) throw new InvalidDataException($"Duplicate {key} field.");
            result = field.Value;
        }
        return result.ValueKind != JsonValueKind.Undefined;
    }

    internal static JsonElement Required(JsonElement element, string key, JsonValueKind kind)
    {
        if (!Optional(element, key, out var child) || child.ValueKind != kind)
            throw new InvalidDataException($"Expected {key} to be a {kind}.");
        return child;
    }
}
