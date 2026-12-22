# Provenance

Maintainer and project attribution: **Lucas Dash (LucasDash)**.

This repository isolates the standalone conversion code developed during December 2026 in a private character-transfer project. The source was extracted on 2026-12-22 from the accepted static and skeletal prototypes. Development used AI-assisted coding, synthetic numerical tests and local destination-engine experiments.

The original development files were not committed as a separate converter history. This repository begins with the extraction; its initial commit must not be represented as the original development date. The earlier private milestone reports and evidence stay private. No private repository history is imported or rewritten.

## Extraction record

[source-map.json](docs/source-map.json) records SHA-256 fingerprints of the original standalone source files and the extracted files. Original filenames are relative basenames; private directories, user accounts, credentials and source-character data are absent.

The extraction changes the C# namespace from `DazLibrary.DirectDson` to `DsonValve`, splits the existing executable into library, CLI and test projects, moves regression entry points into a test runner, and adds CLI help. The numerical conversion algorithms are preserved. The synthetic example's material directory is made generic.

Existing serialized format identifiers beginning with `DazLibrary` and the DMX identifier seed remain unchanged for output compatibility. They are data-format identifiers, not dependencies on a private framework. Future schema changes should be explicit migrations.

## Reference implementations and formats

The implementation was informed by the public [DSON specification](https://docs.daz3d.com/public/dson_spec/start), [DSON node transforms](https://docs.daz3d.com/public/dson_spec/object_definitions/node/start), Valve DMX conventions and installed destination-engine examples. Engine examples were used to inspect schema and behavior; no engine source or character payload is included.

[Datamodel.NET](https://github.com/Artfunkel/Datamodel.NET), [sourcepp](https://github.com/craftablescience/sourcepp), [DazBridgeUtils](https://github.com/daz3d/DazBridgeUtils) and [DazToUnreal](https://github.com/daz3d/DazToUnreal) were considered as interoperability references during the wider investigation. No source from those projects or third-party binaries is incorporated into this extraction. They are not dependencies.

The repository contains no DAZ figure definitions, purchased morphs, UV payloads, textures, native engine assemblies or editor automation. Embedded test documents and the two-joint mesh are programmatically authored synthetic fixtures.
