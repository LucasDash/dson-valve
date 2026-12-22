using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using static DsonValve.DsonGeometryReader;

namespace DsonValve;

internal sealed record DsonRigNode(string Id,string Name,int Parent,string Type,Vector3 Center,Vector3 End,
    Vector3 Orientation,string RotationOrder,bool InheritsScale,string[] FormulaOutputs);
internal readonly record struct DsonSourceWeight(int Joint,double Weight);

internal sealed record DsonBaseRig(DsonRigNode[] Nodes,DsonSourceWeight[][] SourceWeights,int DeclaredSkinJoints,int ZeroSourceWeights)
{
    internal DmxSkinning ProjectFour()
    {
        var joints=Nodes.Select(n=>new DmxJoint(n.Id,n.Parent,
            DsonStaticMesh.ToSource(n.Center)-(n.Parent<0?Vector3.Zero:DsonStaticMesh.ToSource(Nodes[n.Parent].Center)),Quaternion.Identity)).ToArray();
        var names=Nodes.Select(n=>n.Id).ToArray();
        var weights=SourceWeights.Select(ws=>Project(ws,names)).ToArray();
        var result=new DmxSkinning(joints,weights);result.Validate(weights.Length);return result;
    }

    internal static DmxWeight[] Project(DsonSourceWeight[] weights,string[] names)
    {
        var kept=weights.OrderByDescending(w=>w.Weight).ThenBy(w=>names[w.Joint],StringComparer.Ordinal).Take(4).ToArray();
        double sum=kept.Sum(w=>w.Weight);
        if(kept.Length==0||!double.IsFinite(sum)||sum<=0)throw new InvalidDataException("No positive influences can be projected.");
        return kept.Select(w=>new DmxWeight(w.Joint,(float)(w.Weight/sum))).ToArray();
    }

    internal object Inventory() => new {
        Format="DazLibraryBaseRigInventory/1",NodeCount=Nodes.Length,DeclaredSkinJoints,ZeroSourceWeights,
        BindPolicy="Rigid authored rest case only: zero rotation/translation and unit scales. Orientation is retained; orientation*identity*inverse(orientation) cancels at rest. No formulas evaluated.",
        FormulaNodeCount=Nodes.Count(n=>n.FormulaOutputs.Length>0),FormulaCount=Nodes.Sum(n=>n.FormulaOutputs.Length),
        Nodes=Nodes.Select(n=>new{n.Id,n.Name,n.Parent,n.Type,CenterCm=V(n.Center),EndCm=V(n.End),OrientationDegrees=V(n.Orientation),n.RotationOrder,n.InheritsScale,n.FormulaOutputs})
    };

    internal object WeightStatistics()
    {
        var losses=SourceWeights.Select(ws=>ws.OrderByDescending(w=>w.Weight).Skip(4).Sum(w=>w.Weight)).ToArray();
        var affected=losses.Where(x=>x>0).ToArray();
        var sourceUsed=SourceWeights.SelectMany(ws=>ws).Select(w=>w.Joint).ToHashSet();
        var names=Nodes.Select(n=>n.Id).ToArray();
        var projectedUsed=SourceWeights.SelectMany(ws=>Project(ws,names)).Select(w=>w.Joint).ToHashSet();
        return new{Format="DazLibraryWeightProjection/1",Policy="Top four positive general node weights, descending weight, ordinal node ID for ties; renormalize retained weights. Full raw source distribution retained separately.",
            Vertices=SourceWeights.Length,DeclaredSkinJoints,MaximumInfluences=SourceWeights.Max(w=>w.Length),
            SourceUsedJointCount=sourceUsed.Count,ProjectedUsedJointCount=projectedUsed.Count,
            SourceUnweightedNodes=Nodes.Where((n,i)=>!sourceUsed.Contains(i)).Select(n=>n.Id),
            ProjectedUnweightedNodes=Nodes.Where((n,i)=>!projectedUsed.Contains(i)).Select(n=>n.Id),
            Histogram=SourceWeights.GroupBy(w=>w.Length).OrderBy(g=>g.Key).Select(g=>new{Influences=g.Key,Vertices=g.Count()}),
            AffectedVertices=affected.Length,MaximumDiscardedMass=losses.Max(),TotalDiscardedMass=losses.Sum(),MeanDiscardedMassOnAffected=affected.Length==0?0:affected.Average(),
            MaximumSourceNormalizationError=SourceWeights.Max(ws=>Math.Abs(ws.Sum(w=>w.Weight)-1)),ProjectionLimit=4};
    }

