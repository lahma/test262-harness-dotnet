using System.Diagnostics;
using System.IO.Compression;

namespace Test262Harness.Tests;

/// <summary>
/// Runs the command-line tool as a process of its own, because it works in the current directory.
/// </summary>
public class GenerateCommandTests
{
    // The tool writes paths into Spectre.Console markup, where "[x]" is a style unless it is escaped.
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"test262harness-tests-[x]-{Guid.NewGuid():N}");

    // "test262-<sha>" is the name FromGitHub caches the archive under and the archive's root directory.
    private string SuiteDirectory => Path.Combine(_directory, "test262-abc123");

    [OneTimeSetUp]
    public void CreateSuite()
    {
        foreach (var subDirectory in Test262StreamOptions.DefaultSubDirectories)
        {
            Directory.CreateDirectory(Path.Combine(SuiteDirectory, "test", subDirectory));
        }

        File.WriteAllText(Path.Combine(SuiteDirectory, "test", "language", "sample.js"), "/*---\ndescription: sample\nflags: [noStrict]\n---*/\n");
    }

    [OneTimeTearDown]
    public void DeleteSuite()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private async Task ShouldGenerate(string targetPath, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = _directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        string[] allArguments = [Path.Combine(AppContext.BaseDirectory, "Test262Harness.Console.dll"), "generate", "--targetPath", targetPath, .. arguments];
        foreach (var argument in allArguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // FromGitHub looks for a cached archive in the temp directory.
        foreach (var variable in new[] { "TMP", "TEMP", "TMPDIR" })
        {
            startInfo.Environment[variable] = _directory;
        }

        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        process.ExitCode.Should().Be(0, "the tool wrote {0}", await output + await error);
        File.Exists(Path.Combine(_directory, targetPath, "Tests262Harness.Tests.language.generated.cs")).Should().BeTrue();
    }

    [Test]
    public async Task GeneratesFromASettingsFileAndADirectoryWithBracketsInTheirPaths()
    {
        await File.WriteAllTextAsync(Path.Combine(_directory, "brackets.json"), """{ "Namespace": "Generated.Tests" }""");

        await ShouldGenerate("from-directory", "--settings", "brackets.json", "--test262Directory", SuiteDirectory);
    }

    [Test]
    public async Task GeneratesFromACachedArchiveWithBracketsInItsPath()
    {
        ZipFile.CreateFromDirectory(SuiteDirectory, $"{SuiteDirectory}.zip", CompressionLevel.Fastest, includeBaseDirectory: true);

        await ShouldGenerate("from-archive", "--test262Sha", "abc123");
    }
}
