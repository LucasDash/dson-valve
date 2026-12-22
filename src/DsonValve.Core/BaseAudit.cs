using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using static DsonValve.DsonGeometryReader;

namespace DsonValve;

// A diagnostic for a single base figure and its explicitly provided default UV set.
// Never follows a DSON URL, drops weights or writes character data.
internal sealed record BaseAudit(int JointCount, int MaxInfluences, int OverFour, int OverEight,
    double MaxDroppedFour, double MaxDroppedEight, int UvCount, int OverrideCount)
{
    internal static BaseAudit Read(string figurePath, string uvPath, out string figureHash, out string uvHash)
    {
        using var figure = Open(figurePath);
        using var uv = Open(uvPath);
        var audit = Read(figure, uv);
        figure.Position = uv.Position = 0;
        figureHash = Convert.ToHexStringLower(SHA256.HashData(figure));
        uvHash = Convert.ToHexStringLower(SHA256.HashData(uv));
        return audit;
    }

    internal static BaseAudit Read(Stream figure, Stream uv)
    {
        using var document = ReadDocument(figure, out _);
        using var uvDocument = ReadDocument(uv, out _);
        var root = document.RootElement;
        var uvRoot = uvDocument.RootElement;
        var uvInfo = Required(uvRoot, "asset_info", JsonValueKind.Object);
        if (Text(Required(root, "asset_info", JsonValueKind.Object), "type") != "figure" || Text(uvInfo, "type") != "uv_set")
            throw new InvalidDataException("Expected a figure and UV set pair.");
        var definition = Single(root, "geometry_library");
        var geometry = ParseGeometry(definition);
        var skin = Required(Single(root, "modifier_library"), "skin", JsonValueKind.Object);
        var uvSet = Single(uvRoot, "uv_set_library");
        var target = Uri.UnescapeDataString(Text(uvInfo, "id")) + "#" + Text(uvSet, "id");
        if (Uri.UnescapeDataString(Text(definition, "default_uv_set")) != target
            || Uri.UnescapeDataString(Text(skin, "geometry")) != "#" + geometry.Id)
            throw new InvalidDataException("The skin or default UV set does not match this geometry.");
        foreach (var part in new[] { skin, uvSet })
            if (!Required(part, "vertex_count", JsonValueKind.Number).TryGetInt32(out var count)
                || count != geometry.Positions.Count || count == 0)
                throw new InvalidDataException("The base geometry, skin and UV vertex counts must agree.");

        var (uvCount, overrides) = CheckUv(uvSet, geometry);
        var weights = new List<double>?[geometry.Positions.Count];
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var joint in ArrayItems(skin, "joints"))
        {
            if (!nodes.Add(Uri.UnescapeDataString(Text(joint, "node"))))
                throw new InvalidDataException("Duplicate joint reference.");
            if (joint.EnumerateObject().Any(p => p.Name is not ("node" or "id" or "node_weights")))
                throw new NotSupportedException("Audit supports simple node_weights joints only.");
            var seen = new HashSet<int>();
            foreach (var pair in Values(joint, "node_weights", weights.Length).EnumerateArray())
            {
                RequireTuple(pair, 2);
                int vertex = Index(pair[0], weights.Length, "weight vertex");
                if (!seen.Add(vertex) || pair[1].ValueKind != JsonValueKind.Number || !pair[1].TryGetDouble(out var weight)
                    || !double.IsFinite(weight) || weight < 0 || weight > 1)
                    throw new InvalidDataException("Invalid or duplicate joint weight.");
                if (weight > 0) (weights[vertex] ??= new List<double>()).Add(weight);
            }
        }

        int max = 0, four = 0, eight = 0;
        double loss4 = 0, loss8 = 0;
        foreach (var influences in weights)
        {
            if (influences is null || Math.Abs(influences.Sum() - 1) > 1e-5)
                throw new InvalidDataException("Missing or unnormalized vertex influences.");
            max = Math.Max(max, influences.Count);
            if (influences.Count <= 4) continue;
            influences.Sort((a, b) => b.CompareTo(a));
            four++;
            loss4 = Math.Max(loss4, influences.Skip(4).Sum());
            if (influences.Count <= 8) continue;
            eight++;
            loss8 = Math.Max(loss8, influences.Skip(8).Sum());
        }
        return new(nodes.Count, max, four, eight, loss4, loss8, uvCount, overrides);
    }

    private static (int Count, int Overrides) CheckUv(JsonElement uvSet, DsonBaseGeometry geometry)
    {
        var uvs = Values(uvSet, "uvs", 2_000_000);
        if (uvs.GetArrayLength() < geometry.Positions.Count)
            throw new InvalidDataException("Expected at least one UV per base vertex.");
        foreach (var uv in uvs.EnumerateArray())
        {
            RequireTuple(uv, 2);
            foreach (var value in uv.EnumerateArray())
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetSingle(out var n) || !float.IsFinite(n))
                    throw new InvalidDataException("Invalid UV coordinate.");
        }
        var corners = new HashSet<(int Face, int Vertex)>();
        foreach (var item in ArrayItems(uvSet, "polygon_vertex_indices"))
        {
            RequireTuple(item, 3);
            int face = Index(item[0], geometry.Faces.Count, "UV face");
            int vertex = Index(item[1], geometry.Positions.Count, "UV vertex");
            _ = Index(item[2], uvs.GetArrayLength(), "UV");
            var polygon = geometry.Faces[face];
            if ((vertex != polygon.A && vertex != polygon.B && vertex != polygon.C && vertex != polygon.D)
                || !corners.Add((face, vertex)))
                throw new InvalidDataException("Invalid or repeated per-corner UV override.");
        }
        return (uvs.GetArrayLength(), corners.Count);
    }

    private static JsonElement Single(JsonElement root, string name)
    {
        var array = Required(root, name, JsonValueKind.Array);
        if (array.GetArrayLength() != 1) throw new NotSupportedException($"Audit needs one entry in {name}.");
        return array[0];
    }

    private static void RequireTuple(JsonElement item, int length)
    {
        if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() != length)
            throw new InvalidDataException($"Expected an array of length {length}.");
    }
}
