using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Spectre.Console;
using Spectre.Console.Cli;
using Test262Harness;
using Test262Harness.TestSuite.Generator;

var app = new CommandApp();
app.Configure(configurator =>
{
    configurator.AddCommand<GenerateCommand>("generate");
});
return app.Run(args);

[Description("Generates test suite")]
internal sealed class GenerateCommand : AsyncCommand<GenerateCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [Description("GitHub SHA for test262 repository commit")]
        [CommandOption("--test262Sha")]
        public string? SuiteGitSha { get; set; }

        [Description("Directory for test262 repository files")]
        [CommandOption("--test262Directory")]
        public string? SuiteDirectory { get; set; }

        [Description("Path to write files to")]
        [CommandOption("-t|--targetPath")]
        public string? TargetPath { get; set; }

        [CommandOption("--testFramework")]
        public TestFramework? TestFramework { get; set; }

        [CommandOption("-n|--namespace")]
        public string? Namespace { get; set; }

        [CommandOption("--excluded-files-source")]
        public string? ExcludedFilesSource { get; set; }

        [Description("Allows to use custom settings file")]
        [CommandOption("-s|--settings")]
        [DefaultValue("Test262Harness.settings.json")]
        public string SettingsFile { get; set; } = "";

        [Description("Total number of shards to split the suite into (default 1 = no sharding)")]
        [CommandOption("--shard-count")]
        public int? ShardCount { get; set; }

        // Spectre renders descriptions as markup, so a literal "[" has to be written as "[[".
        [Description("Zero-based index of the shard to emit, in range [[0, shard-count)")]
        [CommandOption("--shard-index")]
        public int? ShardIndex { get; set; }
    }

    public override async Task<int> ExecuteAsync([NotNull] CommandContext context, [NotNull] Settings settings, CancellationToken cancellationToken)
    {
        TestSuiteGeneratorOptions? options = null;
        var settingsFilePath = Path.Combine(Environment.CurrentDirectory, settings.SettingsFile);
        string? usedSettingsFilePath = null;

        if (File.Exists(settingsFilePath))
        {
            await using var stream = File.OpenRead(settingsFilePath);
            options = await JsonSerializer.DeserializeAsync(stream, SettingsJsonContext.Default.TestSuiteGeneratorOptions, cancellationToken);
            usedSettingsFilePath = settingsFilePath;

            AnsiConsole.MarkupLineInterpolated(CultureInfo.InvariantCulture, $"Read settings from [yellow]{settingsFilePath}[/]");
        }
        else
        {
            AnsiConsole.MarkupLineInterpolated(CultureInfo.InvariantCulture, $"Settings file [yellow]{settingsFilePath}[/] not found, using command line options");
        }

        options ??= new TestSuiteGeneratorOptions();

        await FinalizeOptions(settings, options);

        var subDirectories = options.SubDirectories;

        Action<Test262StreamOptions> configureOptions = options =>
        {
            options.SubDirectories = subDirectories;

            options.LogInfo = (s, objects) =>
            {
                s = s.Replace("{0}", "[yellow]{0}[/]").Replace("{1}", "[yellow]{1}[/]");
                AnsiConsole.MarkupLineInterpolated(CultureInfo.InvariantCulture, FormattableStringFactory.Create(s, objects));
            };
            options.LogError = (s, objects) =>
            {
                s = $"[red]{s}[/]";
                s = s.Replace("{0}", "[yellow]{0}[/]").Replace("{1}", "[yellow]{1}[/]");
                AnsiConsole.MarkupLineInterpolated(CultureInfo.InvariantCulture, FormattableStringFactory.Create(s, objects));
            };
        };

        Test262Stream test262Stream;
        if (!string.IsNullOrWhiteSpace(options.SuiteGitSha))
        {
            AnsiConsole.MarkupLineInterpolated(CultureInfo.InvariantCulture, $"Downloading from GitHub repository using commit [yellow]{options.SuiteGitSha}[/]");
            test262Stream = await Test262StreamExtensions.FromGitHub(options.SuiteGitSha, configure: configureOptions);
        }
        else if (!string.IsNullOrWhiteSpace(options.SuiteDirectory))
        {
            test262Stream = Test262Stream.FromDirectory(options.SuiteDirectory, configureOptions);
            AnsiConsole.MarkupLineInterpolated(CultureInfo.InvariantCulture, $"Loading from file repository at [yellow]{options.SuiteDirectory}[/]");
        }
        else
        {
            AnsiConsole.MarkupLine("[red]Need to provide either tests262 directory or commit SHA[/]");
            return 1;
        }

        var generator = new TestSuiteGenerator(options, usedSettingsFilePath);
        var (totalCount, ignoreCount) = await generator.Generate(test262Stream);

        //await using var fileStream = File.Create(Path.Combine(options.TargetPath, "Test262Settings.settings.sample.json"));
        //await JsonSerializer.SerializeAsync(fileStream, options, new JsonSerializerOptions { WriteIndented = true });

        AnsiConsole.MarkupLine($"Generated [green]{totalCount}[/] test cases");
        AnsiConsole.MarkupLine($"Total of [yellow]{ignoreCount}[/] test cases were ignored (some might have been grouped into single folder ignore)");

        return 0;
    }

    private static async Task FinalizeOptions(Settings settings, TestSuiteGeneratorOptions options)
    {
        if (!string.IsNullOrWhiteSpace(settings.SuiteGitSha))
        {
            options.SuiteGitSha = settings.SuiteGitSha;
        }

        if (!string.IsNullOrWhiteSpace(settings.SuiteDirectory))
        {
            options.SuiteDirectory = settings.SuiteDirectory;
        }

        if (settings.TestFramework != null)
        {
            options.TestFramework = settings.TestFramework.Value;
        }

        if (!string.IsNullOrWhiteSpace(settings.TargetPath))
        {
            options.TargetPath = settings.TargetPath;
        }

        if (!string.IsNullOrWhiteSpace(settings.Namespace))
        {
            options.Namespace = settings.Namespace;
        }

        if (!string.IsNullOrWhiteSpace(settings.ExcludedFilesSource))
        {
            options.ExcludedFilesSource = settings.ExcludedFilesSource;
        }

        if (settings.ShardCount is not null)
        {
            options.ShardCount = settings.ShardCount.Value;
        }

        if (settings.ShardIndex is not null)
        {
            options.ShardIndex = settings.ShardIndex.Value;
        }

        if (!string.IsNullOrWhiteSpace(options.ExcludedFilesSource))
        {
            var lines = await File.ReadAllLinesAsync(options.ExcludedFilesSource);

            var valid = lines
                .Where(x => !string.IsNullOrWhiteSpace(x) && !x.StartsWith('#'))
                // support esprima format
                .Select(x => x.StartsWith("test/", StringComparison.OrdinalIgnoreCase) ? x.Substring("test/".Length) : x);

            options.ExcludedFiles = options.ExcludedFiles.Concat(valid).ToArray();
        }
    }
}

/// <summary>
/// Reads the settings file with generated code rather than reflection, which a one-shot tool would otherwise
/// pay for in JIT time on every run.
/// </summary>
[JsonSourceGenerationOptions(ReadCommentHandling = JsonCommentHandling.Skip, UseStringEnumConverter = true)]
[JsonSerializable(typeof(TestSuiteGeneratorOptions))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext
{
}
