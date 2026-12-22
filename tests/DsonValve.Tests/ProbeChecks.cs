using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using static DsonValve.ValveSmdProbe;

namespace DsonValve;

internal static class ProbeChecks
{
    private static int checks;

    internal static void Run()
    {
        using var gzip = new MemoryStream();
        using (var encoder = new GZipStream(gzip, CompressionLevel.Fastest, leaveOpen: true))
            encoder.Write(Encoding.UTF8.GetBytes("\uFEFF" + Sample));
        gzip.Position = 0;
        var summary = DsonGeometryReader.Inspect(gzip);
        Check(summary.IsGzip && summary is { Kind: "asset", AssetType: "figure" } &&
            summary.Geometries.Single() == new DsonGeometrySummary("fixture", 5, 2, 3, 2), "compressed BOM and mesh counts");
        gzip.Position = 0;
        var geometry = DsonGeometryReader.ReadGeometry(gzip, "fixture");
        Check(geometry.Groups[1] == "edge" && geometry.Faces[1].Group == 1 && geometry.Faces[1].Material == 1, "polygon groups");
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
            var smd = Render(geometry);
            Check(smd == RenderSample(), "compressed and plain output");
            CheckSmd(smd);
        }
        finally { CultureInfo.CurrentCulture = culture; }

