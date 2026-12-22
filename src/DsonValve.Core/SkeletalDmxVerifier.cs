using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DsonValve;

/// <summary>Independent readback of this prototype's single-mesh text DMX contract. Not a general DMX codec.</summary>
internal static class SkeletalDmxVerifier
{
    internal static object Verify(string dmx,JsonElement expected)
    {
        if(!dmx.StartsWith("<!-- dmx encoding keyvalues2 4 format model 22 -->",StringComparison.Ordinal))throw new InvalidDataException("Unexpected skeletal DMX dialect.");
        var skin=expected.GetProperty("Skin");var joints=skin.GetProperty("Joints").EnumerateArray().ToArray();
        var positions=expected.GetProperty("Mesh").GetProperty("Positions").EnumerateArray().ToArray();
        var weights=skin.GetProperty("Weights").EnumerateArray().ToArray();
        int width=int.Parse(Field(dmx,"jointCount","int"),CultureInfo.InvariantCulture);
        if(width is <1 or >4||width!=skin.GetProperty("InfluenceWidth").GetInt32()||weights.Length!=positions.Length||positions.Length==0)throw new InvalidDataException("Serialized skin dimensions differ from the projection.");
        var actualWeights=Strings(Array(dmx,"blendweights$0","float_array")).Select(Number).ToArray();
        var actualIndices=Strings(Array(dmx,"blendindices$0","int_array")).Select(x=>int.Parse(x,CultureInfo.InvariantCulture)).ToArray();
        var actualPositions=Strings(Array(dmx,"position$0","vector3_array")).Select(Vector).ToArray();
        if(actualWeights.Length!=positions.Length*width||actualIndices.Length!=actualWeights.Length||actualPositions.Length!=positions.Length)throw new InvalidDataException("Serialized position or packed weight count differs.");
        float maxWeightError=0,maxPositionError=0;double maxSumError=0;
        for(int i=0;i<positions.Length;i++) {
            var row=weights[i].EnumerateArray().ToArray();double sum=0;
            if(row.Length<1||row.Length>width)throw new InvalidDataException("The expected projection has invalid row dimensions.");
            var p=positions[i];maxPositionError=Math.Max(maxPositionError,Vector3.Distance(actualPositions[i],new(p[0].GetSingle(),p[1].GetSingle(),p[2].GetSingle())));
            for(int slot=0;slot<width;slot++) {
                int index=i*width+slot;int wanted=slot<row.Length?row[slot].GetProperty("Joint").GetInt32():0;
                float target=slot<row.Length?row[slot].GetProperty("Weight").GetSingle():0;
                if(actualIndices[index]!=wanted||actualIndices[index]<0||actualIndices[index]>=joints.Length||actualWeights[index]<0||actualWeights[index]>1)throw new InvalidDataException("Serialized joint index or weight association differs.");
                maxWeightError=Math.Max(maxWeightError,Math.Abs(target-actualWeights[index]));sum+=actualWeights[index];
            }
            maxSumError=Math.Max(maxSumError,Math.Abs(sum-1));
        }
        var jointIds=References(Array(dmx,"jointList","element_array"));
        var starts=Matches(dmx,"(?m)^\"DmeJoint\"\\s*\\{");
        if(jointIds.Length!=joints.Length||starts.Count!=joints.Length||jointIds.Distinct(StringComparer.Ordinal).Count()!=joints.Length)throw new InvalidDataException("Serialized joint list differs.");
        var blocks=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<starts.Count;i++) {
            int end=i+1<starts.Count?starts[i+1].Index:dmx.IndexOf("\n\"DmeDag\"",starts[i].Index,StringComparison.Ordinal);
            if(end<0)throw new InvalidDataException("The skeletal mesh DAG is absent.");
            var block=dmx[starts[i].Index..end];string id=Field(block,"id","elementid");
            if(!Guid.TryParse(id,out _)||!blocks.TryAdd(id,block))throw new InvalidDataException("Invalid or repeated joint element ID.");
        }
        float maxBindPositionError=0,maxBindRotationError=0;
        for(int i=0;i<joints.Length;i++) {
            if(!blocks.TryGetValue(jointIds[i],out var block)||Field(block,"name","string")!=joints[i].GetProperty("Name").GetString())throw new InvalidDataException("Joint-list order does not match the intended names.");
            var expectedChildren=joints.Select((j,index)=>(j,index)).Where(x=>x.j.GetProperty("Parent").GetInt32()==i).Select(x=>jointIds[x.index]).OrderBy(x=>x,StringComparer.Ordinal);
            var actualChildren=References(Array(block,"children","element_array")).OrderBy(x=>x,StringComparer.Ordinal);
            if(!actualChildren.SequenceEqual(expectedChildren))throw new InvalidDataException("Serialized child hierarchy differs.");
            var p=joints[i].GetProperty("Position");maxBindPositionError=Math.Max(maxBindPositionError,Vector3.Distance(Vector(Field(block,"position","vector3")),new(p[0].GetSingle(),p[1].GetSingle(),p[2].GetSingle())));
            var rotation=Field(block,"orientation","quaternion").Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(Number).ToArray();
            var q=joints[i].GetProperty("Rotation");
            if(rotation.Length!=4)throw new InvalidDataException("A serialized bind rotation needs four components.");
            for(int component=0;component<4;component++)maxBindRotationError=Math.Max(maxBindRotationError,Math.Abs(rotation[component]-q[component].GetSingle()));
        }
        var modelStart=dmx.IndexOf("\"DmeModel\"",StringComparison.Ordinal);var modelEnd=starts[0].Index;
        var modelChildren=References(Array(dmx[modelStart..modelEnd],"children","element_array"));
        foreach(var item in joints.Select((joint,index)=>(joint,index)).Where(x=>x.joint.GetProperty("Parent").GetInt32()<0))
            if(!modelChildren.Contains(jointIds[item.index],StringComparer.Ordinal))throw new InvalidDataException("A skeleton root is not a model child.");
        if(maxWeightError>1e-7||maxSumError>1e-5||maxPositionError>1e-7||maxBindPositionError>1e-7||maxBindRotationError>1e-7)throw new InvalidDataException("Serialized skin data exceeds the readback tolerance.");
        return new{Passed=true,Contract="Prototype single-mesh text DMX v4/model22",Vertices=positions.Length,JointCount=joints.Length,InfluenceWidth=width,PackedSlots=actualWeights.Length,MaximumWeightError=maxWeightError,MaximumWeightSumError=maxSumError,MaximumPositionError=maxPositionError,MaximumLocalBindPositionError=maxBindPositionError,MaximumLocalBindRotationComponentError=maxBindRotationError,CompiledWeightReadback=false};
    }

    internal static object FromFiles(string dmxPath,string expectedPath)
    {
        StaticMeshExport.CheckOrdinary(dmxPath);StaticMeshExport.CheckOrdinary(expectedPath);
        if(new FileInfo(dmxPath).Length>32*1024*1024||new FileInfo(expectedPath).Length>32*1024*1024)throw new NotSupportedException("The bounded skin verifier admits files up to 32 MiB each.");
        using var expected=JsonDocument.Parse(File.ReadAllBytes(expectedPath));return Verify(File.ReadAllText(dmxPath),expected.RootElement);
    }

    private static MatchCollection Matches(string text,string pattern)=>Regex.Matches(text,pattern,RegexOptions.CultureInvariant,TimeSpan.FromSeconds(5));
    private static string Field(string text,string name,string type)
    {
        var matches=Matches(text,"\""+Regex.Escape(name)+"\"\\s+\""+Regex.Escape(type)+"\"\\s+\"((?:\\\\.|[^\"\\\\])*)\"");
        if(matches.Count==0)throw new InvalidDataException("A skeletal DMX scalar field is missing.");return Regex.Unescape(matches[0].Groups[1].Value);
    }
    private static string Array(string text,string name,string type)
    {
        var matches=Matches(text,"\""+Regex.Escape(name)+"\"\\s+\""+Regex.Escape(type)+"\"\\s*\\[([^\\]]*)\\]");
        if(matches.Count!=1)throw new InvalidDataException("A skeletal DMX array is missing or duplicated.");return matches[0].Groups[1].Value;
    }
    private static string[] Strings(string text)
    {
        const string pattern="\"((?:\\\\.|[^\"\\\\])*)\"";
        CheckConsumed(text,pattern);return Matches(text,pattern).Select(m=>Regex.Unescape(m.Groups[1].Value)).ToArray();
    }
    private static string[] References(string text)
    {
        const string pattern="\"element\"\\s+\"([a-fA-F0-9-]{36})\"";
        CheckConsumed(text,pattern);return Matches(text,pattern).Select(m=>m.Groups[1].Value).ToArray();
    }
    private static void CheckConsumed(string text,string pattern)
    {
        string remainder=Regex.Replace(text,pattern,"",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(5));
        if(remainder.Any(c=>!char.IsWhiteSpace(c)&&c!=','))throw new InvalidDataException("An unsupported token occurs in a skeletal DMX array.");
    }
    private static float Number(string text)=>float.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out var value)&&float.IsFinite(value)?value:throw new InvalidDataException("A serialized skin value is not finite.");
    private static Vector3 Vector(string text){var n=text.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(Number).ToArray();if(n.Length!=3)throw new InvalidDataException("A serialized position needs three components.");return new(n[0],n[1],n[2]);}
}