    internal static float[] V(Vector3 v)=>new[]{v.X,v.Y,v.Z};
}

/// <summary>Reads the supported rigid rest case from one explicit base figure; does not evaluate scene instances or formulas.</summary>
internal static class DsonRigReader
{
    private static readonly HashSet<string> Orders=new(new[]{"XYZ","YZX","ZYX","ZXY","XZY","YXZ"},StringComparer.Ordinal);

    internal static DsonBaseRig Read(Stream input,string geometryId)
    {
        using var document=ReadDocument(input,out _);var root=document.RootElement;
        if(Text(Required(root,"asset_info",JsonValueKind.Object),"type")!="figure")throw new NotSupportedException("Select an explicit base figure definition.");
        var geometries=ArrayItems(root,"geometry_library").Where(g=>Text(g,"id")==geometryId).ToArray();
        if(geometries.Length!=1)throw new InvalidDataException("Select one exact base geometry ID.");
        int vertexCount=ParseGeometry(geometries[0]).Positions.Count;
        var nodes=new List<DsonRigNode>();var indices=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var node in ArrayItems(root,"node_library")) {
            if(nodes.Count>=1024)throw new NotSupportedException("The bounded rig reader supports at most 1024 declared nodes.");
            var id=Text(node,"id");var name=Text(node,"name");var type=Text(node,"type");
            if(!indices.TryAdd(id,nodes.Count)||type is not ("figure" or "bone"))throw new InvalidDataException("Duplicate node ID or unsupported rig node type.");
            int parent=-1;
            if(TryField(node,"parent",out var parentValue)) {
                var parentId=Reference(parentValue);
                if(!indices.TryGetValue(parentId,out parent)||parent>=nodes.Count)throw new InvalidDataException("A local parent must precede its child.");
            }
            if((nodes.Count==0&&(type!="figure"||parent!=-1))||(nodes.Count>0&&(type!="bone"||parent<0)))throw new NotSupportedException("Use one figure root followed by its bone hierarchy.");
            string order=TryField(node,"rotation_order",out var orderValue)?String(orderValue):"XYZ";
            if(!Orders.Contains(order))throw new InvalidDataException("Unsupported rotation order.");
            bool inherits=parent<0||nodes[parent].Type!="bone";
            if(TryField(node,"inherits_scale",out var inheritValue)) {
                if(inheritValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new InvalidDataException("inherits_scale must be boolean.");
                inherits=inheritValue.GetBoolean();
            }
            var rotation=Channels(node,"rotation",Vector3.Zero);var translation=Channels(node,"translation",Vector3.Zero);
            var scale=Channels(node,"scale",Vector3.One);
            float general=TryField(node,"general_scale",out var generalChannel)?ChannelValue(generalChannel):1;
            if(rotation!=Vector3.Zero||translation!=Vector3.Zero||scale!=Vector3.One||general!=1)throw new NotSupportedException("This base-rig experiment requires zero rest rotation/translation and unit scale.");
            var outputs=ArrayItems(node,"formulas").Select(f=>Text(f,"output")).ToArray();
            nodes.Add(new(id,name,parent,type,Channels(node,"center_point",Vector3.Zero),Channels(node,"end_point",Vector3.Zero),Channels(node,"orientation",Vector3.Zero),order,inherits,outputs));
        }
        if(nodes.Count==0)throw new InvalidDataException("The figure has no declared skeleton.");
        var modifiers=ArrayItems(root,"modifier_library").ToArray();
        if(modifiers.Length!=1)throw new NotSupportedException("Select the base definition with one skin modifier.");
        var skin=Required(modifiers[0],"skin",JsonValueKind.Object);
        if(Reference(Required(skin,"node",JsonValueKind.String))!=nodes[0].Id||Reference(Required(skin,"geometry",JsonValueKind.String))!=geometryId
            ||!Required(skin,"vertex_count",JsonValueKind.Number).TryGetInt32(out int skinCount)||skinCount!=vertexCount||vertexCount==0)
            throw new InvalidDataException("Skin root, geometry and vertex count must match the selected figure.");
        var weights=new List<DsonSourceWeight>[vertexCount];
        for(int i=0;i<weights.Length;i++)weights[i]=new();
        var jointIds=new HashSet<string>(StringComparer.Ordinal);int zeroWeights=0;
        foreach(var joint in ArrayItems(skin,"joints")) {
            if(joint.EnumerateObject().Any(p=>p.Name is not ("id" or "node" or "node_weights")))throw new NotSupportedException("Axis-specific, scale, bulge or additional weighted-joint semantics are outside the general-weight experiment.");
            var id=Reference(Required(joint,"node",JsonValueKind.String));
            if(!jointIds.Add(id)||!indices.TryGetValue(id,out int index))throw new InvalidDataException("Duplicate or unresolved weighted joint.");
            var seen=new HashSet<int>();
            foreach(var pair in Values(joint,"node_weights",vertexCount).EnumerateArray()) {
                if(pair.ValueKind!=JsonValueKind.Array||pair.GetArrayLength()!=2)throw new InvalidDataException("A weight entry needs a vertex index and a value.");
                int vertex=Index(pair[0],vertexCount,"skin vertex");
                if(!seen.Add(vertex)||pair[1].ValueKind!=JsonValueKind.Number||!pair[1].TryGetDouble(out double weight)||!double.IsFinite(weight)||weight<0||weight>1)throw new InvalidDataException("Invalid or duplicate general weight.");
                if(weight==0){zeroWeights++;continue;}
                weights[vertex].Add(new(index,weight));
            }
        }
        foreach(var ws in weights)
            if(ws.Count==0||Math.Abs(ws.Sum(w=>w.Weight)-1)>1e-5)throw new InvalidDataException("Every base vertex needs a normalized source weight distribution.");
        return new(nodes.ToArray(),weights.Select(ws=>ws.ToArray()).ToArray(),jointIds.Count,zeroWeights);
    }

