using System.Text.RegularExpressions;
using Zio;
using Zio.FileSystems;

namespace Test262Harness;

/// <summary>
/// An enumerable instance that can be used to traverse all Test262 ECMAScript Test Suite (ECMA TR/104) test cases.
/// </summary>
/// <remarks>
/// Single test case file can produce either one or two <see cref="Test262File"/> instances based on whether it's
/// a module (always one) or a script file (two if both strict and non-strict mode will be tested).
/// </remarks>
#pragma warning disable CA1711
public sealed class Test262Stream
#pragma warning restore CA1711
{
    private Test262Stream(Test262StreamOptions options)
    {
        Options = options;
    }

    /// <summary>
    /// Options that this stream was constructed with.
    /// </summary>
    public Test262StreamOptions Options { get; }

    /// <summary>
    /// Creates an enumerable stream for test cases rooted to given base directory.
    /// </summary>
    /// <param name="baseDirectory">
    /// Base directory to use, this should have "harness" and "test" sub-directories like in https://github.com/tc39/test262 .
    /// A relative path starts from the current directory. On Windows, <c>/mnt/c/test262</c> also names <c>C:\test262</c>.
    /// </param>
    /// <param name="configure">
    /// Callback to call to configure options.
    /// </param>
    /// <returns>A stream that can be enumerated.</returns>
    public static Test262Stream FromDirectory(string baseDirectory, Action<Test262StreamOptions>? configure = null)
    {
        var physicalFileSystem = new PhysicalFileSystem();
        var root = ToFileSystemPath(physicalFileSystem, baseDirectory);
        return FromFileSystem(new ReadOnlyFileSystem(new SubFileSystem(physicalFileSystem, root)), configure);
    }

    /// <summary>
    /// Converts a path of the operating system to the syntax Zio has for it, which is <c>/mnt/c/...</c> on Windows.
    /// </summary>
    /// <remarks>
    /// That syntax was once the only one that worked on Windows, so settings files contain it, <c>//mnt/c/...</c>
    /// included. It has to be recognized first: to Windows these are a directory of the current drive and a network share.
    /// </remarks>
    private static UPath ToFileSystemPath(PhysicalFileSystem fileSystem, string directory)
    {
        var path = new UPath(directory);
        return Regex.IsMatch(path.FullName, "^/mnt/[a-zA-Z](/|$)")
            ? path
            : fileSystem.ConvertPathFromInternal(Path.GetFullPath(directory));
    }

    /// <summary>
    /// Creates an enumerable stream for test cases from given zip archive.
    /// </summary>
    /// <param name="file">
    /// File to load archive from.
    /// </param>
    /// <param name="subDirectory">Sub-directory inside the archive to use.</param>
    /// <param name="configure">Callback to call to configure options.</param>
    /// <returns>A stream that can be enumerated.</returns>
    public static Test262Stream FromZipArchive(string file, string subDirectory, Action<Test262StreamOptions>? configure = null)
    {
        return FromFileSystem(ZipArchiveFileSystem.Create(file, subDirectory), configure);
    }

    /// <summary>
    /// Creates an enumerable stream for test cases from given file system abstraction.
    /// </summary>
    /// <param name="fileSystem">
    /// File system instance to use.
    /// </param>
    /// <param name="configure">
    /// Callback to call to configure options.
    /// </param>
    /// <returns>A stream that can be enumerated.</returns>
    public static Test262Stream FromFileSystem(IFileSystem fileSystem, Action<Test262StreamOptions>? configure = null)
    {
        var options = new Test262StreamOptions(fileSystem);
        configure?.Invoke(options);
        return Create(options);
    }

    /// <summary>
    /// Creates an enumerable stream for test cases.
    /// </summary>
    /// <param name="options">Options to use.</param>
    /// <returns>A stream that can be enumerated.</returns>
    private static Test262Stream Create(Test262StreamOptions options)
    {
        Test262StreamOptions.Validate();
        return new Test262Stream(options);
    }

    /// <summary>
    /// Returns specific test file from stream.
    /// </summary>
    /// <param name="fileName">Root-relative file name, for example <c>language/statements/for/cptn-decl-expr-iter.js</c>.</param>
    /// <returns>The parsed test file.</returns>
    public Test262File GetTestFile(string fileName)
    {
        var fileSystem = Options.FileSystem;
        using var stream = fileSystem.OpenFile($"/test/{fileName}", FileMode.Open, FileAccess.Read, FileShare.Read);
        return Test262File.FromStream(stream, fileName, generateInverseStrictTestCase: false).Single();
    }

    public IEnumerable<Test262File> GetTestFiles(string[]? subDirectories = null, Func<Test262File, bool>? testCaseFilter = null)
    {
        var targetFiles = EnumerateTestFiles(subDirectories);

        var fileSystem = Options.FileSystem;
        testCaseFilter ??= Options.TestCaseFilter;

        foreach (var filePath in targetFiles)
        {
            using var stream = fileSystem.OpenFile(filePath.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            foreach (var testCase in Test262File.FromStream(stream, filePath.FullName, Options.GenerateInverseStrictTestCase))
            {
                if (testCaseFilter(testCase))
                {
                    yield return testCase;
                }
            }
        }
    }

    public IEnumerable<Test262File> GetHarnessFiles()
    {
        var fileSystem = Options.FileSystem;
        var targetFiles = EnumerateHarnessFiles();

        foreach (var filePath in targetFiles)
        {
            using var stream = fileSystem.OpenFile(filePath.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            foreach (var testCase in Test262File.FromStream(stream, filePath.FullName, generateInverseStrictTestCase: false))
            {
                yield return testCase;
            }
        }
    }

    private IEnumerable<FileSystemItem> EnumerateTestFiles(string[]? subDirectories = null)
    {
        subDirectories ??= Options.SubDirectories;

        var fileSystem = Options.FileSystem;
        var fileFilter = Options.FileFilter;
        bool SearchPredicate(ref FileSystemItem item) => item.FullName.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
                                                         && !item.FullName.Contains("_FIXTURE", StringComparison.OrdinalIgnoreCase)
                                                         && fileFilter(item);

        IEnumerable<FileSystemItem> result = [];
        foreach (var subDirectory in subDirectories)
        {
            UPath directory = $"/test/{subDirectory}";

            // Zio enumerates a directory missing on disk as if it were empty, which would silently leave its tests out.
            if (!fileSystem.DirectoryExists(directory))
            {
                throw new DirectoryNotFoundException(
                    $"The test262 suite has no directory `{directory.ToRelative()}`. To read only a part of the suite, set SubDirectories to the directories it has.");
            }

            result = result.Concat(fileSystem.EnumerateItems(directory, SearchOption.AllDirectories, SearchPredicate));
        }

        return result;
    }

    public IEnumerable<FileSystemItem> EnumerateHarnessFiles()
    {
        return Options.FileSystem.EnumerateItems(
            "/harness",
            SearchOption.TopDirectoryOnly,
            (ref FileSystemItem item) => item.FullName.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
        );
    }
}
