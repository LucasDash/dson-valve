using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DsonValve;

internal static class StaticMeshExport
{
    public static object Create(string figure,string geometryId,string uv,string uvId,string destination,string? materialPrefix=null)
    {
        destination=Path.GetFullPath(destination);
        CheckOrdinary(destination);
        if(Directory.Exists(destination)||File.Exists(destination)) throw new IOException("Choose a fresh export directory.");
        CheckOrdinary(figure);CheckOrdinary(uv);
        using var source=DsonGeometryReader.Open(figure);
        using var uvSource=DsonGeometryReader.Open(uv);
        var mesh=DsonStaticMesh.Read(source,geometryId,uvSource,uvId);
        var dmx=Encoding.UTF8.GetBytes(ValveDmxWriter.Write(mesh,materialPrefix));
        var expected=JsonSerializer.SerializeToUtf8Bytes(mesh.Snapshot());
        source.Position=uvSource.Position=0;
        var figureHash=Convert.ToHexStringLower(SHA256.HashData(source));
        var uvHash=Convert.ToHexStringLower(SHA256.HashData(uvSource));
        Directory.CreateDirectory(destination);
        Write("mesh.dmx",dmx);Write("expected.json",expected);
        var manifest=new {
            Format="DazLibraryStaticExport/1",Completed=true,
            Source=new{Path=Path.GetFullPath(figure),Sha256=figureHash,GeometryId=geometryId},
            UvSource=new{Path=Path.GetFullPath(uv),Sha256=uvHash,UvId=uvId},
            DsonStaticMesh.CoordinatePolicy,Normals="Area-weighted smooth vertex normals derived from explicit A-C quad triangulation",
            MorphologyEvaluated=false,SkinningExported=false,SceneInstancesEvaluated=false,
            Vertices=mesh.Positions.Length,SourceFaces=mesh.SourceFaceCount,Triangles=mesh.Triangles.Length,
            Uvs=mesh.Uvs.Length,mesh.UvOverrides,Materials=mesh.Materials,
            MaterialBindings=mesh.Materials.Select((name,i)=>new{SourceName=name,Destination=ValveDmxWriter.MaterialPath(mesh,i,materialPrefix)}),
            Bounds=new{Min=new[]{mesh.Positions.Min(p=>p.X),mesh.Positions.Min(p=>p.Y),mesh.Positions.Min(p=>p.Z)},Max=new[]{mesh.Positions.Max(p=>p.X),mesh.Positions.Max(p=>p.Y),mesh.Positions.Max(p=>p.Z)}},
            Dmx=new{Path="mesh.dmx",Bytes=dmx.Length,Sha256=Convert.ToHexStringLower(SHA256.HashData(dmx))},
            Expected=new{Path="expected.json",Bytes=expected.Length,Sha256=Convert.ToHexStringLower(SHA256.HashData(expected))}
        };
        Write("manifest.json",JsonSerializer.SerializeToUtf8Bytes(manifest,new JsonSerializerOptions{WriteIndented=true}));
        return manifest;
        void Write(string name,byte[] data) {using var output=new FileStream(Path.Combine(destination,name),FileMode.CreateNew,FileAccess.Write,FileShare.None);output.Write(data);output.Flush(true);}
    }

    internal static void CheckOrdinary(string path)
    {
        if(!Path.IsPathFullyQualified(path)||Path.GetFullPath(path).StartsWith(@"\\",StringComparison.Ordinal)
            || new DriveInfo(Path.GetPathRoot(path)!).DriveType==DriveType.Network) throw new ArgumentException("Use an absolute local path.");
        for(string? current=Path.GetFullPath(path);!string.IsNullOrEmpty(current);current=Path.GetDirectoryName(current))
            if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Linked source or destination paths are unsupported.");
    }
}
