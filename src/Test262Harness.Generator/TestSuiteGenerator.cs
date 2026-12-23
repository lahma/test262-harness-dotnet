using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Fluid;
using Fluid.Values;
using GlobExpressions;

namespace Test262Harness.TestSuite.Generator;

public class TestSuiteGenerator
{
    private const string TestPrefix = "test/";
    private const string DefaultSuffix = "(default)";
    private const string StrictSuffix = "(strict mode)";

    private static readonly SearchValues<char> _globChars = SearchValues.Create("*[{!?");

    private readonly FluidParser _parser = new();
    private readonly TestSuiteGeneratorOptions _options;
    private readonly string? _usedSettingsFilePath;
    private readonly SearchValues<string> _excludedFilesBothModes;
    private readonly SearchValues<string> _excludedFilesDefaultOnly;
    private readonly SearchValues<string> _excludedFilesStrictOnly;
    private readonly SearchValues<string> _excludedFeatures;
    private readonly SearchValues<string> _excludedFlags;
    private readonly GlobPattern[] _excludedFilesGlobPatterns;
    private readonly SearchValues<string> _nonParallelFiles;
    private readonly SearchValues<string> _nonParallelFeatures;
    private readonly SearchValues<string> _nonParallelFlags;
    private readonly GlobPattern[] _nonParallelFilesGlobPatterns;
    private readonly bool _anyNonParallelConfigured;

    public TestSuiteGenerator(TestSuiteGeneratorOptions options, string? usedSettingsFilePath)
    {
        if (options.ShardCount < 1)
        {
            throw new ArgumentException($"ShardCount must be >= 1 but was {options.ShardCount}.", nameof(options));
        }

        if (options.ShardIndex < 0 || options.ShardIndex >= options.ShardCount)
        {
            throw new ArgumentException($"ShardIndex must be in the range [0, {options.ShardCount}) but was {options.ShardIndex}.", nameof(options));
        }

        _options = options;
        _usedSettingsFilePath = usedSettingsFilePath;

        var bothModes = new List<string>();
        var defaultOnly = new List<string>();
        var strictOnly = new List<string>();
        foreach (var raw in _options.ExcludedFiles.Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (raw.EndsWith(DefaultSuffix, StringComparison.Ordinal))
            {
                defaultOnly.Add(raw[..^DefaultSuffix.Length]);
            }
            else if (raw.EndsWith(StrictSuffix, StringComparison.Ordinal))
            {
                strictOnly.Add(raw[..^StrictSuffix.Length]);
            }
            else
            {
                bothModes.Add(raw);
            }
        }

        _excludedFilesBothModes = SearchValues.Create([.. bothModes], StringComparison.OrdinalIgnoreCase);
        _excludedFilesDefaultOnly = SearchValues.Create([.. defaultOnly], StringComparison.OrdinalIgnoreCase);
        _excludedFilesStrictOnly = SearchValues.Create([.. strictOnly], StringComparison.OrdinalIgnoreCase);

        _excludedFeatures = SearchValues.Create([.. _options.ExcludedFeatures.Distinct(StringComparer.OrdinalIgnoreCase)], StringComparison.OrdinalIgnoreCase);
        _excludedFlags = SearchValues.Create([.. _options.ExcludedFlags.Distinct(StringComparer.OrdinalIgnoreCase)], StringComparison.OrdinalIgnoreCase);

        _excludedFilesGlobPatterns = _options.ExcludedFiles
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(x => x.AsSpan().ContainsAny(_globChars))
            .Select(x => new GlobPattern(x))
            .ToArray();

        _nonParallelFiles = SearchValues.Create(
            [.. _options.NonParallelFiles
                .Where(x => !x.AsSpan().ContainsAny(_globChars))
                .Select(x => x.Trim())],
            StringComparison.OrdinalIgnoreCase);

        _nonParallelFeatures = SearchValues.Create([.. _options.NonParallelFeatures.Distinct(StringComparer.OrdinalIgnoreCase)], StringComparison.OrdinalIgnoreCase);
        _nonParallelFlags = SearchValues.Create([.. _options.NonParallelFlags.Distinct(StringComparer.OrdinalIgnoreCase)], StringComparison.OrdinalIgnoreCase);

        _nonParallelFilesGlobPatterns = _options.NonParallelFiles
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(x => x.AsSpan().ContainsAny(_globChars))
            .Select(x => new GlobPattern(x))
            .ToArray();

        _anyNonParallelConfigured = _options.NonParallelFiles.Length > 0
                                    || _options.NonParallelFeatures.Length > 0
                                    || _options.NonParallelFlags.Length > 0;
    }

