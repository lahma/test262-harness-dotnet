# AGENTS.md

Instructions for coding agents working in this repository. `CLAUDE.md` only imports this file, so write them here.

Test262Harness reads the [test262](https://github.com/tc39/test262) ECMAScript conformance suite (`src/Test262Harness`) and generates C# test suites from it, for NUnit or TUnit (`src/Test262Harness.Generator`, run through the `test262` tool in `src/Test262Harness.Console`). JavaScript engines and parsers run those suites against themselves: Jint uses the NUnit output, Acornima the TUnit output. They pin a version of the tool, so a change to the generated code reaches them with their next update. `src/Test262Harness.Runner` is a sample, not a product.

## Build and test

- `./build.cmd Compile Test Pack` (`./build.sh` on Linux and macOS) runs what CI runs on a pull request, through [Fallout](https://fallout.build/). Plain `dotnet build` and `dotnet test test/Test262Harness.Tests` work too. Build output goes to `artifacts/`.
- The whole test project is quick, so run it once when the change is done. The tests run on VSTest: `--filter "FullyQualifiedName~SomeTest"` picks one. A change to Markdown files alone needs no build or test, and CI skips it.
- `CanLoadFromGitHub`, `AgreesWithYamlDotNetOnTheWholeSuite` and `MatchesZipArchiveOnAWholeSuite` read a full test262 archive, which they download from GitHub into the temp directory the first time. The last two read the archive named by `TEST262_PARITY_ZIP` instead when it is set.

Two kinds of change need more than the tests:

- **C# in the templates.** The snapshots compare the generated code as text, and nothing compiles it. Generate a suite with the changed tool (`dotnet run --project src/Test262Harness.Console -- generate`, `-s` names the settings file) and build it in a test project for that framework.
- **`#if` branches in `src/Test262Harness`.** The tests run on `net10.0` only, so the `netstandard2.0` branches compile but never run. A small `net8.0` app that references the library gets that build and can exercise them.

## Generated code

- Change the NUnit and TUnit templates (`src/Test262Harness.Generator/Templates`) together, unless the change concerns one framework only. Keep the README's settings table and its table of NUnit and TUnit attributes in step.
- The same input has to generate the same test code on every run and every machine, so that regenerating a suite shows only real changes: no times, random values or culture-dependent ordering. Only the header comment names the command line and the settings file. The one exception is a relative `SuiteDirectory`: the generated tests open it from another working directory, so the generator writes its full path.
- `Snapshot.Verify` compares the output with `test/Test262Harness.Tests/Snapshots/*.verified.cs`. A failing test writes a `*.received.cs` next to the verified file: read the difference, then copy it over the verified file to accept it.
- A new setting goes into `TestSuiteGeneratorOptions` and the README's settings table, and into `GenerateCommand` in `src/Test262Harness.Console/Program.cs` when the command line should override it.

## Conventions

- Licenses restrict two packages: FluentAssertions stays on 7.x, because 8 and later need a paid license for commercial use, and Verify stays out, which is why the tests have a snapshot helper of their own.
- `Test262Harness.snk` is checked in, but `SignAssembly` is `false`. Leave both as they are unless the task is to change how assemblies are signed.
- Fallout generates `.github/workflows/*.yml` from the attributes in `build/Build.CI.GitHubActions.cs`, and `.fallout/build.schema.json` from the build class. Change the source and run any build, which rewrites them; edits to the generated files are lost.
- A Fallout upgrade, Dependabot's included, can change what the build generates: run a build on it and commit the result with the upgrade. `11.0.*` is a retired line, older than the current 10.x releases despite its number.

## Releasing

Pushing a `vX.Y.Z` tag publishes to nuget.org. When asked for a release, follow `.claude/skills/release/SKILL.md`.
