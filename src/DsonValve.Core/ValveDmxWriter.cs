using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace DsonValve;

/// <summary>Model 22 text DMX. Vertex and UV index streams remain independent.</summary>
public static class ValveDmxWriter
{
    public static string Write(DsonStaticMesh mesh,string? materialPrefix=null)
        => WriteCore(mesh,null,materialPrefix);

    public static string WriteSkinned(DsonStaticMesh mesh,DmxSkinning skin,string? materialPrefix=null)
    {
        skin.Validate(mesh.Positions.Length);
        return WriteCore(mesh,skin,materialPrefix);
    }

    private static string WriteCore(DsonStaticMesh mesh,DmxSkinning? skin,string? materialPrefix)
    {
        int influenceWidth=skin?.InfluenceWidth??0;
        if(materialPrefix is not null && (materialPrefix.Length==0||materialPrefix[0]=='/'||materialPrefix.Contains("..",StringComparison.Ordinal)||materialPrefix.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='/'&&c!='_'&&c!='-')))
            throw new ArgumentException("Use a safe asset-relative material directory.",nameof(materialPrefix));
        var output=new StringBuilder("<!-- dmx encoding keyvalues2 4 format model 22 -->\n");
        string Id(string name) => new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("DazLibrary.StaticDmx/1/"+mesh.GeometryId+"/"+name)).AsSpan(0,16)).ToString("D");
        void Text(string text) => output.Append(text).Append('\n');
        void Field(string key,string type,string value) => Text($"{Q(key)} {Q(type)} {Q(value)}");
        void Begin(string type,string name,string? label=null) {Text(Q(type));Text("{");Field("id","elementid",Id(name));Field("name","string",label??name);}
        void Array(string key,string type,IEnumerable<string> values) {Text(Q(key)+" "+Q(type));Text("[");Text(string.Join(",\n",values.Select(Q)));Text("]");}
        void Transform(string name,Vector3? position=null,Quaternion? rotation=null) {
            Text("\"transform\" \"DmeTransform\"");Text("{");Field("id","elementid",Id(name));Field("name","string",name);
            Field("position","vector3",position is {} p?$"{F(p.X)} {F(p.Y)} {F(p.Z)}":"0 0 0");
            Field("orientation","quaternion",rotation is {} q?$"{F(q.X)} {F(q.Y)} {F(q.Z)} {F(q.W)}":"0 0 0 1");
            Field("scale","float","1");Text("}");
        }
        void References(string key,IEnumerable<string> names)=>Text(Q(key)+" \"element_array\" [ "+string.Join(", ",names.Select(n=>"\"element\" "+Q(Id(n))))+" ]");
        var corners=mesh.Triangles.SelectMany(t=>new[]{t.A,t.B,t.C}).ToArray();
        var uvCorners=mesh.Triangles.SelectMany(t=>new[]{t.Ua,t.Ub,t.Uc}).ToArray();
        Begin("DmElement","root");Field("model","element",Id("model"));Field("skeleton","element",Id("model"));Text("}");
        Begin("DmeModel","model");Transform("model_transform");Field("visible","bool","1");
        if(skin is null) {
            Text("\"children\" \"element_array\" [ \"element\" "+Q(Id("mesh_node"))+" ]");
            Text("\"jointList\" \"element_array\" []");
        } else {
            References("children",skin.Joints.Select((j,i)=>(j,i)).Where(x=>x.j.Parent<0).Select(x=>"joint_"+x.i).Append("mesh_node"));
            References("jointList",Enumerable.Range(0,skin.Joints.Length).Select(i=>"joint_"+i));
        }
        Field("upAxis","string","Z");Text("}");
        if(skin is not null)for(int i=0;i<skin.Joints.Length;i++) {
            var joint=skin.Joints[i];Begin("DmeJoint","joint_"+i,joint.Name);Transform("joint_transform_"+i,joint.BindPosition,joint.BindRotation);Field("visible","bool","1");
            References("children",skin.Joints.Select((j,index)=>(j,index)).Where(x=>x.j.Parent==i).Select(x=>"joint_"+x.index));Text("}");
        }
        Begin("DmeDag","mesh_node");Transform("mesh_transform");Field("shape","element",Id("mesh"));Text("}");
        Begin("DmeMesh","mesh");Field("visible","bool","1");Field("currentState","element",Id("bind"));
        Text("\"baseStates\" \"element_array\" [ \"element\" "+Q(Id("bind"))+" ]");
        Text("\"faceSets\" \"element_array\"");Text("[");
        var groups=mesh.Triangles.Select((t,i)=>(t,i)).GroupBy(x=>x.t.Material).OrderBy(g=>g.Key).ToArray();
        for(int group=0;group<groups.Length;group++) {
            var faces=groups[group];
            var material=faces.Key;
            Begin("DmeFaceSet","surface_"+material);
            Array("faces","int_array",faces.SelectMany(x=>new[]{x.i*3,x.i*3+1,x.i*3+2,-1}).Select(N));
            Text("\"material\" \"DmeMaterial\"");Text("{");Field("id","elementid",Id("material_"+material));
            Field("name","string",mesh.Materials[material]);Field("mtlName","string",MaterialPath(mesh,material,materialPrefix));Text("}");
            Text(group==groups.Length-1?"}":"},");
        }
        Text("]");Text("}");
        Begin("DmeVertexData","bind");Array("vertexFormat","string_array",skin is null?new[]{"position$0","normal$0","texcoord$0"}:new[]{"position$0","normal$0","texcoord$0","blendweights$0","blendindices$0"});
        if(skin is not null)Field("jointCount","int",N(influenceWidth));
        Field("flipVCoordinates","bool","0");
        Array("position$0","vector3_array",mesh.Positions.Select(v=>$"{F(v.X)} {F(v.Y)} {F(v.Z)}"));
        Array("position$0Indices","int_array",corners.Select(N));
        Array("normal$0","vector3_array",mesh.Normals.Select(v=>$"{F(v.X)} {F(v.Y)} {F(v.Z)}"));
        Array("normal$0Indices","int_array",corners.Select(N));
        Array("texcoord$0","vector2_array",mesh.Uvs.Select(v=>$"{F(v.X)} {F(v.Y)}"));
        Array("texcoord$0Indices","int_array",uvCorners.Select(N));
        if(skin is not null) {
            Array("blendweights$0","float_array",skin.Weights.SelectMany(ws=>Enumerable.Range(0,influenceWidth).Select(i=>i<ws.Length?ws[i].Weight:0)).Select(F));
            Array("blendindices$0","int_array",skin.Weights.SelectMany(ws=>Enumerable.Range(0,influenceWidth).Select(i=>i<ws.Length?ws[i].Joint:0)).Select(N));
        }
        Text("}");
        return output.ToString();
    }
    public static string MaterialPath(DsonStaticMesh mesh,int index,string? prefix)=>prefix is null?mesh.Materials[index]:prefix.TrimEnd('/')+"/surface_"+index.ToString(CultureInfo.InvariantCulture)+".vmat";
    private static string Q(string value) => "\""+value.Replace("\\","\\\\").Replace("\"","\\\"").Replace("\r","\\r").Replace("\n","\\n")+"\"";
    private static string N(int value)=>value.ToString(CultureInfo.InvariantCulture);
    private static string F(float value)=>value.ToString("R",CultureInfo.InvariantCulture);
}