    public async Task<(int TotalTestCaseCount, int IgnoreCount)> Generate(Test262Stream stream)
    {
        // Fluid's default member access strategy reads the public properties of any type the templates use.
        var templateOptions = new TemplateOptionsBuilder()
            .AddFilter("methodName", (input, _, context) =>
            {
                var testFile = (Test262File) input.ToObjectValue(context);
                var name = testFile.FileName.Replace(Path.GetExtension(testFile.FileName), "");
                var cleaned = ConversionUtilities.ConvertToUpperCamelCase(name);
                return new ValueTask<FluidValue>(StringValue.Create(cleaned));
            })
            .Build();

        var (bootstrapTemplate, bootstrapHash) = await GetTemplate("Test262Test");

        var context = new TemplateContext(templateOptions);
        SetCommonInfo(context, bootstrapHash);

        WriteFile("Tests262Harness.Test262Test.generated.cs", await bootstrapTemplate.RenderAsync(context));

        var totalCount = 0;
        var ignoreCount = 0;
        var (testTemplate, testHash) = await GetTemplate("Tests");
        foreach (var item in stream.Options.SubDirectories)
        {
            string? directoryExcludeReason = null;
            if (_options.ExcludedDirectories.Contains(item))
            {
                directoryExcludeReason = $"Directory {item} was excluded";
            }

            // Each file is reduced to what the template needs as soon as it has been read, so the parsed test
            // cases - program text included - do not stay alive until the whole sub-directory has been read.
            var tests = new List<(string Group, TestCase TestCase)>();
            foreach (var file in stream.GetTestFiles([item]))
            {
                if (_options.ShardCount > 1 && GetShardIndex(file.FileName) != _options.ShardIndex)
                {
                    continue;
                }

                var excludeReason = directoryExcludeReason ?? GetExcludeReason(file);
                var nonParallel = excludeReason is null && IsNonParallelizable(file);
                tests.Add((GetGroupName(file.FileName, item), new TestCase(file, excludeReason, nonParallel)));
            }

            if (tests.Count == 0)
            {
                continue;
            }

            string TestMethodName(string s) => ConversionUtilities.ConvertToUpperCamelCase(s.Replace(item, ""));

            // Ordinal ordering: the generated files must not depend on the culture of the machine generating them.
            var model = new GeneratorModel
            {
                TestClassName = $"{ConversionUtilities.ConvertToUpperCamelCase(item)}Tests",
                Namespace = _options.Namespace,
                TestCaseGroupings = tests
                    .GroupBy(x => x.Group, StringComparer.Ordinal)
                    .Select(x => new TestCaseGroup(
                        TestMethodName(x.Key),
                        x.Select(t => t.TestCase).OrderBy(t => t.FileName, StringComparer.Ordinal).ToList()))
                    .OrderBy(x => x.Name, StringComparer.Ordinal)
                    .ToList()
            };

            context = new TemplateContext(model, templateOptions);
            SetCommonInfo(context, testHash);

            WriteFile($"Tests262Harness.Tests.{item}.generated.cs", await testTemplate.RenderAsync(context));

            totalCount += model.TestCaseGroupings.Sum(x => Math.Max(1, x.TestCases.Count));
            ignoreCount += model.TestCaseGroupings.Sum(x => x.IgnoreCount);
        }

        return (totalCount, ignoreCount);
    }

    private void SetCommonInfo(TemplateContext context, string templateHash)
    {
        context.SetValue("Namespace", _options.Namespace);
        context.SetValue("Parallel", _options.Parallel);
        context.SetValue("CommandLine", Environment.CommandLine);
        context.SetValue("Version", typeof(TestSuiteGenerator).Assembly.GetName().Version?.ToString() ?? "");
        context.SetValue("SettingsFile", _usedSettingsFilePath ?? "<none>");
        context.SetValue("SuiteGitSha", _options.SuiteGitSha);
        context.SetValue("SuiteDirectory", GetSuiteDirectory());
        context.SetValue("TemplateSha", templateHash);
    }

    /// <summary>
    /// The suite directory as the generated code names it. The generated tests open it from a working directory of
    /// their own, so a relative path becomes a full one, unless they load the suite from GitHub and never open it.
    /// </summary>
    private string GetSuiteDirectory()
    {
        var directory = _options.SuiteDirectory;
        var isOpenedByTests = string.IsNullOrWhiteSpace(_options.SuiteGitSha) && !string.IsNullOrWhiteSpace(directory);
        return isOpenedByTests && !Path.IsPathRooted(directory) ? Path.GetFullPath(directory) : directory;
    }

    /// <summary>
    /// The directory a test file belongs to below the sub-directory, which becomes one generated test method.
    /// </summary>
    private static string GetGroupName(string fileName, string subDirectory)
    {
        var final = fileName.AsSpan();
        if (final.StartsWith("test/"))
        {
            final = final.Slice("test/".Length);
        }

        if (final.StartsWith(subDirectory))
        {
            final = final.Slice(subDirectory.Length);
        }

        final = final.TrimStart('/');

        // remove file name
        var slashIndex = final.LastIndexOf('/');
        if (slashIndex != -1)
        {
            final = final.Slice(0, slashIndex);
        }
        else
        {
            // just remove the extension
            final = final.Slice(0, final.LastIndexOf('.'));
        }

        return final.ToString();
    }

    private int GetShardIndex(string fileName)
    {
        return (int) (StableHash(fileName) % (uint) _options.ShardCount);
    }

