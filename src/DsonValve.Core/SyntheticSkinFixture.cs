using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DsonValve;

internal static class SyntheticSkinFixture
{
    internal static (DsonStaticMesh Mesh,DmxSkinning Skin) Create()
    {
        var positions=new[]{new Vector3(0,-3,0),new Vector3(0,4,0),new Vector3(0,-4,6),new Vector3(0,5,6),
            new Vector3(2,-2,12),new Vector3(2,6,12),new Vector3(0,-3,18),new Vector3(0,5,18),new Vector3(0,-2,24),new Vector3(0,4,24)};
        var triangles=Enumerable.Range(0,4).SelectMany(row=>new[]{new StaticTriangle(row,0,row*2,row*2+1,row*2+3,row*2,row*2+1,row*2+3),
            new StaticTriangle(row,0,row*2,row*2+3,row*2+2,row*2,row*2+3,row*2+2)}).ToArray();
        var mesh=new DsonStaticMesh("two_joint_control",positions,positions.Select(_=>Vector3.UnitX).ToArray(),positions.Select(p=>new Vector2((p.Y+4)/10,p.Z/24)).ToArray(),new[]{"Synthetic surface"},triangles,4,0);
        var joints=new[]{new DmxJoint("control_root",-1,Vector3.Zero,Quaternion.Identity),new DmxJoint("control_child",0,new Vector3(0,1.5f,12),Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI/2))};
        var weights=Enumerable.Range(0,positions.Length).Select(i=>i<4?new[]{new DmxWeight(0,1)}:i<6?new[]{new DmxWeight(0,0.5f),new DmxWeight(1,0.5f)}:new[]{new DmxWeight(1,1)}).ToArray();
        return (mesh,new(joints,weights));
    }

    internal static object Export(string destination)
    {
        if(!Path.IsPathFullyQualified(destination))throw new ArgumentException("Use a fresh absolute local output directory.");
        destination=Path.GetFullPath(destination);
        if(destination.StartsWith(@"\\",StringComparison.Ordinal)||new DriveInfo(Path.GetPathRoot(destination)!).DriveType==DriveType.Network)throw new ArgumentException("Use a local output directory.");
        for(string? current=destination;!string.IsNullOrEmpty(current);current=Path.GetDirectoryName(current))
            if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked output paths are unsupported.");
        if(Directory.Exists(destination)||File.Exists(destination))throw new IOException("Preserve existing experiment output.");
        var (mesh,skin)=Create();skin.Validate(mesh.Positions.Length);
        var dmx=Encoding.UTF8.GetBytes(ValveDmxWriter.WriteSkinned(mesh,skin,"synthetic/materials"));
        var expected=JsonSerializer.SerializeToUtf8Bytes(new{Mesh=mesh.Snapshot(),Skin=skin.Snapshot(),AngleDegrees=35,PosedPositions=skin.Deform(mesh.Positions,1,35).Select(p=>new[]{p.X,p.Y,p.Z})});
        Directory.CreateDirectory(destination);
        Write("mesh.dmx",dmx);Write("expected.json",expected);
        var manifest=new{Format="DazLibrarySyntheticSkinExport/1",Completed=true,JointCount=skin.Joints.Length,Vertices=mesh.Positions.Length,Triangles=mesh.Triangles.Length,
            Dmx=new{Path="mesh.dmx",Bytes=dmx.Length,Sha256=Convert.ToHexStringLower(SHA256.HashData(dmx))},Expected=new{Path="expected.json",Sha256=Convert.ToHexStringLower(SHA256.HashData(expected))}};
        Write("manifest.json",JsonSerializer.SerializeToUtf8Bytes(manifest,new JsonSerializerOptions{WriteIndented=true}));return manifest;
        void Write(string name,byte[] bytes){using var file=new FileStream(Path.Combine(destination,name),FileMode.CreateNew,FileAccess.Write,FileShare.None);file.Write(bytes);file.Flush(true);}
    }
}
