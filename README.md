[![Build](https://github.com/lahma/test262-harness-dotnet/actions/workflows/build.yml/badge.svg)](https://github.com/lahma/test262-harness-dotnet/actions/workflows/build.yml)
[![NuGet](https://img.shields.io/nuget/v/Test262Harness.svg)](https://www.nuget.org/packages/Test262Harness)
[![NuGet](https://img.shields.io/nuget/vpre/Test262Harness.svg)](https://www.nuget.org/packages/Test262Harness)
[![MyGet](https://img.shields.io/myget/test262harness/vpre/Test262Harness.svg?label=MyGet)](https://www.myget.org/feed/test262harness/package/nuget/Test262Harness)

# Test262-Harness-dotnet

This is a .NET test runner for Test262: [ECMAScript Test Suite](https://github.com/tc39/test262).
It includes parsing and downloading logic for the test suite in package Test262Harness and test suite
generator functionality via CLI too, Test262Harness.Console

## Usage

The generator can emit test suites for either NUnit or TUnit (select with the `TestFramework` setting,
which accepts `"NUnit"` or `"TUnit"`; the default is `"NUnit"`). The following projects utilize the test
suite generation and show how to create a test suite that is generated from a downloaded snapshot of the
test262 GitHub repository.

* [Jint](https://github.com/sebastienros/jint/tree/main/Jint.Tests.Test262)
  * Generates NUnit test suite to ensure compliance, suite can be run in parallel for faster feedback loop
* [esprima-dotnet](https://github.com/sebastienros/esprima-dotnet/tree/main/test/Esprima.Tests.Test262)
  * Generates NUnit test suite for parsing tests, also has [custom console logic](https://github.com/sebastienros/esprima-dotnet/blob/main/test/Esprima.Tests.Test262/Program.cs) to compare allow-list.txt for problematic files and progress getting the to parse properly 
* [acornima](https://github.com/adams85/acornima/tree/master/test/Acornima.Tests.Test262)
  * Generates TUnit test suite for parsing tests

First you need need to install the required package to your test project, it should look similar to this:

````xml
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.9.0" />
    <PackageReference Include="NUnit" Version="4.0.1" />
    <PackageReference Include="NUnit3TestAdapter" Version="4.5.0" />
    <PackageReference Include="Test262Harness" Version="1.0.0" />
  </ItemGroup>
````

Next you will need a configuration, similar to this (also check the configuration format section):

__Test262Harness.settings.json example__
```json5
{
  "SuiteGitSha": "28b31c0bf1960878abb36ab8597a0cae224a684d",
  "TargetPath": "./Generated",
  "Namespace": "My.Tests.Test262",
  "ExcludedFeatures": [
    "Atomics",
    "Temporal"
  ],
  "ExcludedFlags": [
    "async" 
  ],
  "ExcludedDirectories": [
    "annexB",
    "intl402"
  ],
  "ExcludedFiles": [
    "language/expressions/object/dstr-async-gen-meth-*",
    "language/expressions/assignment/fn-name-lhs-cover.js"
  ]
}
```

You need to create minimal test file stub to initialize your testing target, example from Jint project.

```c#
using System;
using System.IO;
using Esprima;
using Jint.Native;
using Jint.Native.ArrayBuffer;
using Jint.Runtime;
using Jint.Runtime.Descriptors;
using Jint.Runtime.Interop;
using Test262Harness;

namespace Jint.Tests.Test262;

public static partial class State
{
    /// <summary>
    /// Pre-compiled scripts for faster execution.
    /// </summary>
    public static readonly Dictionary<string, Script> Sources = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Handles initializing testing state.
/// </summary>
public partial class TestHarness
{
    private static partial Task InitializeCustomState()
    {
        foreach (var file in State.HarnessFiles)
        {
            var source = file.Program;
            State.Sources[Path.GetFileName(file.FileName)] = new JavaScriptParser(source, new ParserOptions(file.FileName)).ParseScript();
        }

        return Task.CompletedTask;
    }
}

public abstract partial class Test262Test
{
    private Engine BuildTestExecutor(Test262File file)
    {
        var engine = new Engine(cfg =>
        {
            var relativePath = Path.GetDirectoryName(file.FileName);
            cfg.EnableModules(new Test262ModuleLoader(State.Test262Stream.Options.FileSystem, relativePath));
        });

        if (file.Flags.Contains("raw"))
        {
            // nothing should be loaded
            return engine;
        }

        engine.Execute(State.Sources["assert.js"]);
        engine.Execute(State.Sources["sta.js"]);

        // initialize engine with Test262 expected host defined functions here
        // https://github.com/tc39/test262/blob/main/INTERPRETING.md#host-defined-functions

        engine.SetValue("print", new ClrFunction(engine, "print", (_, args) => TypeConverter.ToString(args.At(0))));
        // and more...

        // the cinded files that that are expected
        foreach (var include in file.Includes)
        {
            engine.Execute(State.Sources[include]);
        }

        return engine;
    }

    private static void ExecuteTest(Engine engine, Test262File file)
    {
        if (file.Type == ProgramType.Module)
        {
            engine.AddModule(file.FileName, builder => builder.AddSource(file.Program));
            engine.ImportModule(file.FileName);
        }
        else
        {
            engine.Execute(new JavaScriptParser(file.Program, new ParserOptions(file.FileName)).ParseScript());
        }
    }

    private partial bool ShouldThrow(Test262File testCase, bool strict)
    {
        return testCase.Negative;
    }
}
```


You also need the CLI tool that generates the test suite. Run this in your test project directory:

```
dotnet tool install Test262Harness.Console
```

It adds the tool to your tool manifest, `dotnet-tools.json`, and creates the manifest if there is none.

When everything is installed, you should be able to run:

```
dotnet tool restore
dotnet test262 generate
```

The tool targets .NET 10, so it needs .NET SDK 10.0.100 or later.

## Test262Harness.settings.json configuration file

List of most important things you can tweak in configuration file:

| Key                 | Default                  | Description                                                                                          |
|:--------------------|:-------------------------|------------------------------------------------------------------------------------------------------|
| SuiteGitSha         | none                     | The GitHub commit to use when downloading the test suite                                             |
| SuiteDirectory      | none                     | Root of a local test262 checkout, used when `SuiteGitSha` is not set (see below)                     |
| TargetPath          | none                     | Where to generate the file to                                                                        |
| Namespace           | Test262Harness.TestSuite | Namespace for the generated source files                                                             |
| TestFramework       | NUnit                    | Test framework to generate for: `NUnit` or `TUnit` (with xUnit assertions)                           |
| Parallel            | true                     | Whether to run the generated tests in parallel (see attribute mapping below)                         |
| SubDirectories      | `["annexB", "built-ins", "intl402", "language"]` | Sub-directories of test262's `test/` directory to generate from, all of which have to exist; add `"staging"` to also import the staged tests |
| ExcludedFeatures    | []                       | Any [feature](https://github.com/tc39/test262/blob/main/CONTRIBUTING.md#features) you want to ignore |
| ExcludedFlags       | []                       | Any [flag](https://github.com/tc39/test262/blob/main/CONTRIBUTING.md#flags) you want to ignore       |
| ExcludedDirectories | []                       | Any sub-directory you would like to ignore, for example annexB                                       |
| ExcludedFiles       | []                       | Files you would like to ignore: exact paths, optionally for one mode only, or globs (see below)      |
| ExcludedFilesSource | none                     | Text file with more `ExcludedFiles` entries, one per line (see below)                                |
| NonParallelFeatures | []                       | Features whose generated test methods should be isolated from the parallel run                       |
| NonParallelFlags    | []                       | Flags whose generated test methods should be isolated from the parallel run                          |
| NonParallelFiles    | []                       | Specific files (exact path or glob) whose generated test methods should be isolated                  |

`SuiteDirectory` is an absolute path, or one relative to the directory you run the tool in. For a checkout of only a part of test262, set `SubDirectories` to the directories it has. The generated tests read the suite from the same place. A relative path is written into them as a full path, so generate them on the machine that runs them. On Windows, write `C:/work/test262`; `/mnt/c/work/test262`, the only form that versions up to 1.5.0 accept there, still works.

The generated attributes differ by framework:

| Concern                    | NUnit                                                      | TUnit                                                        |
|:---------------------------|:-----------------------------------------------------------|:-------------------------------------------------------------|
| One-time setup             | `[SetUpFixture]` + `[OneTimeSetUp]` on `TestHarness`       | `[Before(Assembly)]` static method on `TestHarness`          |
| Test case                  | `[TestCase("file", strict, ...)]`                          | `[Test]` + `[Arguments("file", strict, ...)]`                |
| Per-case category          | `Category = "feature,flag"` (NUnit splits it on commas)    | `Categories = new[] { "feature", "flag" }`                   |
| Per-case ignore            | `IgnoreReason = "..."`                                     | `Skip = "..."`                                               |
| Fully ignored group        | `[Test]` + `[Ignore("...")]`                               | `[Test]` + `[Skip("...")]`                                   |
| Non-parallel group         | `[Parallelizable(ParallelScope.None \| ParallelScope.Children)]` | `[ParallelGroup("<Class>.<Method>")]`                  |
| Parallel base class marker | `[Parallelizable(ParallelScope.All)]` when `Parallel`      | `[NotInParallel]` when `Parallel` is `false` (TUnit runs in parallel by default) |
| Degree of parallelism      | one worker per core (NUnit's default)                      | `[assembly: ParallelLimiter<ProcessorCountParallelLimit>]` when `Parallel`: one test per core instead of TUnit's default of several |

TUnit's default runs several tests per core at once. A test262 test body is CPU-bound - it builds and runs a script
engine - so that only keeps more engines alive without finishing sooner: on the full suite with a Jint body, capping
it at one test per core took the run from ~45 s and a 12 GB peak working set to ~41 s and 6 GB.

Exclusion maps to the `[Ignore]` attribute (NUnit) or `[Skip]` attribute (TUnit) in the generated test suite.

An `ExcludedFiles` entry is one of:

- An exact path below test262's `test/` directory, without the leading `test/`, such as `language/expressions/assignment/fn-name-lhs-cover.js`. It excludes both the strict and the non-strict run of the file. Append `(default)` to exclude only the non-strict run, or `(strict mode)` to exclude only the strict one: `language/expressions/assignment/fn-name-lhs-cover.js(strict mode)`.
- A glob, such as `language/expressions/object/dstr-async-gen-meth-*`. A glob without a `/` matches the file name in any directory. Globs always exclude both runs; with a suffix they match nothing.

`ExcludedFilesSource` is the path of a text file, relative to the directory you run the tool in, whose entries are added to those of `ExcludedFiles`. Empty lines and lines that start with `#` are skipped, and in this file an entry may start with `test/`.

Non-parallel marking maps to `[Parallelizable(ParallelScope.None | ParallelScope.Children)]` (NUnit) or `[ParallelGroup("<Class>.<Method>")]` (TUnit) on the affected generated test method(s). NUnit gives such a method its own isolated queue, so the group never runs alongside the rest of the suite, while the cases *within* the group still run in parallel with each other. TUnit's parallel group does the same: each marked method is a group of its own, groups run one after another once the rest of the suite is done, and a group's cases run in parallel with each other. (TUnit's `[NotInParallel]` would instead run every case of the group one at a time.) That is what a timing-sensitive feature suite such as `Atomics.waitAsync` needs: those tests assert on elapsed time, and what makes them flaky is competing for CPU with the rest of the run, not running next to one another.

Because all tests under a given sub-directory (e.g. `built-ins/Atomics/waitAsync`) collapse into one generated method, marking any one entry isolates the whole group. File entries use the test262 forward-slash path format; esprima-style `(default)` / `(strict mode)` suffixes are not supported here (the attribute is method-level).

> Marking a group no longer serialises its cases against *each other*. If a group must run strictly one case at a time — because the cases share process-global state rather than merely being timing-sensitive — this setting is not sufficient on its own.

## Sharding the generated suite

`generate` accepts two command-line options for splitting the suite into independent slices so a CI matrix can compile and run them on separate runners in parallel:

| Option           | Default | Description                                                     |
|:-----------------|:--------|:----------------------------------------------------------------|
| `--shard-count`  | 1       | Total number of shards to split the suite into (1 = no sharding) |
| `--shard-index`  | 0       | Zero-based index of the shard to emit, in range `[0, shard-count)` |

```
dotnet test262 generate --shard-count 4 --shard-index 0
```

Each test file is assigned to a shard by a stable, order-independent hash of its name, so the assignment is deterministic across runs, machines and operating systems: shard *k* always contains the same files, the shards never overlap, and their union is exactly the full (unsharded) suite. Both strict and non-strict variants of a file always land in the same shard. Because the assignment does not depend on where generation runs, a shard generated on one operating system can be reused (e.g. from a cross-OS cache) by test jobs on any other.

## Branches and releases

- The recommended branch is __main__, any PR should target this branch
- The __main__ branch is automatically built and published on [MyGet](https://www.myget.org/feed/Packages/Test262Harness). Add this feed to your NuGet sources to use it: https://www.myget.org/F/test262harness/api/v3/index.json
- The __main__ branch is occasionally published on [NuGet](https://www.nuget.org/packages/Test262Harness)
