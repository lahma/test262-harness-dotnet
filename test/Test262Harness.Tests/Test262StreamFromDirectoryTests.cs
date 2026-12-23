namespace Test262Harness.Tests;

/// <summary>
/// Covers the ways to write the path of a suite that is a directory on disk.
/// </summary>
public class Test262StreamFromDirectoryTests
{
    // Below the current directory, so that a relative path reaches it whatever drive the temp directory is on.
    private readonly string _relativePath = $"test262harness-tests-{Guid.NewGuid():N}";

    private string FullPath => Path.GetFullPath(_relativePath);

    [OneTimeSetUp]
    public void CreateSuite()
    {
        var directory = Path.Combine(FullPath, "test", "language");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "sample.js"), "/*---\ndescription: sample\nflags: [noStrict]\n---*/\n");
    }

    [OneTimeTearDown]
    public void DeleteSuite()
    {
        Directory.Delete(FullPath, recursive: true);
    }

    private static void ShouldReadTheSuite(string baseDirectory)
    {
        var stream = Test262Stream.FromDirectory(baseDirectory, options => options.SubDirectories = ["language"]);
        stream.GetTestFiles().Select(x => x.FileName).Should().Equal(["test/language/sample.js"], "the suite is at {0}", baseDirectory);
    }

    [Test]
    public void ReadsARelativePath()
    {
        ShouldReadTheSuite(_relativePath);
        ShouldReadTheSuite($"./{_relativePath}");
        ShouldReadTheSuite($"{_relativePath}/test/..");
    }

    [Test]
    public void ReadsAnAbsolutePathOfThePlatform()
    {
        ShouldReadTheSuite(FullPath);
        ShouldReadTheSuite(FullPath + Path.DirectorySeparatorChar);
        ShouldReadTheSuite(FullPath.Replace(Path.DirectorySeparatorChar, '/'));
    }

    /// <summary>
    /// The syntax of Zio, which settings files use because it was once the only one that worked on Windows.
    /// </summary>
    [TestCase("/mnt/")]
    [TestCase("//mnt/")]
    public void ReadsAWindowsDriveBelowMnt(string prefix)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("Only Windows has drives.");
        }

        ShouldReadTheSuite($"{prefix}{char.ToLowerInvariant(FullPath[0])}{FullPath[2..].Replace('\\', '/')}");
    }

    [Test]
    public void ReportsADirectoryThatDoesNotExist()
    {
        var act = () => Test262Stream.FromDirectory($"{_relativePath}-missing");
        act.Should().Throw<DirectoryNotFoundException>().WithMessage($"*{_relativePath}-missing*");
    }
}
