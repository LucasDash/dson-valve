using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace DsonValve;

/// <summary>Offline SMD v1 diagnostic for synthetic convex faces. No file export surface.</summary>
internal static class ValveSmdProbe
{
    internal const string Sample = """
        {
          "asset_info":{"type":"figure"},
          "geometry_library":[{
            "id":"fixture","type":"polygon_mesh","default_uv_set":"/test%20uv.dsf#sample",
            "vertices":{"count":5,"values":[[0,0,0],[254,0,0],[254,0,127],[0,0,127],[0,50.8,0]]},
            "polygon_groups":{"count":2,"values":["base","edge"]},
            "polygon_material_groups":{"count":2,"values":["front","fin"]},
            "polylist":{"count":2,"values":[[0,0,0,1,2,3],[1,1,1,0,4]]}
          }]
        }
        """;

    internal static string RenderSample()
    {
        using var document = new MemoryStream(Encoding.UTF8.GetBytes(Sample));
        return Render(DsonGeometryReader.ReadGeometry(document, "fixture"));
    }

    internal static string Render(DsonBaseGeometry mesh)
    {
        var output = new StringBuilder("version 1\r\nnodes\r\n0 \"root\" -1\r\nend\r\nskeleton\r\ntime 0\r\n0 0 0 0 0 0 0\r\nend\r\ntriangles\r\n");
        foreach (var face in mesh.Faces)
        {
            var material = mesh.Materials[face.Material];
            if (material.Length is 0 or > 64 || material.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-')
                || material.Equals("end", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A synthetic SMD material must be a safe identifier.");
            Triangle(face.A, face.B, face.C, material);
            if (face.D.HasValue) Triangle(face.A, face.C, face.D.Value, material);
        }
        return output.Append("end\r\n").ToString();

        void Triangle(int a, int b, int c, string material)
        {
            var x = ConvertPosition(mesh.Positions[a]);
            var y = ConvertPosition(mesh.Positions[b]);
            var z = ConvertPosition(mesh.Positions[c]);
            var normal = Vector3.Normalize(Vector3.Cross(y - x, z - x));
            if (!float.IsFinite(normal.LengthSquared()) || normal.LengthSquared() < 0.99f)
                throw new InvalidDataException("A synthetic SMD triangle has a degenerate normal.");
            output.Append(material).Append("\r\n");
            foreach (var v in new[] { x, y, z })
                output.Append(FormattableString.Invariant($"0 {v.X:F6} {v.Y:F6} {v.Z:F6} {normal.X:F6} {normal.Y:F6} {normal.Z:F6} 0 0 1 0 1\r\n"));
        }
    }

    private static Vector3 ConvertPosition(Vector3 cm) => new Vector3(cm.X, -cm.Z, cm.Y) / 2.54f;
}
