using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace DsonValve;

internal static class SkinningChecks
{
    internal static void Run()
    {
        int passed=0;
        void Check(bool condition,string name){if(!condition)throw new InvalidDataException("Skinning check failed: "+name);passed++;}
        void Reject(Action action,string name){try{action();}catch(Exception e)when(e is InvalidDataException or ArgumentException){passed++;return;}throw new InvalidDataException("Expected skin rejection: "+name);}
        var (mesh,skin)=SyntheticSkinFixture.Create();skin.Validate(mesh.Positions.Length);
        Check(skin.Joints.Length==2&&skin.InfluenceWidth==2,"two-joint fixture");
        var bind=skin.GlobalTransforms();
        Check(Vector3.Distance(Vector3.Transform(Vector3.Zero,bind[1]),new Vector3(0,1.5f,12))<1e-6,"child bind offset");
        Check(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitY,bind[1]),Vector3.UnitZ)<1e-6,"nontrivial bind basis");
        Check(skin.Deform(mesh.Positions,1,0).Zip(mesh.Positions).Max(p=>Vector3.Distance(p.First,p.Second))<1e-5,"bind reconstruction");
        Check(Vector3.Distance(skin.Deform(mesh.Positions,1,35)[4],mesh.Positions[4])>0.1f,"blended control lies away from the rotation axis");
        foreach(float angle in new[]{35f,-45f}) {
            var actual=skin.Deform(mesh.Positions,1,angle);
            // Independent closed-form rotation about world -Y, because the child bind is +90 degrees about X.
            float radians=angle*MathF.PI/180,c=MathF.Cos(radians),s=MathF.Sin(radians);
            var expected=mesh.Positions.Select((p,i)=>{
                var d=p-new Vector3(0,1.5f,12);var rotated=new Vector3(c*d.X-s*d.Z,d.Y,s*d.X+c*d.Z)+new Vector3(0,1.5f,12);
                float weight=skin.Weights[i].Where(w=>w.Joint==1).Sum(w=>w.Weight);return p+(rotated-p)*weight;
            }).ToArray();
            Check(actual.Zip(expected).Max(p=>Vector3.Distance(p.First,p.Second))<1e-5,"analytical rigid and blended deformation "+angle);
            Check(actual.Take(4).SequenceEqual(mesh.Positions.Take(4)),"unaffected root vertices "+angle);
        }
        var parented=skin with{Joints=new[]{skin.Joints[0] with{BindPosition=new Vector3(4,-3,2),BindRotation=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,MathF.PI/2)},skin.Joints[1]}};
        Check(Vector3.Distance(Vector3.Transform(Vector3.Zero,parented.GlobalTransforms()[1]),new Vector3(2.5f,-3,14))<1e-5,"row-vector local-parent composition");
        var dmx=ValveDmxWriter.WriteSkinned(mesh,skin,"test/materials");
        Check(dmx.Contains("\"jointCount\" \"int\" \"2\"",StringComparison.Ordinal)&&dmx.Contains("\"name\" \"string\" \"control_child\"",StringComparison.Ordinal),"skeletal DMX declarations");
        int Entries(string field)=>Regex.Matches(Regex.Match(dmx,"\\\""+Regex.Escape(field)+"\\\" \\\"(?:float|int)_array\\\"\\s*\\[([^]]*)\\]").Groups[1].Value,"\\\"[^\\\"]*\\\"").Count;
        Check(Entries("blendweights$0")==20&&Entries("blendindices$0")==20,"per-position packed influence arrays");
        Check(ValveDmxWriter.WriteSkinned(mesh,skin,"test/materials")==dmx,"deterministic skin serialization");
        using(var expected=JsonDocument.Parse(JsonSerializer.Serialize(new{Mesh=mesh.Snapshot(),Skin=skin.Snapshot()}))) {
            _=SkeletalDmxVerifier.Verify(dmx,expected.RootElement);passed++;
            int start=dmx.IndexOf("\"blendweights$0\" \"float_array\"",StringComparison.Ordinal);
            int value=dmx.IndexOf("\"1\"",start,StringComparison.Ordinal);
            Reject(()=>SkeletalDmxVerifier.Verify(dmx[..value]+"\"0.5\""+dmx[(value+3)..],expected.RootElement),"independent reader detects changed serialized weight");
            Reject(()=>SkeletalDmxVerifier.Verify(dmx.Replace("\"name\" \"string\" \"control_child\"","\"name\" \"string\" \"wrong_child\"",StringComparison.Ordinal),expected.RootElement),"independent reader detects wrong joint-list association");
        }
        var culture=CultureInfo.CurrentCulture;try{CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("pt-BR");Check(ValveDmxWriter.WriteSkinned(mesh,skin,"test/materials")==dmx,"culture-independent skin serialization");}finally{CultureInfo.CurrentCulture=culture;}
        DmxSkinning First(params DmxWeight[] weights)=>skin with{Weights=skin.Weights.Select((ws,i)=>i==0?weights:ws).ToArray()};
        Reject(()=>First(new DmxWeight(2,1)).Validate(mesh.Positions.Length),"unknown joint");
        Reject(()=>First(new DmxWeight(0,-1)).Validate(mesh.Positions.Length),"negative weight");
        Reject(()=>First(new DmxWeight(0,float.NaN)).Validate(mesh.Positions.Length),"nonfinite weight");
        Reject(()=>First(new DmxWeight(0,0)).Validate(mesh.Positions.Length),"zero influence");
        Reject(()=>First(new DmxWeight(0,0.5f)).Validate(mesh.Positions.Length),"unnormalized weights");
        Reject(()=>First(new DmxWeight(0,0.5f),new DmxWeight(0,0.5f)).Validate(mesh.Positions.Length),"duplicate influence");
        Reject(()=>First().Validate(mesh.Positions.Length),"unweighted vertex");
        Reject(()=>skin.Validate(mesh.Positions.Length+1),"vertex count mismatch");
        Reject(()=>(skin with{Joints=new[]{skin.Joints[0],skin.Joints[1] with{Parent=1}}}).Validate(mesh.Positions.Length),"cyclic parent");
        Reject(()=>(skin with{Joints=new[]{skin.Joints[0],skin.Joints[1] with{Name="control_root"}}}).Validate(mesh.Positions.Length),"duplicate joint name");
        Reject(()=>(skin with{Joints=new[]{skin.Joints[0],skin.Joints[1] with{BindRotation=default}}}).Validate(mesh.Positions.Length),"invalid bind quaternion");
        Console.WriteLine($"Passed {passed} skeletal DMX and analytical skinning checks.");
    }
}
