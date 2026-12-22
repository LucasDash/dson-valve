using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace DsonValve;

internal static class StaticMeshChecks
{
    private const string Uv="""
    {"asset_info":{"type":"uv_set","id":"/test%20uv.dsf"},"uv_set_library":[{
      "id":"sample","vertex_count":5,"uvs":{"count":6,"values":[[0,0],[1,0],[1,1],[0,1],[0.2,0.3],[0.8,0.9]]},
      "polygon_vertex_indices":[[1,1,5]]}]}
    """;
    public static void Run()
    {
        int passed=0;
        void Check(bool value,string name){if(!value)throw new InvalidDataException("Static conversion check failed: "+name);passed++;}
        DsonStaticMesh Read(string uv=Uv,string geometry=ValveSmdProbe.Sample) {
            using var a=new MemoryStream(Encoding.UTF8.GetBytes(geometry));using var b=new MemoryStream(Encoding.UTF8.GetBytes(uv));
            return DsonStaticMesh.Read(a,"fixture",b,"sample");
        }
        void Reject(Action action,string name){try{action();}catch(Exception e)when(e is InvalidDataException or NotSupportedException or ArgumentException){passed++;return;}throw new InvalidDataException("Expected rejection: "+name);}
        var mesh=Read();
        Check(mesh.Positions.Length==5&&mesh.SourceFaceCount==2&&mesh.Triangles.Length==3,"explicit quad split");
        Check(Vector3.Distance(mesh.Positions[1],new Vector3(0,100,0))<0.00001f,"centimeters to inches");
        Check(Vector3.Distance(mesh.Positions[4],new Vector3(0,0,20))<0.00001f,"Y-up to Z-up");
        Check(Vector3.Dot(Vector3.Cross(DsonStaticMesh.ToSource(Vector3.UnitX),DsonStaticMesh.ToSource(Vector3.UnitY)),DsonStaticMesh.ToSource(Vector3.UnitZ))>0,"handedness");
        Check(mesh.Triangles[0].A==0&&mesh.Triangles[1].A==0&&mesh.Triangles[1].B==2,"A-C diagonal");
        Check(mesh.Triangles[2].Ua==5&&mesh.Triangles[0].Ub==1,"face-corner UV seam");
        Check(mesh.Normals.All(n=>float.IsFinite(n.LengthSquared())&&Math.Abs(n.Length()-1)<0.00001f),"unit normals");
        var text=ValveDmxWriter.Write(mesh,"test/materials");
        Check(text.StartsWith("<!-- dmx encoding keyvalues2 4 format model 22 -->",StringComparison.Ordinal),"DMX dialect");
        int[] Indices(string field)=>Regex.Matches(Regex.Match(text,"\\\""+Regex.Escape(field)+"\\\" \\\"int_array\\\"\\s*\\[([^]]*)\\]").Groups[1].Value,"-?[0-9]+").Select(m=>int.Parse(m.Value,CultureInfo.InvariantCulture)).ToArray();
        Check(Indices("position$0Indices").SequenceEqual(new[]{0,1,2,0,2,3,1,0,4}),"position index stream");
        Check(Indices("texcoord$0Indices").SequenceEqual(new[]{0,1,2,0,2,3,5,0,4}),"independent UV index stream");
        Check(text.Contains("test/materials/surface_1.vmat",StringComparison.Ordinal)&&text.Contains("\"fin\"",StringComparison.Ordinal),"source labels and destination bindings");
        Check(ValveDmxWriter.Write(mesh,"test/materials")==text,"deterministic bytes");
        var original=CultureInfo.CurrentCulture;
        try{CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("pt-BR");Check(ValveDmxWriter.Write(mesh,"test/materials")==text,"culture-independent serialization");}
        finally{CultureInfo.CurrentCulture=original;}
        Reject(()=>ValveDmxWriter.Write(mesh,"../materials"),"material traversal");
        Reject(()=>ValveDmxWriter.Write(mesh,"/materials"),"absolute material directory");
        Reject(()=>Read(Uv.Replace("\"vertex_count\":5","\"vertex_count\":4",StringComparison.Ordinal)),"UV topology mismatch");
        Reject(()=>Read(Uv.Replace("/test%20uv.dsf","/wrong.dsf",StringComparison.Ordinal)),"UV association mismatch");
        Reject(()=>Read(Uv.Replace("[[1,1,5]]","[[1,1,5],[1,1,4]]",StringComparison.Ordinal)),"duplicate UV assignment");
        Reject(()=>Read(Uv.Replace("[[1,1,5]]","[[0,4,5]]",StringComparison.Ordinal)),"vertex outside polygon");
        Reject(()=>Read(Uv.Replace("[[1,1,5]]","[[1,1,99]]",StringComparison.Ordinal)),"UV index range");
        Reject(()=>Read(Uv,ValveSmdProbe.Sample.Replace("\"figure\"","\"preset\"",StringComparison.Ordinal)),"unevaluated preset");
        Reject(()=>Read(Uv,ValveSmdProbe.Sample.Replace("[254,0,0]","[0,0,0]",StringComparison.Ordinal)),"degenerate triangle");
        var duplicated=ValveSmdProbe.Sample.Replace("\"polylist\":{\"count\":2","\"polylist\":{\"count\":3",StringComparison.Ordinal)
            .Replace("[1,1,1,0,4]","[1,1,1,0,4],[0,0,0,1,2,3]",StringComparison.Ordinal);
        Check(Read(Uv,duplicated).Triangles.Length==5,"coincident triangle multiplicity");
        var large=new DsonBaseGeometry("large","polygon_mesh",
            new[]{Vector3.Zero,new Vector3(2.54e9f,0,0),new Vector3(0,2.54e10f,0)},
            new[]{"surface"},new[]{"surface"},
            new[]{new DsonPolygon(0,0,0,1,2,null),new DsonPolygon(0,0,0,1,2,null)});
        Reject(()=>DsonStaticMesh.Convert(large,new Vector2[3],new()),"overflowing accumulated normal");
        using(var a=new MemoryStream(Encoding.UTF8.GetBytes(ValveSmdProbe.Sample)))using(var compressed=new MemoryStream()) {
            using(var gzip=new GZipStream(compressed,CompressionLevel.Fastest,true))gzip.Write(Encoding.UTF8.GetBytes(Uv));
            compressed.Position=0;var decoded=DsonStaticMesh.Read(a,"fixture",compressed,"sample");
            Check(ValveDmxWriter.Write(decoded,"test/materials")==text,"compressed source parity");
        }
        Console.WriteLine($"Passed {passed} static DSON/DMX conversion checks.");
    }
}
