# RazorEngine implementation documentation 

## Building

The .NET 8 SDK builds the repository. Open `RazorEngine.Core.sln` or run:

```bash
dotnet restore RazorEngine.Core.sln
dotnet build RazorEngine.Core.sln -c Release
dotnet test RazorEngine.Core.sln -c Release
dotnet pack src/source/RazorEngine.Core/RazorEngine.Core.csproj -c Release -o artifacts
```

`dotnet test` runs on Windows (full .NET Framework) and on Linux (Mono).

There is one target, `net451`, and one package, `RazorEngine`. The old Paket/FAKE build, the `Net40` / `Net45` / `Razor4` solution platforms, and the 3.x package line are gone.

## General overview:

This project aims to be a very flexible, extendable and good performing templating engine based on the Razor parser (`Microsoft.AspNetCore.Razor`).
Everybody familiar with Razor can start building templates very quickly.

### Issues / Features / TODOs

New features are accepted via github pull requests (so just fork away right now!): https://github.com/Antaris/RazorEngine

Issues and TODOs are tracked on github, see: https://github.com/Antaris/RazorEngine/issues

Discussions/Forums can be found here: https://groups.google.com/forum/#!forum/razorengine

### Versioning: 

http://semver.org/ like versioning.

#### X.Y.Z (Major)

X is the major Razor-Parser version that is used. Different X numbers are not guaranteed to be runtime-compatible.

Y is the minor version. Y version changes add features and fix bugs but "should" be backwards compatible.
Breaks can happen if you use the API in an unexpected way.

Z version changes are bug-fixes and are highly backwards compatible.

#### General considerations.

* From 4.6.0 the repository builds only the Razor 4 line (`net451`, `Microsoft.AspNetCore.Razor`). The 3.x packages stay on NuGet for `net40` / `net45` and are not built here.
* 5.0.0 removes `IsolatedRazorEngineService`. `MinVerMinimumMajorMinor` is `5.0`.
* The package version is the git tag on the commit (`5.0.0`, `5.0.0-beta.1`). MinVer reads it. Tags have no `v` prefix.
* `AssemblyVersion` follows the release (`5.0.0.0` for `5.0.0`), as earlier releases did.
* Incrementing the Y version should be backwards compatible, if you do not use the API in unexpected ways.
* Incrementing the Z version is fully backwards compatible.

### High level documentation ordered by project.

- `RazorEngine.Core`: The Core of the RazorEngine framework, including the Roslyn compiler. This is the NuGet package.

- `RazorEngine.Mvc`: A template base-class implementation which uses MVC classes to get the @Html and @Url features. Not packed.

- `RazorEngine.Hosts.Console`: A simple console application showing the beauty of RazorEngine.


### The Project structure:

- /RazorEngine.Core.sln

	SDK-style solution. `Debug` and `Release` are the only configurations.

- /src/source/

	Library and sample projects. `RazorEngine.Core` is the package. `RazorEngine.Mvc` and `RazorEngine.Hosts.Console` are samples and are not packed.

- /src/test/

	`Test.RazorEngine.Core` and `Test.RazorEngine.Core.Roslyn` are the NUnit projects. `TestHelper` is a tiny assembly the tests copy next to themselves. `TestRunnerHelper` is a manual sample runner.

- /src/RazorEngine.snk

	Strong-name key. Public key token `9ee697374c7e744a`.

- /doc/

	Project documentation. The old FAKE / FSharp.Formatting site generator (`generateDocs.fsx`) was removed with the Paket build and is not part of CI.

- /bin/ and /obj/

	Build output, per project. Safe to delete.

Each packaged project has a `Test.${ProjectName}` project under `src/test` that holds its unit tests. `RazorEngine.Core` is the only packaged project. Its test assemblies are `Test.RazorEngine.Core` and `Test.RazorEngine.Core.Roslyn`.

