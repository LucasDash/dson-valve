using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace DsonValve;

public sealed record DmxJoint(string Name,int Parent,Vector3 BindPosition,Quaternion BindRotation);
public readonly record struct DmxWeight(int Joint,float Weight);

/// <summary>Rigid parent-relative bind frames and normalized linear blend weights per geometry position.</summary>
public sealed record DmxSkinning(DmxJoint[] Joints,DmxWeight[][] Weights)
{
    public int InfluenceWidth => Weights.Max(w=>w.Length);

    public void Validate(int positionCount)
    {
        if(Joints.Length is <1 or >1024 || Weights.Length!=positionCount || positionCount==0)
            throw new InvalidDataException("Skin dimensions do not match the geometry.");
        var names=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<Joints.Length;i++) {
            var joint=Joints[i];
            if(string.IsNullOrWhiteSpace(joint.Name)||!names.Add(joint.Name)||joint.Parent < -1||joint.Parent>=i)
                throw new InvalidDataException("Joint names must be unique and parents must precede children.");
            if(!Finite(joint.BindPosition)||!float.IsFinite(joint.BindRotation.LengthSquared())||Math.Abs(joint.BindRotation.LengthSquared()-1)>1e-5f)
                throw new InvalidDataException("Bind transforms must be finite with unit rotations.");
        }
        foreach(var weights in Weights) {
            if(weights.Length is <1 or >4)throw new InvalidDataException("The native projection needs one to four positive influences per vertex.");
            var seen=new HashSet<int>();
            foreach(var weight in weights)
                if(weight.Joint<0||weight.Joint>=Joints.Length||!seen.Add(weight.Joint)||!float.IsFinite(weight.Weight)||weight.Weight<=0||weight.Weight>1)
                    throw new InvalidDataException("Invalid, repeated or nonpositive skin influence.");
            if(Math.Abs(weights.Sum(w=>(double)w.Weight)-1)>1e-5)throw new InvalidDataException("Skin weights must sum to one.");
        }
    }

    public Matrix4x4[] GlobalTransforms(int rotatedJoint=-1,float degrees=0,Vector3? localAxis=null)
    {
        if(rotatedJoint < -1||rotatedJoint>=Joints.Length||!float.IsFinite(degrees))throw new ArgumentOutOfRangeException(nameof(rotatedJoint));
        if(localAxis is {} axis&&(!Finite(axis)||!float.IsFinite(axis.LengthSquared())||axis.LengthSquared()<1e-12f))throw new ArgumentException("Use a finite, nonzero rotation axis.",nameof(localAxis));
        var matrices=new Matrix4x4[Joints.Length];
        for(int i=0;i<Joints.Length;i++) {
            var joint=Joints[i];
            // System.Numerics uses row vectors. A joint-local delta precedes its bind rotation.
            var delta=i==rotatedJoint?(localAxis is {} direction?Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(direction),degrees*MathF.PI/180):Matrix4x4.CreateRotationZ(degrees*MathF.PI/180)):Matrix4x4.Identity;
            var local=delta*Matrix4x4.CreateFromQuaternion(joint.BindRotation)*Matrix4x4.CreateTranslation(joint.BindPosition);
            matrices[i]=joint.Parent<0?local:local*matrices[joint.Parent];
        }
        return matrices;
    }

    public Vector3[] Deform(Vector3[] positions,int joint,float degrees,Vector3? localAxis=null)
    {
        Validate(positions.Length);
        var bind=GlobalTransforms();var pose=GlobalTransforms(joint,degrees,localAxis);
        var skin=new Matrix4x4[Joints.Length];
        for(int i=0;i<Joints.Length;i++) {
            if(!Matrix4x4.Invert(bind[i],out var inverse))throw new InvalidDataException("A bind transform is singular.");
            skin[i]=inverse*pose[i];
        }
        return positions.Select((p,i)=>Weights[i].Aggregate(Vector3.Zero,(sum,w)=>sum+Vector3.Transform(p,skin[w.Joint])*w.Weight)).ToArray();
    }

    public object Snapshot() => new {
        Format="DazLibraryLinearSkin/1",MatrixConvention="System.Numerics row vectors; global=local*parent; skin=inverse(bind)*pose",
        Joints=Joints.Select(j=>new{j.Name,j.Parent,Position=new[]{j.BindPosition.X,j.BindPosition.Y,j.BindPosition.Z},Rotation=new[]{j.BindRotation.X,j.BindRotation.Y,j.BindRotation.Z,j.BindRotation.W}}),
        Weights=Weights.Select(ws=>ws.Select(w=>new{w.Joint,w.Weight})),InfluenceWidth
    };

    private static bool Finite(Vector3 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&float.IsFinite(v.Z);
}
