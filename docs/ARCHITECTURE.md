# Architecture

```mermaid
flowchart LR
  D[Explicit DSON geometry and UV inputs] --> R[Validated geometry and source rig]
  R --> P[Destination coordinates and influence projection]
  P --> W[Text DMX writer]
  W --> E[External destination editor and compiler]
```

`DsonValve.Core` is a standard-library-only class library. Geometry inspection and reading, static mesh construction, skeletal projection and DMX serialization are separate operations. The writer can receive application-constructed meshes and joint data, so DSON is not required as its input source.

`DsonValve.Cli` selects files, invokes internal experimental packaging helpers and emits local manifests. It has no editor connection, asset registration, publishing or network service. Existing output directories are refused. The caller remains responsible for choosing authorized input locations and handling partial output if a write fails.

`DsonValve.Tests` is an executable regression suite with synthetic data. It is excluded from the CLI and core runtime dependencies. Two named friend assemblies let the CLI and tests exercise internal prototype helpers without expanding the public API.

The initial public API preserves the extracted types. It is experimental: arrays in mesh and skin records are caller-owned mutable data. Validate custom inputs and do not mutate them concurrently with conversion. Native resource compilation, reimport identity, materials and engine-specific scene behavior belong to destination adapters outside this repository.