    /// <summary>
    /// A small, deterministic hash (FNV-1a, 32-bit) used to assign a test file to a shard.
    /// Unlike <see cref="string.GetHashCode()"/> — which is randomized per process on modern .NET —
    /// this produces identical results across runs, machines and operating systems, so a given file
    /// always lands in the same shard regardless of where generation happens.
    /// </summary>
    private static uint StableHash(string value)
    {
        const uint offsetBasis = 2166136261;
        const uint prime = 16777619;

        var hash = offsetBasis;
        foreach (var c in value)
        {
            hash = (hash ^ (byte) c) * prime;
            hash = (hash ^ (byte) (c >> 8)) * prime;
        }

        return hash;
    }

    private static string StripTestPrefix(string fileName)
    {
        return fileName.StartsWith(TestPrefix, StringComparison.OrdinalIgnoreCase)
            ? fileName[TestPrefix.Length..]
            : fileName;
    }

    private string? GetExcludeReason(Test262File file)
    {
        var fileName = StripTestPrefix(file.FileName);

        if (_excludedFilesBothModes.Contains(fileName)
            || (file.Strict
                ? _excludedFilesStrictOnly.Contains(fileName)
                : _excludedFilesDefaultOnly.Contains(fileName)))
        {
            return $"File {fileName.ToLowerInvariant()} excluded ({(file.Strict ? "strict mode" : "default")})";
        }

        foreach (var feature in file.Features)
        {
            if (_excludedFeatures.Contains(feature))
            {
                return $"Feature {feature} excluded";
            }
        }

        foreach (var flag in file.Flags)
        {
            if (_excludedFlags.Contains(flag))
            {
                return $"Flag {flag} excluded";
            }
        }

        foreach (var pattern in _excludedFilesGlobPatterns)
        {
            if (pattern.IsMatch(fileName))
            {
                return $"File {fileName.ToLowerInvariant()} excluded (glob pattern)";
            }
        }

        return null;
    }

    private bool IsNonParallelizable(Test262File file)
    {
        if (!_anyNonParallelConfigured)
        {
            return false;
        }

        var fileName = StripTestPrefix(file.FileName);

        if (_nonParallelFiles.Contains(fileName))
        {
            return true;
        }

        foreach (var feature in file.Features)
        {
            if (_nonParallelFeatures.Contains(feature))
            {
                return true;
            }
        }

        foreach (var flag in file.Flags)
        {
            if (_nonParallelFlags.Contains(flag))
            {
                return true;
            }
        }

        foreach (var pattern in _nonParallelFilesGlobPatterns)
        {
            if (pattern.IsMatch(fileName))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<(IFluidTemplate Template, string Hash)> GetTemplate(string name)
    {
        var type = typeof(TestSuiteGenerator);
        var resourceName = $"{type.Namespace}.Templates.{_options.TestFramework}.{name}.liquid";
        var manifestResourceStream = type.Assembly.GetManifestResourceStream(resourceName);
        if (manifestResourceStream is null)
        {
            throw new ArgumentException($"Could not find template {resourceName}");
        }

        string template;
        using (var stream = new StreamReader(manifestResourceStream))
        {
            template = await stream.ReadToEndAsync();
        }

        // A plain digest: an HMAC without a key of our own keys itself randomly, so the "template SHA" in every
        // generated header would differ on each run of the same template.
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(template)));

        return (_parser.Parse(template), hash);
    }

    private void WriteFile(string fileName, string contents)
    {
        if (!Directory.Exists(_options.TargetPath))
        {
            Directory.CreateDirectory(_options.TargetPath);
        }

        File.WriteAllText(Path.Combine(_options.TargetPath, fileName), contents);
    }

    /// <summary>
    /// A file glob with a cheap literal pre-check in front of it.
    /// </summary>
    /// <remarks>
    /// Every pattern is tried against every test file that is not otherwise excluded, and a Glob match
    /// splits the path into a fresh array of segment strings each time. A pattern with a directory part is
    /// anchored at the start of the path, and one without is matched against the file name, so a path or
    /// file name that does not start with the pattern's literal prefix cannot match, and is rejected without
    /// going through Glob at all.
    /// </remarks>
    private sealed class GlobPattern
    {
        private readonly Glob _glob;
        private readonly string _prefix;
        private readonly bool _fileNameOnly;

        public GlobPattern(string pattern)
        {
            _glob = new Glob(pattern, GlobOptions.Compiled | GlobOptions.CaseInsensitive);
            _fileNameOnly = !pattern.Contains('/');

            // Glob also treats a backslash as a separator; such a pattern simply goes without the pre-check.
            var literalEnd = pattern.AsSpan().IndexOfAny(_globChars);
            _prefix = pattern.Contains('\\') ? "" : literalEnd < 0 ? pattern : pattern[..literalEnd];
        }

        public bool IsMatch(string fileName)
        {
            var subject = _fileNameOnly ? fileName.AsSpan(fileName.LastIndexOf('/') + 1) : fileName.AsSpan();
            return subject.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase) && _glob.IsMatch(fileName);
        }
    }
}
