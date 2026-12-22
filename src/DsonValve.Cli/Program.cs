using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DsonValve;

internal static class Program
{
    private const string Usage = "Use --help | --export-synthetic-rig <new-absolute-output-directory> | --sample-smd | --inspect <absolute-path> | --audit-base <figure-dsf> <uv-dsf> | --convert-base <figure-dsf> <geometry-id> <uv-dsf> <uv-id> <new-output-directory> [material-directory] | --convert-skeletal-base <figure-dsf> <geometry-id> <uv-dsf> <uv-id> <new-output-directory> <material-directory> <pose-joint> | --verify-skeletal-dmx <absolute-dmx-path> <absolute-expected-json-path>";

    public static int Main(string[] args)
    {
        try
        {
            switch (args)
            {
                case ["--help"]:
                    Console.WriteLine(Usage);
                    return 0;
                case ["--verify-skeletal-dmx",var dmxPath,var expectedPath]:
                    Console.WriteLine(JsonSerializer.Serialize(SkeletalDmxVerifier.FromFiles(dmxPath,expectedPath)));
                    break;
                case ["--convert-skeletal-base",var figure,var geometry,var uv,var uvId,var output,var materials,var poseJoint]:
                    Console.WriteLine(JsonSerializer.Serialize(SkeletalBaseExport.Create(figure,geometry,uv,uvId,output,materials,poseJoint)));
                    break;
                case ["--export-synthetic-rig",var output]:
                    Console.WriteLine(JsonSerializer.Serialize(SyntheticSkinFixture.Export(output)));
                    break;
                case ["--convert-base", var figurePath, var geometryId, var uvPath, var uvId, var destination]:
                    Console.WriteLine(JsonSerializer.Serialize(StaticMeshExport.Create(figurePath,geometryId,uvPath,uvId,destination)));
                    break;
                case ["--convert-base", var figurePath, var geometryId, var uvPath, var uvId, var destination, var materialPrefix]:
                    Console.WriteLine(JsonSerializer.Serialize(StaticMeshExport.Create(figurePath,geometryId,uvPath,uvId,destination,materialPrefix)));
                    break;
                case ["--sample-smd"]:
                    Console.Write(ValveSmdProbe.RenderSample());
                    break;
                case ["--inspect", var path]:
                    var doc = DsonGeometryReader.Inspect(path);
                    Console.WriteLine($"kind={doc.Kind} gzip={doc.IsGzip} nodes={doc.SceneNodeCount} references={doc.GeometryReferenceCount} embedded={doc.Geometries.Count} empty={doc.Geometries.Count(g => g.PolygonCount == 0)}");
                    foreach (var shape in doc.Geometries.Where(g => g.PolygonCount > 0))
                        Console.WriteLine($"vertices={shape.VertexCount} polygons={shape.PolygonCount} triangles={shape.TriangleCount} materials={shape.MaterialGroupCount}");
                    break;
                case ["--audit-base", var figure, var uv]:
                    var audit = BaseAudit.Read(figure, uv, out var figureHash, out var uvHash);
                    Console.WriteLine($"figure_sha256={figureHash}\nuv_sha256={uvHash}");
                    Console.WriteLine($"joints={audit.JointCount} max_influences={audit.MaxInfluences} above_4={audit.OverFour} above_8={audit.OverEight}");
                    Console.WriteLine(FormattableString.Invariant($"max_dropped_4={audit.MaxDroppedFour:F10} max_dropped_8={audit.MaxDroppedEight:F10}"));
                    Console.WriteLine($"uv_pairs={audit.UvCount} corner_overrides={audit.OverrideCount}");
                    break;
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException or NotSupportedException
            or ArgumentException or UnauthorizedAccessException)
        {
            // Suppress file paths and JSON fragments for diagnostics that may be shared.
            Console.Error.WriteLine(error is InvalidDataException or NotSupportedException
                ? error.Message : $"The local DSON operation failed ({error.GetType().Name}). Preserve any partial output and check the selected paths.");
            return 1;
        }
    }
}
