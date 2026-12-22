# DSON Valve

An experimental, engine-independent C# library and CLI for reading explicitly selected DSON base geometry and writing Valve text DMX. Includes a bounded skeletal conversion path and synthetic regression checks.

Developed and maintained by **Lucas Dash / [LucasDash](https://github.com/LucasDash)**. See [provenance](PROVENANCE.md), [copyright and attribution](NOTICE), and [MIT license](LICENSE).

## Current capabilities

| Capability | Status |
| --- | --- |
| Plain/gzip DSON inspection | Implemented with size, depth and index validation |
| Explicit base geometry and declared default UV set | Implemented; preserves separate corner UV indices |
| Triangles and quads | Quads split on A-C; smooth normals derived from the resulting triangles |
| Skeletal base definition | Supports zero authored rest rotations/translations, unit scales and general node weights |
| Skin projection | Canonical full positive weights retained; deterministic top-four destination projection |
| DMX | Text `keyvalues2 4`, model 22, static or skeletal |
| SMD | Synthetic diagnostic only; general Source 1 character conversion is not implemented |
| Scene composition, morphs, formulas and followers | Not evaluated |

The code uses only the .NET standard library. It has no s&box, DAZ Studio, Blender, FBX SDK or third-party package dependency. A destination editor/compiler is still required to turn DMX into usable native engine resources. No native compiler, materials, VMDL authoring adapter or character assets are included.

## Build and test

Install a .NET 10 SDK, then run from this repository:

```sh
dotnet restore DsonValve.slnx -p:NuGetAudit=false
dotnet build DsonValve.slnx -c Release --no-restore
dotnet run --project tests/DsonValve.Tests -c Release --no-build
dotnet run --project src/DsonValve.Cli -c Release --no-build -- --help
```

The test executable constructs small synthetic inputs itself. It runs the extracted 63 reader, 25 static, 28 skinning and 24 rig checks. No DAZ purchase, content installation or editor session is needed. `NuGet.Config` clears package feeds because these projects have no package references.

## CLI examples

Use files you are entitled to process. Supply absolute local paths and fresh output directories; existing output is preserved. The following PowerShell variables describe your own inputs, not files bundled here:

```powershell
$cli = 'src/DsonValve.Cli/bin/Release/net10.0/DsonValve.Cli.dll'
$figure = (Resolve-Path 'path/to/your/figure.dsf').Path
$uv = (Resolve-Path 'path/to/your/default-uv.dsf').Path
$output = Join-Path $PWD 'exports/my-fresh-character'

dotnet $cli --inspect $figure
dotnet $cli --audit-base $figure $uv
dotnet $cli --convert-base $figure 'exact-geometry-id' $uv 'exact-uv-id' `
    $output 'characters/example/materials'
```

For a supported skeletal base definition, use a different fresh directory and select an existing joint for the numerical pose reference:

```powershell
$skeletalOutput = Join-Path $PWD 'exports/my-fresh-skeletal-character'
dotnet $cli --convert-skeletal-base $figure 'exact-geometry-id' $uv 'exact-uv-id' `
    $skeletalOutput 'characters/example/materials' 'exact-joint-id'
dotnet $cli --verify-skeletal-dmx (Join-Path $skeletalOutput 'mesh.dmx') `
    (Join-Path $skeletalOutput 'expected.json')
```

For a completely synthetic two-joint mesh:

```powershell
$synthetic = Join-Path $PWD 'exports/my-fresh-synthetic'
dotnet $cli --export-synthetic-rig $synthetic
dotnet $cli --verify-skeletal-dmx (Join-Path $synthetic 'mesh.dmx') `
    (Join-Path $synthetic 'expected.json')
```

Export packages contain a DMX mesh, a numerical reference snapshot and a completion manifest written last. Skeletal exports also contain source hierarchy metadata and canonical positive source weights. They can contain personal source paths and licensed character information: they are local working outputs and are ignored by this repository.

## Library use

Reference `src/DsonValve.Core/DsonValve.Core.csproj` from your application. The public entry points retain the prototype's API: `DsonGeometryReader`, `DsonStaticMesh`, `DmxSkinning` and `ValveDmxWriter`.

```csharp
using DsonValve;

var summary = DsonGeometryReader.Inspect(absoluteDsonPath);
var mesh = DsonStaticMesh.Read(figurePath, geometryId, uvPath, uvId);
string dmx = ValveDmxWriter.Write(mesh, "characters/example/materials");
```

You can construct a `DsonStaticMesh` and `DmxSkinning` from another trusted application and use the writer independently of the DSON reader. The explicit base-rig reader and export packaging remain internal experimental helpers used by the CLI. There is no general DSON scene evaluator or stable package API promise yet.

See [format and evaluation limits](docs/FORMATS.md), [architecture](docs/ARCHITECTURE.md), and [validation boundaries](docs/VALIDATION.md). DAZ and Valve names describe interoperability; no affiliation or endorsement is implied.