        foreach (var (type, kind) in new[] { ("scene","scene"), ("scene_subset","scene_subset"),
            ("preset_pose","preset"), ("character","preset"), ("wearable","preset"), ("other","unknown") })
        {
            string json = JsonSerializer.Serialize(new { asset_info = new { type },
                scene = new { nodes = new[] { new { geometries = new[] { new { url = "/never-read.dsf#part" } } } } } });
            using var source = Document(json);
            var doc = DsonGeometryReader.Inspect(source);
            Check(!doc.IsGzip && doc.Kind == kind && doc.SceneNodeCount == 1 && doc.GeometryReferenceCount == 1
                && doc.Geometries.Count == 0, $"classify {type} independently of instance data");
        }
        Reject<NotSupportedException>(() => Mesh(Sample.Replace("figure", "preset_material")), "preset as mesh");
        Reject<InvalidDataException>(() => Mesh(Sample.Replace("figure", "scene")), "missing scene block");
        Reject<ArgumentException>(() => DsonGeometryReader.Inspect("untrusted.dsf"), "relative file");
        Reject<ArgumentException>(() => DsonGeometryReader.Inspect(@"\\example\test.dsf"), "UNC file");
        const string empty = """
            {"id":"fixture","type":"polygon_mesh","vertices":{"count":0,"values":[]},
             "polygon_groups":{"count":0,"values":[]},"polygon_material_groups":{"count":0,"values":[]},
             "polylist":{"count":0,"values":[]}}
            """;
        string placeholder = """{"asset_info":{"type":"scene"},"scene":{},"geometry_library":[""" + empty + "]}";
        using var placeholderStream = Document(placeholder);
        Check(DsonGeometryReader.Inspect(placeholderStream).Geometries.Single().VertexCount == 0, "empty placeholder summary");
        Reject<InvalidDataException>(() => Mesh(placeholder), "placeholder as a mesh");
        Reject<InvalidDataException>(() => Mesh(Sample.Replace("\"geometry_library\":[", "\"geometry_library\":[" + empty + ",")), "ambiguous geometry ID");
        Reject<InvalidDataException>(() => Mesh(Sample, "missing"), "missing ID");
        Reject<InvalidDataException>(() => Mesh(Sample.Replace("\"count\":5", "\"count\":4")), "count mismatch");
        Reject<InvalidDataException>(() => Mesh(Sample.Replace("[0,0,0]", "[0,0]")), "vertex tuple length");
        Reject<InvalidDataException>(() => Mesh(Sample.Replace("50.8", "1e999")), "nonfinite position");
        Reject<InvalidDataException>(() => Mesh(Sample.Replace("\"id\":", "\"id\":\"other\",\"id\":")), "duplicate property");
        foreach (var badFace in new[] { "2,1,1,0,4", "1,-1,1,0,4", "1,1,1,0,5", "1,1,1,0,1", "1,1,1,0" })
            Reject<InvalidDataException>(() => Mesh(Sample.Replace("1,1,1,0,4", badFace)), $"bad face {badFace}");
        Reject<InvalidDataException>(() => Render(Mesh(Sample.Replace("50.8", "0"))), "degenerate triangle");
        Reject<InvalidDataException>(() => Render(Mesh(Sample.Replace("front", "front\\nend"))), "material injection");
        CheckAudit();
        Console.WriteLine($"Passed {checks} direct DSON checks, including an offline synthetic SMD.");
    }

    private static void CheckSmd(string smd)
    {
        var lines = smd.Split("\r\n");
        Check(lines.Length == 23 && lines.Take(9).SequenceEqual(new[] { "version 1", "nodes", "0 \"root\" -1", "end",
            "skeleton", "time 0", "0 0 0 0 0 0 0", "end", "triangles" }) && lines[^2] == "end" && lines[^1] == "", "SMD sections");
        var points = new[] { Vector3.Zero, new Vector3(100, 0, 0), new Vector3(100, -50, 0),
            new Vector3(0, -50, 0), new Vector3(0, 0, 20) };
        var order = new[] { 0, 1, 2, 0, 2, 3, 1, 0, 4 };
        for (int face = 0; face < 3; face++)
        {
            int line = 9 + face * 4;
            Check(lines[line] == (face < 2 ? "front" : "fin"), "SMD material slot");
            for (int corner = 0; corner < 3; corner++)
            {
                var row = lines[line + corner + 1].Split(' ').Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                Check(row.Length == 12 && row[0] == 0 && row.Skip(7).SequenceEqual(new float[] { 0, 0, 1, 0, 1 }), "rigid SMD vertex");
                Check(Vector3.Distance(new Vector3(row[1], row[2], row[3]), points[order[face * 3 + corner]]) < 1e-4f, "scale and winding");
                Check(new Vector3(row[4], row[5], row[6]) == (face < 2 ? -Vector3.UnitZ : Vector3.UnitY), "unit face normal");
            }
        }
    }

    private static void CheckAudit()
    {
        var joints = Enumerable.Range(0, 10).Select(i => new { node = "#node" + i,
            node_weights = new { count = 5, values = Enumerable.Range(0, 5).Select(v => new double[] { v, 0.1 }) } });
        var modifiers = new[] { new { skin = new { geometry = "#fixture", vertex_count = 5, joints } } };
        var figure = Sample.TrimEnd()[..^1] + ",\"modifier_library\":" + JsonSerializer.Serialize(modifiers) + "}";
        const string uv = """
            {"asset_info":{"type":"uv_set","id":"/test%20uv.dsf"},"uv_set_library":[{"id":"sample","vertex_count":5,
             "uvs":{"count":6,"values":[[0,0],[1,0],[1,1],[0,1],[0.5,0.5],[2,1]]},"polygon_vertex_indices":[[1,1,5]]}]}
            """;
        var audit = Audit(figure, uv);
        Check(audit is { JointCount: 10, MaxInfluences: 10, OverFour: 5, OverEight: 5, UvCount: 6, OverrideCount: 1 }
            && Math.Abs(audit.MaxDroppedFour - 0.6) < 1e-6 && Math.Abs(audit.MaxDroppedEight - 0.2) < 1e-6, "influence losses and UV counts");
        Reject<InvalidDataException>(() => Audit(figure, uv.Replace("[1,1,5]", "[1,2,5]")), "vertex outside referenced face");
        Reject<InvalidDataException>(() => Audit(figure, uv.Replace("sample", "other")), "unrelated UV set");
        Reject<InvalidDataException>(() => Audit(figure.Replace("0.1]", "0.2]"), uv), "non-unit skin");
    }

    private static BaseAudit Audit(string figure, string uv)
    {
        using var a = Document(figure);
        using var b = Document(uv);
        return BaseAudit.Read(a, b);
    }

    private static MemoryStream Document(string text) => new(Encoding.UTF8.GetBytes(text));

    private static DsonBaseGeometry Mesh(string json, string id = "fixture")
    {
        using var source = Document(json);
        return DsonGeometryReader.ReadGeometry(source, id);
    }

    private static void Reject<T>(Action operation, string label) where T : Exception
    {
        try { operation(); }
        catch (T) { checks++; return; }
        throw new InvalidOperationException($"Accepted {label}.");
    }

    private static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException($"Failed {label}.");
        checks++;
    }
}
