# Format and evaluation limits

## DSON input

The reader accepts plain UTF-8 or gzip, with optional UTF-8 BOM. Inspection classifies documents and counts references; it does not open those references or evaluate scene instances. Conversion requires exact embedded geometry and UV-set IDs with matching declared default UV identity.

Reader limits include 64 MiB on disk, 128 MiB decoded, JSON depth 128 and one million vertices or polygons per shape. It validates declared counts, indices, finite coordinates and duplicate consumed fields. Triangles and quads are supported; placeholders are not convertible geometry.

Use stream APIs when a host supplies its own access policy. Standalone file APIs require absolute local paths. Export paths additionally reject filesystem links and network drives. A host using a lower-level reader must enforce its own permitted roots and link policy.

## Geometry and coordinate policy

DAZ centimeters `(X,Y,Z)` become native inches `(Z,X,Y)/2.54`, preserving handedness. Quads split on A-C. Smooth normals are derived from area-weighted triangle normals. Position and per-corner UV indices remain independent across seams. This does not reproduce an application's evaluated subdivision, triangulation, custom normals or tangents.

## Skeletal case

The source must have one figure root and local parents preceding children, zero authored rest rotations/translations, unit scales and general node weights. Parent-relative bind origins derive from center differences. Source orientation and rotation-order metadata are retained. Orientation cancels around an identity authored rotation; copying its Euler values into native bind rotations would be incorrect for this case.

Canonical positive source weights remain in double precision. The destination policy keeps the four strongest influences, breaks ties by ordinal node ID and renormalizes. This is a chosen approximation, not a universal engine limit. The numerical pose reference is a 35-degree native model-space +X rotation; it is not a DAZ Euler-channel evaluation.

Formulas, ERC/JCMs, joint-center adjustments, morphs, scene composition, followers, animation, subdivision and simulation are not evaluated.

## Valve output

The supported writer emits text DMX `keyvalues2 4`, model 22, including skeletal hierarchy and packed position-based weights when supplied. The independent verifier supports this bounded single-mesh layout, not arbitrary DMX documents. Material labels can be mapped to explicit asset-relative `surface_N.vmat` references; materials and textures themselves are not generated.

The SMD command only writes a small synthetic diagnostic, with its older test coordinate policy. It is not the real conversion backend and has no demonstrated Source 1 model-compilation or character-transfer guarantee. No binary DMX, MDL, VMDL compiler or general Valve-format codec is included.

Serialized `DazLibrary.../1` identifiers and DMX ID seeds are retained compatibility values. Namespace renaming does not change them.
