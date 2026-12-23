using System.Text.RegularExpressions;
using Test262Harness.TestSuite.Generator;
using Zio;
using Zio.FileSystems;

namespace Test262Harness.Tests;

public partial class TestSuiteGeneratorTests
{
    private static MemoryFileSystem CreateFixture()
    {
        var fs = new MemoryFileSystem();

        fs.CreateDirectory("/harness");
        fs.WriteAllText("/harness/assert.js", "// assert harness stub\n");
        fs.WriteAllText("/harness/sta.js", "// sta harness stub\n");

        fs.CreateDirectory("/test/built-ins/Atomics/waitAsync");
        fs.WriteAllText("/test/built-ins/Atomics/waitAsync/descriptor.js",
            "/*---\ndescription: Atomics.waitAsync descriptor\nfeatures: [Atomics.waitAsync, Atomics]\n---*/\n// body\n");
        fs.WriteAllText("/test/built-ins/Atomics/waitAsync/length.js",
            "/*---\ndescription: Atomics.waitAsync length\nfeatures: [Atomics.waitAsync, Atomics]\n---*/\n// body\n");

        fs.CreateDirectory("/test/built-ins/Foo");
        fs.WriteAllText("/test/built-ins/Foo/bar.js",
            "/*---\ndescription: Foo bar\nfeatures: [Foo]\n---*/\n// body\n");

        fs.CreateDirectory("/test/built-ins/Async");
        fs.WriteAllText("/test/built-ins/Async/baz.js",
            "/*---\ndescription: Async baz\nflags: [async]\n---*/\n// body\n");

        return fs;
    }

