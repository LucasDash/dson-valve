using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DsonValve;

internal static class SkeletalBaseExport
{
    internal static object Create(string figure,string geometryId,string uv,string uvId,string destination,string materialPrefix,string poseJoint)
    {
        StaticMeshExport.CheckOrdinary(destination);StaticMeshExport.CheckOrdinary(figure);StaticMeshExport.CheckOrdinary(uv);
        destination=Path.GetFullPath(destination);
        if(Directory.Exists(destination)||File.Exists(destination))throw new IOException("Choose a fresh skeletal export directory.");
        using var source=DsonGeometryReader.Open(figure);using var uvSource=DsonGeometryReader.Open(uv);
        var mesh=DsonStaticMesh.Read(source,geometryId,uvSource,uvId);source.Position=0;
        var rig=DsonRigReader.Read(source,geometryId);var skin=rig.ProjectFour();
        source.Position=0;var sourceGeometry=DsonGeometryReader.ReadGeometry(source,geometryId);
        int joint=Array.FindIndex(rig.Nodes,n=>n.Id==poseJoint);
        if(joint<0)throw new InvalidDataException("The selected pose-test joint is absent.");
        var bind=skin.GlobalTransforms();var pose=skin.GlobalTransforms(joint,35,Vector3.UnitX);
        var matrices=new Matrix4x4[bind.Length];float bindPositionError=0,inverseError=0;
        for(int i=0;i<bind.Length;i++) {
            if(!Matrix4x4.Invert(bind[i],out var inverse))throw new InvalidDataException("A reconstructed bind transform is singular.");
            bindPositionError=Math.Max(bindPositionError,Vector3.Distance(bind[i].Translation,DsonStaticMesh.ToSource(rig.Nodes[i].Center)));
            inverseError=Math.Max(inverseError,MaximumElement(bind[i]*inverse-Matrix4x4.Identity));
            matrices[i]=inverse*pose[i];
        }
        var posed=skin.Deform(mesh.Positions,joint,35,Vector3.UnitX);
        var full=mesh.Positions.Select((p,i)=>rig.SourceWeights[i].Aggregate(Vector3.Zero,(sum,w)=>sum+Vector3.Transform(p,matrices[w.Joint])*(float)(w.Weight/rig.SourceWeights[i].Sum(x=>x.Weight)))).ToArray();
        var errors=posed.Zip(full).Select(p=>(double)Vector3.Distance(p.First,p.Second)).ToArray();
        var discarded=rig.SourceWeights.Select(ws=>ws.OrderByDescending(w=>w.Weight).Skip(4).Sum(w=>w.Weight)).ToArray();
        var posedNormals=mesh.Normals.Select((n,i)=>Vector3.Normalize(skin.Weights[i].Aggregate(Vector3.Zero,(sum,w)=>sum+Vector3.TransformNormal(n,matrices[w.Joint])*w.Weight))).ToArray();
        if(posedNormals.Any(n=>!float.IsFinite(n.LengthSquared())))throw new InvalidDataException("The pose reference has an undefined normal.");
        var geometryBytes=JsonSerializer.SerializeToUtf8Bytes(mesh.Snapshot());
        var dmx=Encoding.UTF8.GetBytes(ValveDmxWriter.WriteSkinned(mesh,skin,materialPrefix));
        var skeleton=JsonSerializer.SerializeToUtf8Bytes(rig.Inventory(),new JsonSerializerOptions{WriteIndented=true});
        var weights=JsonSerializer.SerializeToUtf8Bytes(new{Format="DazLibraryCanonicalSourceWeights/1",JointIds=rig.Nodes.Select(n=>n.Id),RawWeights=rig.SourceWeights.Select(ws=>ws.Select(w=>new{w.Joint,w.Weight}))});
        object Frames(Matrix4x4[] frames)=>frames.Select((m,i)=>{var q=Quaternion.CreateFromRotationMatrix(m);return new{Name=rig.Nodes[i].Id,rig.Nodes[i].Parent,Position=DsonBaseRig.V(m.Translation),Rotation=new[]{q.X,q.Y,q.Z,q.W}};});
        var expected=JsonSerializer.SerializeToUtf8Bytes(new{Mesh=mesh.Snapshot(),Skin=skin.Snapshot(),
            Pose=new{Joint=poseJoint,JointIndex=joint,AngleDegrees=35,Axis=new[]{1,0,0},Space="Explicit native model-space +X; no DAZ Euler-channel equivalence claimed"},
            BindBones=Frames(bind),PosedBones=Frames(pose),PosedPositions=posed.Select(DsonBaseRig.V),PosedNormals=posedNormals.Select(DsonBaseRig.V),DiscardedWeightMass=discarded,ReductionPoseErrorsInches=errors});
        source.Position=uvSource.Position=0;
        string sourceHash=Convert.ToHexStringLower(SHA256.HashData(source)),uvHash=Convert.ToHexStringLower(SHA256.HashData(uvSource));
        var ordered=errors.OrderBy(x=>x).ToArray();
        var affectedErrors=errors.Where((e,i)=>rig.SourceWeights[i].Length>4).ToArray();
        var manifest=new{Format="DazLibrarySkeletalBaseExport/1",Completed=true,
            Source=new{Path=Path.GetFullPath(figure),Sha256=sourceHash,GeometryId=geometryId},UvSource=new{Path=Path.GetFullPath(uv),Sha256=uvHash,UvId=uvId},
            DsonStaticMesh.CoordinatePolicy,GeometryControlSha256=Hash(geometryBytes),Vertices=mesh.Positions.Length,Triangles=mesh.Triangles.Length,Materials=mesh.Materials,
            MaterialBindings=mesh.Materials.Select((name,i)=>new{SourceName=name,Destination=ValveDmxWriter.MaterialPath(mesh,i,materialPrefix)}),
            Nodes=rig.Nodes.Length,rig.DeclaredSkinJoints,FormulaNodeCount=rig.Nodes.Count(n=>n.FormulaOutputs.Length>0),FormulasEvaluated=false,SceneInstancesEvaluated=false,
            BindVerification=new{MaximumCenterPositionError=bindPositionError,MaximumInverseResidual=inverseError,Policy="Identity authored rest rotations, center differences, unit scales; source orientation/order metadata retained separately"},
            WeightStatistics=rig.WeightStatistics(),
            ReductionPoseError=new{Joint=poseJoint,Axis="Native model +X",Degrees=35,Population="All source positions",VertexCount=errors.Length,MaximumInches=errors.Max(),MeanInches=errors.Average(),RootMeanSquareInches=Math.Sqrt(errors.Select(e=>e*e).Average()),Percentile95Inches=ordered[(int)Math.Floor((ordered.Length-1)*0.95)],
                AffectedVertexStatistics=ErrorStatistics(affectedErrors),
                WorstVertices=errors.Select((e,i)=>(e,i)).OrderByDescending(x=>x.e).Take(10).Select(x=>new{Vertex=x.i,ErrorInches=x.e,
                    SourcePolygonGroups=sourceGeometry.Faces.Where(f=>f.A==x.i||f.B==x.i||f.C==x.i||f.D==x.i).Select(f=>sourceGeometry.Groups[f.Group]).Distinct(),
                    StrongestSourceJoints=rig.SourceWeights[x.i].OrderByDescending(w=>w.Weight).Take(4).Select(w=>new{Id=rig.Nodes[w.Joint].Id,w.Weight})}),Reference="Full normalized general weights versus normalized top-four linear blend skinning; no DAZ-evaluated reference"},
            Dmx=new{Path="mesh.dmx",Bytes=dmx.Length,Sha256=Hash(dmx)},Expected=new{Path="expected.json",Bytes=expected.Length,Sha256=Hash(expected)},
            Skeleton=new{Path="skeleton.json",Sha256=Hash(skeleton)},CanonicalWeights=new{Path="weights.json",Sha256=Hash(weights)}};
        Directory.CreateDirectory(destination);
        Write("mesh.dmx",dmx);Write("expected.json",expected);Write("skeleton.json",skeleton);Write("weights.json",weights);
        Write("manifest.json",JsonSerializer.SerializeToUtf8Bytes(manifest,new JsonSerializerOptions{WriteIndented=true}));return manifest;
        void Write(string name,byte[] bytes){using var file=new FileStream(Path.Combine(destination,name),FileMode.CreateNew,FileAccess.Write,FileShare.None);file.Write(bytes);file.Flush(true);}
    }

    private static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static object ErrorStatistics(double[] errors)
    {
        var ordered=errors.OrderBy(x=>x).ToArray();
        return new{Population="Source positions with more than four positive influences",VertexCount=errors.Length,
            MaximumInches=errors.Length==0?0:errors.Max(),MeanInches=errors.Length==0?0:errors.Average(),
            RootMeanSquareInches=errors.Length==0?0:Math.Sqrt(errors.Select(e=>e*e).Average()),
            Percentile95Inches=errors.Length==0?0:ordered[(int)Math.Floor((ordered.Length-1)*0.95)],
            PercentilePolicy="Sorted values at floor((count-1)*0.95); no interpolation"};
    }
    private static float MaximumElement(Matrix4x4 m)=>new[]{m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44}.Max(Math.Abs);
}
