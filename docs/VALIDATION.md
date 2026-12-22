# Validation boundaries

## Reproducible public checks

The suite creates its own small DSON documents, UV data and asymmetric two-joint rig. It covers bounded parsing, invalid counts/indices, coordinate conversion, UV seams, deterministic serialization, source hierarchy and weight validation, top-four projection, independent DMX readback and analytical rigid/blended deformation.

The extracted suite has 140 checks: 63 reader/SMD diagnostic, 25 static DMX, 28 skeletal/analytical and 24 rig/projection checks. The standalone solution builds with warnings treated as errors and no third-party package references. CI is configured for Windows and Linux; a checked-in workflow is not evidence that those hosted jobs have run.

Run the commands in the README to reproduce the public checks. Generated examples and character exports are not committed.

## Historical native observations

Before extraction, a separate private integration experiment used s&box 26.12.11 and an owner-held common Genesis 9 base definition. These are historical measured results, not tests reproducible from this repository alone:

| Observation | Measured result |
| --- | --- |
| Native editable geometry comparison | 50,312 triangles; zero measured position, UV, winding or material-assignment errors |
| Native skeleton | All 139 source nodes; exact parent relationships |
| Bone-preservation profile | No culling alone retained 126 nodes; adding one-frame `AnimBindPose` retained 139 in the tested ModelDoc configuration |
| Compiled bind buffers | 27,278 decoded vertices; zero unmatched positions |
| Controlled arm deformation | Repeated +35-degree rotation and restoration, compared with projected-weight CPU LBS |
| Posed silhouette IoU | 0.9980207 at the tested 320x320 fixed camera |
| Restored silhouette | Zero thresholded mask differences |
| Influence reduction | 1,592 of 25,182 positions reduced; full-weight versus top-four CPU maximum deviation 2.61259 mm for that pose |

Silhouettes used normalized RGB L1 distance with foreground threshold `>0.08` against a hidden-model background. Color-change counts used `>0.1`. Restored RGB had six differences above that threshold, eight under exact comparison. These are image metrics, not exact deformed-vertex equivalence.

The native source, materials, screenshots, character payloads and editor harness remain private. No native integration test is bundled here. Raw compiled skin weights, live GPU memory and runtime deformed-vertex coordinates were not read back. The pose test does not establish DAZ-evaluated deformation, full-character appearance, general retargeting or other engine-version compatibility.