    private static async Task<string> GenerateBuiltInsOutput(TestSuiteGeneratorOptions options)
    {
        var fs = CreateFixture();
        var stream = Test262Stream.FromFileSystem(fs, opts =>
        {
            opts.SubDirectories = ["built-ins"];
            opts.GenerateInverseStrictTestCase = false;
            opts.LogInfo = (_, _) => { };
            opts.LogError = (_, _) => { };
        });

        var targetPath = Path.Combine(Path.GetTempPath(), "Test262HarnessGeneratorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(targetPath);

        try
        {
            options.TargetPath = targetPath;
            options.Namespace = "Generated.Tests";
            options.SuiteGitSha = "stable-sha-for-snapshot";

            var generator = new TestSuiteGenerator(options, usedSettingsFilePath: "stable-settings-path");
            await generator.Generate(stream);

            var content = await File.ReadAllTextAsync(Path.Combine(targetPath, "Tests262Harness.Tests.built-ins.generated.cs"));
            return StripGeneratedHeader(content);
        }
        finally
        {
            Directory.Delete(targetPath, recursive: true);
        }
    }

    private static async Task<string> GenerateBootstrapOutput(
        TestSuiteGeneratorOptions options,
        string suiteGitSha = "stable-sha-for-snapshot")
    {
        var fs = CreateFixture();
        var stream = Test262Stream.FromFileSystem(fs, opts =>
        {
            opts.SubDirectories = ["built-ins"];
            opts.GenerateInverseStrictTestCase = false;
            opts.LogInfo = (_, _) => { };
            opts.LogError = (_, _) => { };
        });

        var targetPath = Path.Combine(Path.GetTempPath(), "Test262HarnessGeneratorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(targetPath);

        try
        {
            options.TargetPath = targetPath;
            options.Namespace = "Generated.Tests";
            options.SuiteGitSha = suiteGitSha;

            var generator = new TestSuiteGenerator(options, usedSettingsFilePath: "stable-settings-path");
            await generator.Generate(stream);

            var content = await File.ReadAllTextAsync(Path.Combine(targetPath, "Tests262Harness.Test262Test.generated.cs"));
            return StripGeneratedHeader(content);
        }
        finally
        {
            Directory.Delete(targetPath, recursive: true);
        }
    }

    private static string StripGeneratedHeader(string source)
    {
        var lines = source.Replace("\r\n", "\n").Split('\n').ToList();
        var firstDivider = lines.FindIndex(l => l.StartsWith("//----", StringComparison.Ordinal));
        var secondDivider = firstDivider >= 0
            ? lines.FindIndex(firstDivider + 1, l => l.StartsWith("//----", StringComparison.Ordinal))
            : -1;
        if (secondDivider > 0)
        {
            lines.RemoveRange(firstDivider, secondDivider - firstDivider + 1);
        }
        return string.Join("\n", lines).TrimStart('\n');
    }

    [Test]
    public async Task DefaultSettingsEmitsNoNonParallelizable()
    {
        var output = await GenerateBuiltInsOutput(new TestSuiteGeneratorOptions());
        Snapshot.Verify(output, "cs");
    }

    [Test]
    public async Task NonParallelFeatureEmitsAttributeOnMatchedGroup()
    {
        var output = await GenerateBuiltInsOutput(new TestSuiteGeneratorOptions
        {
            NonParallelFeatures = ["Atomics.waitAsync"],
        });
        Snapshot.Verify(output, "cs");
    }

    [Test]
    public async Task NonParallelFlagEmitsAttributeOnMatchedGroup()
    {
        var output = await GenerateBuiltInsOutput(new TestSuiteGeneratorOptions
        {
            NonParallelFlags = ["async"],
        });
        Snapshot.Verify(output, "cs");
    }

    [Test]
    public async Task NonParallelFileGlobEmitsAttribute()
    {
        var output = await GenerateBuiltInsOutput(new TestSuiteGeneratorOptions
        {
            NonParallelFiles = ["built-ins/Atomics/waitAsync/*.js"],
        });
        Snapshot.Verify(output, "cs");
    }

    [Test]
    public async Task NonParallelFileExactEmitsAttribute()
    {
        var output = await GenerateBuiltInsOutput(new TestSuiteGeneratorOptions
        {
            NonParallelFiles = ["built-ins/Atomics/waitAsync/descriptor.js"],
        });
        Snapshot.Verify(output, "cs");
    }

    [Test]
    public async Task IgnoredGroupDoesNotGetNonParallelizable()
    {
        var output = await GenerateBuiltInsOutput(new TestSuiteGeneratorOptions
        {
            ExcludedFeatures = ["Atomics.waitAsync"],
            NonParallelFeatures = ["Atomics.waitAsync"],
        });
        Snapshot.Verify(output, "cs");
    }

    [Test]
    public async Task TUnitDefaultSettingsEmitsNoNonParallelizable()
    {
        var output = await GenerateBuiltInsOutput(new TestSuiteGeneratorOptions
        {
            TestFramework = TestFramework.TUnit,
        });
        Snapshot.Verify(output, "cs");
    }

    [Test]
    public async Task TUnitNonParallelAndIgnoredGroups()
    {
        var output = await GenerateBuiltInsOutput(new TestSuiteGeneratorOptions
        {
            TestFramework = TestFramework.TUnit,
            ExcludedFeatures = ["Atomics.waitAsync"],
            NonParallelFlags = ["async"],
        });
        Snapshot.Verify(output, "cs");
    }

    [Test]
    public async Task TUnitBootstrapDefaultSettings()
    {
        var output = await GenerateBootstrapOutput(new TestSuiteGeneratorOptions
        {
            TestFramework = TestFramework.TUnit,
        });
        Snapshot.Verify(output, "cs");
    }

    [Test]
    public async Task TUnitBootstrapNonParallel()
    {
        var output = await GenerateBootstrapOutput(new TestSuiteGeneratorOptions
        {
            TestFramework = TestFramework.TUnit,
            Parallel = false,
        });
        Snapshot.Verify(output, "cs");
    }

    /// <summary>
    /// The generated tests open the suite from a working directory of their own, where a relative path leads elsewhere.
    /// </summary>
    [Test]
    public async Task RelativeSuiteDirectoryIsWrittenAsAFullPath()
    {
        var output = await GenerateBootstrapOutput(new TestSuiteGeneratorOptions { SuiteDirectory = "../test262" }, suiteGitSha: "");
        output.Should().Contain($"SuiteDirectory = @\"{Path.GetFullPath("../test262")}\";");
    }

    [TestCase("/mnt/c/work/test262", "")]
    [TestCase("//mnt/c/work/test262", "")]
    [TestCase("../test262", "stable-sha-for-snapshot")]
    public async Task OtherSuiteDirectoriesAreWrittenAsConfigured(string suiteDirectory, string suiteGitSha)
    {
        var output = await GenerateBootstrapOutput(new TestSuiteGeneratorOptions { SuiteDirectory = suiteDirectory }, suiteGitSha);
        output.Should().Contain($"SuiteDirectory = @\"{suiteDirectory}\";");
    }

    [Test]
    public void SubDirectoriesDefaultMatchesStreamDefault()
    {
        // The settings-file option and the stream option have to start from the same set, or adding the setting
        // would silently change what every existing configuration generates.
        new TestSuiteGeneratorOptions().SubDirectories.Should().Equal(Test262StreamOptions.DefaultSubDirectories);
        new TestSuiteGeneratorOptions().SubDirectories.Should().NotContain("staging");
    }

    [Test]
    public async Task OnlyConfiguredSubDirectoriesAreGenerated()
    {
        (await GenerateSubDirectoryFileNames(["built-ins"])).Should().BeEquivalentTo("built-ins");
        (await GenerateSubDirectoryFileNames(["built-ins", "staging"])).Should().BeEquivalentTo("built-ins", "staging");
    }

    private static async Task<string[]> GenerateSubDirectoryFileNames(string[] subDirectories)
    {
        var fs = CreateFixture();
        fs.CreateDirectory("/test/staging/sm/Proxy");
        fs.WriteAllText("/test/staging/sm/Proxy/global-receiver.js",
            "/*---\ndescription: staged proxy test\n---*/\n// body\n");

        var stream = Test262Stream.FromFileSystem(fs, opts =>
        {
            opts.SubDirectories = subDirectories;
            opts.GenerateInverseStrictTestCase = false;
            opts.LogInfo = (_, _) => { };
            opts.LogError = (_, _) => { };
        });

        var targetPath = Path.Combine(Path.GetTempPath(), "Test262HarnessGeneratorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(targetPath);

        try
        {
            var options = new TestSuiteGeneratorOptions
            {
                TargetPath = targetPath,
                Namespace = "Generated.Tests",
                SuiteGitSha = "stable-sha-for-snapshot",
            };

            var generator = new TestSuiteGenerator(options, usedSettingsFilePath: "stable-settings-path");
            await generator.Generate(stream);

            return Directory.GetFiles(targetPath, "Tests262Harness.Tests.*.generated.cs")
                .Select(x => Path.GetFileName(x)["Tests262Harness.Tests.".Length..^".generated.cs".Length])
                .ToArray();
        }
        finally
        {
            Directory.Delete(targetPath, recursive: true);
        }
    }

    [Test]
    public async Task ShardingPartitionsSuiteWithoutOverlapOrLoss()
    {
        const int fileCount = 40;
        const int shardCount = 4;

        var all = await GenerateShardedTestFileNames(shardCount: 1, shardIndex: 0, fileCount);
        Assert.That(all, Has.Count.EqualTo(fileCount));

        var union = new HashSet<string>(StringComparer.Ordinal);
        var perShardCounts = new List<int>();
        for (var shardIndex = 0; shardIndex < shardCount; shardIndex++)
        {
            var shard = await GenerateShardedTestFileNames(shardCount, shardIndex, fileCount);
            perShardCounts.Add(shard.Count);
            foreach (var fileName in shard)
            {
                Assert.That(union.Add(fileName), Is.True, $"File {fileName} appeared in more than one shard");
            }
        }

        Assert.That(union, Is.EquivalentTo(all), "Union of all shards must equal the full (unsharded) suite");
        Assert.That(perShardCounts, Has.All.GreaterThan(0), "Every shard should receive at least one test");
    }

    [Test]
    public async Task ShardAssignmentIsDeterministic()
    {
        var first = await GenerateShardedTestFileNames(shardCount: 4, shardIndex: 1, fileCount: 40);
        var second = await GenerateShardedTestFileNames(shardCount: 4, shardIndex: 1, fileCount: 40);
        Assert.That(second, Is.EquivalentTo(first));
    }

    [Test]
    public void InvalidShardCountThrows()
    {
        Assert.Throws<ArgumentException>(() =>
            _ = new TestSuiteGenerator(new TestSuiteGeneratorOptions { ShardCount = 0 }, usedSettingsFilePath: null));
    }

    [Test]
    public void ShardIndexOutOfRangeThrows()
    {
        Assert.Throws<ArgumentException>(() =>
            _ = new TestSuiteGenerator(new TestSuiteGeneratorOptions { ShardCount = 4, ShardIndex = 4 }, usedSettingsFilePath: null));
        Assert.Throws<ArgumentException>(() =>
            _ = new TestSuiteGenerator(new TestSuiteGeneratorOptions { ShardCount = 4, ShardIndex = -1 }, usedSettingsFilePath: null));
    }

    private static MemoryFileSystem CreateShardingFixture(int fileCount)
    {
        var fs = new MemoryFileSystem();

        fs.CreateDirectory("/harness");
        fs.WriteAllText("/harness/assert.js", "// assert harness stub\n");
        fs.WriteAllText("/harness/sta.js", "// sta harness stub\n");

        fs.CreateDirectory("/test/built-ins/Sample");
        for (var i = 0; i < fileCount; i++)
        {
            fs.WriteAllText(
                $"/test/built-ins/Sample/test{i}.js",
                $"/*---\ndescription: sample {i}\n---*/\n// body {i}\n");
        }

        return fs;
    }

    private static async Task<HashSet<string>> GenerateShardedTestFileNames(int shardCount, int shardIndex, int fileCount)
    {
        var fs = CreateShardingFixture(fileCount);
        var stream = Test262Stream.FromFileSystem(fs, opts =>
        {
            opts.SubDirectories = ["built-ins"];
            opts.GenerateInverseStrictTestCase = false;
            opts.LogInfo = (_, _) => { };
            opts.LogError = (_, _) => { };
        });

        var targetPath = Path.Combine(Path.GetTempPath(), "Test262HarnessGeneratorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(targetPath);

        try
        {
            var options = new TestSuiteGeneratorOptions
            {
                TargetPath = targetPath,
                Namespace = "Generated.Tests",
                SuiteGitSha = "stable-sha-for-snapshot",
                ShardCount = shardCount,
                ShardIndex = shardIndex,
            };

            var generator = new TestSuiteGenerator(options, usedSettingsFilePath: "stable-settings-path");
            await generator.Generate(stream);

            var file = Path.Combine(targetPath, "Tests262Harness.Tests.built-ins.generated.cs");

            // A shard that received no files does not emit the sub-directory file at all.
            if (!File.Exists(file))
            {
                return new HashSet<string>(StringComparer.Ordinal);
            }

            var content = await File.ReadAllTextAsync(file);
            return ExtractTestCaseFileNames(content);
        }
        finally
        {
            Directory.Delete(targetPath, recursive: true);
        }
    }

    private static HashSet<string> ExtractTestCaseFileNames(string generated)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(generated, "\\[TestCase\\(\"(?<file>[^\"]+)\""))
        {
            set.Add(match.Groups["file"].Value);
        }

        return set;
    }
}
