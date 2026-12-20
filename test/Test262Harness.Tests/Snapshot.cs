using System.Reflection;
using System.Text;
using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;

namespace Test262Harness.Tests;

/// <summary>
/// Compares text with the test's <c>Snapshots/{Class}.{Method}.verified.{extension}</c> file and fails with a line
/// diff when they differ. A failing comparison also writes the text to the <c>*.received.*</c> file beside it:
/// copy that over the verified file to accept the change.
/// </summary>
internal static class Snapshot
{
    private static readonly string SnapshotDirectory = Path.Combine(
        typeof(Snapshot).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == "ProjectDirectory").Value!,
        "Snapshots");

    public static void Verify(string actual, string extension)
    {
        var test = TestContext.CurrentContext.Test;
        var className = test.ClassName!;
        var name = $"{className[(className.LastIndexOf('.') + 1)..]}.{test.MethodName}";
        var verifiedPath = Path.Combine(SnapshotDirectory, $"{name}.verified.{extension}");
        var receivedPath = Path.Combine(SnapshotDirectory, $"{name}.received.{extension}");

        var expected = File.Exists(verifiedPath) ? Normalize(File.ReadAllText(verifiedPath)) : "";
        actual = Normalize(actual);

        if (string.Equals(expected, actual, StringComparison.Ordinal))
        {
            File.Delete(receivedPath);
            return;
        }

        // Encoding.UTF8 writes the BOM that .editorconfig asks of .cs files.
        File.WriteAllText(receivedPath, actual + "\n", Encoding.UTF8);

        // DiffPlex ignores whitespace by default; the verdict above is exact, and so must the diff be.
        var diff = InlineDiffBuilder.Diff(expected, actual, ignoreWhiteSpace: false);
        Assert.Fail($"{Path.GetFileName(verifiedPath)} differs; accept the change by copying {Path.GetFileName(receivedPath)} over it.{Environment.NewLine}{Describe(diff)}");
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');

    /// <summary>Lists the changed lines, each run of them headed by its line number in the received text.</summary>
    private static string Describe(DiffPaneModel diff)
    {
        var builder = new StringBuilder();
        var line = 1;
        var inChange = false;
        foreach (var piece in diff.Lines)
        {
            if (piece.Type == ChangeType.Unchanged)
            {
                line++;
                inChange = false;
                continue;
            }

            if (!inChange)
            {
                builder.Append("@@ line ").Append(line).AppendLine(" @@");
                inChange = true;
            }

            if (piece.Type == ChangeType.Inserted)
            {
                builder.Append("+ ").AppendLine(piece.Text);
                line++;
            }
            else
            {
                builder.Append("- ").AppendLine(piece.Text);
            }
        }

        return builder.ToString();
    }
}