    private static Vector3 Channels(JsonElement node,string key,Vector3 fallback)
    {
        if(!TryField(node,key,out var channels))return fallback;
        if(channels.ValueKind!=JsonValueKind.Array||channels.GetArrayLength()!=3)throw new InvalidDataException("A transform channel vector needs x, y and z.");
        var values=new Dictionary<string,float>(StringComparer.Ordinal);
        foreach(var channel in channels.EnumerateArray()) {
            string id=Text(channel,"id");
            if(id is not ("x" or "y" or "z")||!values.TryAdd(id,ChannelValue(channel)))throw new InvalidDataException("Invalid or repeated transform channel axis.");
        }
        return new(values["x"],values["y"],values["z"]);
    }

    private static float ChannelValue(JsonElement channel)
    {
        var value=Required(channel,"value",JsonValueKind.Number);
        if(!value.TryGetSingle(out float n)||!float.IsFinite(n))throw new InvalidDataException("A transform channel must have a finite authored value.");
        return n;
    }
    private static string Reference(JsonElement value)
    {
        string text=Uri.UnescapeDataString(String(value));
        if(text.Length<2||text[0]!='#')throw new NotSupportedException("Only explicit local node and geometry references are supported.");
        return text[1..];
    }
    private static string String(JsonElement value)=>value.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(value.GetString())?value.GetString()!:throw new InvalidDataException("Expected a nonempty string.");
    private static bool TryField(JsonElement node,string name,out JsonElement value)
    {
        if(node.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Expected a rig object.");
        value=default;
        foreach(var property in node.EnumerateObject())if(property.NameEquals(name)) {
            if(value.ValueKind!=JsonValueKind.Undefined)throw new InvalidDataException("Duplicate consumed rig field.");
            value=property.Value;
        }
        return value.ValueKind!=JsonValueKind.Undefined;
    }
}
