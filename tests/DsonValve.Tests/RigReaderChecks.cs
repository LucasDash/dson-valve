using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DsonValve;

internal static class RigReaderChecks
{
    internal static void Run()
    {
        int passed=0;
        void Check(bool condition,string name){if(!condition)throw new InvalidDataException("Rig reader check failed: "+name);passed++;}
        JsonObject Fixture() {
            var root=JsonNode.Parse(ValveSmdProbe.Sample)!.AsObject();
            root["node_library"]=JsonNode.Parse("""
            [{"id":"root","name":"source root","type":"figure"},
             {"id":"child","name":"source child","type":"bone","parent":"#root","rotation_order":"XZY",
              "center_point":[{"id":"x","value":12},{"id":"y","value":24},{"id":"z","value":34}],
              "orientation":[{"id":"x","value":90},{"id":"y","value":20},{"id":"z","value":10}],
              "formulas":[{"output":"#child?rotation/x","operations":[]}]}]
            """);
            root["modifier_library"]=JsonNode.Parse("""
            [{"id":"skin","skin":{"node":"#root","geometry":"#fixture","vertex_count":5,"joints":[
              {"node":"#root","node_weights":{"count":5,"values":[[0,1],[1,1],[2,0.25],[3,0.25],[4,0.5]]}},
              {"node":"#child","node_weights":{"count":3,"values":[[2,0.75],[3,0.75],[4,0.5]]}}]}}]
            """);return root;
        }
        DsonBaseRig Read(JsonObject doc){using var input=new MemoryStream(Encoding.UTF8.GetBytes(doc.ToJsonString()));return DsonRigReader.Read(input,"fixture");}
        void Reject(Action<JsonObject> change,string name){var doc=Fixture();change(doc);try{Read(doc);}catch(Exception e)when(e is InvalidDataException or NotSupportedException){passed++;return;}throw new InvalidDataException("Expected rig rejection: "+name);}
        var rig=Read(Fixture());var projection=rig.ProjectFour();
        Check(rig.Nodes.Length==2&&rig.DeclaredSkinJoints==2,"source hierarchy inventory");
        Check(rig.Nodes[1].Name=="source child"&&projection.Joints[1].Name=="child","source identity and internal name retained");
        Check(rig.Nodes[1].RotationOrder=="XZY"&&rig.Nodes[1].FormulaOutputs.Length==1,"order and deferred formulas retained");
        Check(projection.Joints[1].BindRotation==Quaternion.Identity,"orientation is not copied into a rest rotation");
        Check(Vector3.Distance(projection.GlobalTransforms()[1].Translation,DsonStaticMesh.ToSource(new Vector3(12,24,34)))<1e-5,"centers and axis/unit conversion");
        Check(projection.Weights[2][0]==new DmxWeight(1,0.75f)&&projection.Weights[2][1]==new DmxWeight(0,0.25f),"joint association and descending weights");
        var names=new[]{"z","d","c","b","a"};var tied=Enumerable.Range(0,5).Select(i=>new DsonSourceWeight(i,0.2)).ToArray();
        var selected=DsonBaseRig.Project(tied,names);
        Check(selected.Select(w=>w.Joint).SequenceEqual(new[]{4,3,2,1})&&selected.All(w=>w.Weight==0.25f),"top four, stable tie breaking and renormalization");
        Check(DsonBaseRig.Project(tied.Reverse().ToArray(),names).SequenceEqual(selected),"projection independent of source joint enumeration");
        Reject(d=>d["node_library"]![1]!["parent"]="#missing","unresolved parent");
        Reject(d=>d["node_library"]![1]!["parent"]="#child","self parent");
        Reject(d=>d["node_library"]![1]!["id"]="root","duplicate node ID");
        Reject(d=>d["node_library"]![1]!["rotation_order"]="invalid","rotation order");
        Reject(d=>d["node_library"]![1]!["general_scale"]=JsonNode.Parse("{\"value\":2}"),"nonunit rest scale");
        Reject(d=>d["node_library"]![1]!["rotation"]=JsonNode.Parse("[{\"id\":\"x\",\"value\":1},{\"id\":\"y\",\"value\":0},{\"id\":\"z\",\"value\":0}]"),"nonzero rest rotation");
        Reject(d=>d["modifier_library"]![0]!["skin"]!["node"]="#child","incorrect skin root");
        Reject(d=>d["modifier_library"]![0]!["skin"]!["vertex_count"]=4,"skin vertex count");
        Reject(d=>d["modifier_library"]![0]!["skin"]!["joints"]![0]!["scale_weights"]=new JsonObject(),"unsupported scale weights");
        Reject(d=>d["modifier_library"]![0]!["skin"]!["joints"]![1]!["node"]="#missing","unknown weighted joint");
        Reject(d=>d["modifier_library"]![0]!["skin"]!["joints"]![1]!["node"]="other.dsf#child","external joint reference");
        Reject(d=>d["modifier_library"]![0]!["skin"]!["joints"]![0]!["node_weights"]!["values"]![0]![1]=-1,"negative source weight");
        Reject(d=>d["modifier_library"]![0]!["skin"]!["joints"]![0]!["node_weights"]!["values"]![0]![1]=0,"unweighted vertex");
        Reject(d=>d["modifier_library"]![0]!["skin"]!["joints"]![0]!["node_weights"]!["values"]![0]![0]=99,"invalid weight vertex");
        Reject(d=>d["modifier_library"]![0]!["skin"]!["joints"]![0]!["node_weights"]!["values"]![1]![0]=0,"duplicate source vertex weight");
        Reject(d=>d["modifier_library"]![0]!["skin"]!["joints"]![0]!["node_weights"]!["values"]![0]![1]=0.5,"unnormalized source weights");
        Console.WriteLine($"Passed {passed} base-rig parsing and weight-projection checks.");
    }
}
