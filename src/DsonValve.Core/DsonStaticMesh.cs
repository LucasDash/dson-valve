using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using static DsonValve.DsonGeometryReader;

namespace DsonValve;

public sealed record StaticTriangle(int SourceFace, int Material, int A, int B, int C, int Ua, int Ub, int Uc);
public sealed record DsonStaticMesh(string GeometryId, Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs,
    string[] Materials, StaticTriangle[] Triangles, int SourceFaceCount, int UvOverrides)
{
    public const string CoordinatePolicy = "DAZ centimeters (X,Y,Z) to Source inches (Z,X,Y)/2.54; determinant positive";

    public static DsonStaticMesh Read(string figure, string geometryId, string uvFile, string uvId)
    {
        using var geometryInput = Open(figure);
        using var uvInput = Open(uvFile);
        return Read(geometryInput, geometryId, uvInput, uvId);
    }

    public static DsonStaticMesh Read(Stream figure, string geometryId, Stream uvInput, string uvId)
    {
        using var geometryDoc = ReadDocument(figure, out _);
        using var uvDoc = ReadDocument(uvInput, out _);
        var geometryRoot = geometryDoc.RootElement;
        if(Text(Required(geometryRoot,"asset_info",JsonValueKind.Object),"type") is not ("figure" or "geometry" or "prop"))
            throw new NotSupportedException("Select a base geometry asset. Scene and preset evaluation is outside this converter.");
        var selected = ArrayItems(geometryRoot, "geometry_library").Where(g => Text(g,"id") == geometryId).ToArray();
        if(selected.Length != 1) throw new InvalidDataException("Select one exact embedded geometry ID.");
        var geometry = ParseGeometry(selected[0]);
        if(geometry.Faces.Count == 0) throw new InvalidDataException("A placeholder cannot be converted.");
        var uvRoot = uvDoc.RootElement;
        if(Text(Required(uvRoot,"asset_info",JsonValueKind.Object),"type") != "uv_set") throw new InvalidDataException("Expected an explicit UV-set asset.");
        var sets = ArrayItems(uvRoot,"uv_set_library").Where(u=>Text(u,"id")==uvId).ToArray();
        if(sets.Length != 1) throw new InvalidDataException("Select one exact UV-set ID.");
        var expected = Uri.UnescapeDataString(Text(Required(uvRoot,"asset_info",JsonValueKind.Object),"id"))+"#"+uvId;
        if(Uri.UnescapeDataString(Text(selected[0],"default_uv_set")) != expected) throw new InvalidDataException("The UV file is not the declared default for this geometry.");
        var set=sets[0];
        if(!Required(set,"vertex_count",JsonValueKind.Number).TryGetInt32(out var count) || count!=geometry.Positions.Count)
            throw new InvalidDataException("The UV vertex count does not match the geometry.");
        var values=Values(set,"uvs",2_000_000);
        if(values.GetArrayLength()<count) throw new InvalidDataException("Default UV indices must cover all positions.");
        var uvs=values.EnumerateArray().Select(v=>{RequireTuple(v,2); return new Vector2(Number(v[0]),Number(v[1]));}).ToArray();
        var overrides=new Dictionary<(int Face,int Vertex),int>();
        foreach(var item in ArrayItems(set,"polygon_vertex_indices")) {
            RequireTuple(item,3);
            int face=Index(item[0],geometry.Faces.Count,"UV face"), vertex=Index(item[1],count,"UV vertex"), uv=Index(item[2],uvs.Length,"UV index");
            var polygon=geometry.Faces[face];
            if((vertex!=polygon.A&&vertex!=polygon.B&&vertex!=polygon.C&&vertex!=polygon.D) || !overrides.TryAdd((face,vertex),uv))
                throw new InvalidDataException("Invalid or repeated per-corner UV assignment.");
        }
        return Convert(geometry,uvs,overrides);
    }

    internal static DsonStaticMesh Convert(DsonBaseGeometry geometry,Vector2[] uvs,Dictionary<(int Face,int Vertex),int> overrides)
    {
        var positions=geometry.Positions.Select(ToSource).ToArray();
        var normals=new Vector3[positions.Length];
        var used=new bool[positions.Length];
        var triangles=new List<StaticTriangle>();
        for(int faceIndex=0;faceIndex<geometry.Faces.Count;faceIndex++) {
            var face=geometry.Faces[faceIndex];
            Add(face.A,face.B,face.C);
            if(face.D.HasValue) Add(face.A,face.C,face.D.Value);
            void Add(int a,int b,int c) {
                var normal=Vector3.Cross(positions[b]-positions[a],positions[c]-positions[a]);
                if(!float.IsFinite(normal.LengthSquared()) || normal.LengthSquared()<1e-18f) throw new InvalidDataException("A converted triangle is degenerate.");
                normals[a]+=normal; normals[b]+=normal; normals[c]+=normal;
                used[a]=used[b]=used[c]=true;
                triangles.Add(new(faceIndex,face.Material,a,b,c,Uv(a),Uv(b),Uv(c)));
            }
            int Uv(int vertex) => overrides.TryGetValue((faceIndex,vertex),out var index)?index:vertex;
        }
        for(int i=0;i<normals.Length;i++) {
            // Unused vertices may exist in a base cage. They do not contribute to rendered geometry.
            var lengthSquared=normals[i].LengthSquared();
            if(used[i]&&(!float.IsFinite(lengthSquared)||lengthSquared<=1e-18f))
                throw new InvalidDataException("The adjacent faces do not define a finite smooth vertex normal.");
            normals[i]=used[i] ? Vector3.Normalize(normals[i]) : Vector3.UnitZ;
        }
        return new(geometry.Id,positions,normals,uvs.ToArray(),geometry.Materials.ToArray(),triangles.ToArray(),geometry.Faces.Count,overrides.Count);
    }

    public static Vector3 ToSource(Vector3 cm) => new Vector3(cm.Z,cm.X,cm.Y)/2.54f;
    private static float Number(JsonElement value) => value.ValueKind==JsonValueKind.Number && value.TryGetSingle(out var n) && float.IsFinite(n)
        ? n : throw new InvalidDataException("UV coordinates must be finite numbers.");
    private static void RequireTuple(JsonElement value,int count) {
        if(value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()!=count) throw new InvalidDataException("Unexpected UV tuple length.");
    }

    public object Snapshot() => new {
        Format="DazLibraryStaticMesh/1",GeometryId,CoordinatePolicy,
        Positions=Positions.Select(p=>new[]{p.X,p.Y,p.Z}),
        Normals=Normals.Select(p=>new[]{p.X,p.Y,p.Z}),Uvs=Uvs.Select(p=>new[]{p.X,p.Y}),Materials,
        Triangles=Triangles.Select(t=>new[]{t.SourceFace,t.Material,t.A,t.B,t.C,t.Ua,t.Ub,t.Uc}),SourceFaceCount,UvOverrides
    };
}
