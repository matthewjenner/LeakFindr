using System.Text.Json;

namespace LeakFindr.Core.Tests;

/// <summary>What keeps secrets and bank data out of this public repository, and away from Claude, stays in place.</summary>
public sealed class SecurityScaffoldingTests
{
    private static string Text(string path) => File.ReadAllText(RepositoryPaths.Resolve(path));

    [Theory]
    [InlineData("useDefault = true")]
    [InlineData("id = \"teller-access-token\"")]
    [InlineData("id = \"plaid-access-token\"")]
    [InlineData("id = \"card-number\"")]
    [InlineData("id = \"non-placeholder-url\"")]
    [InlineData("id = \"user-folder-path\"")]
    [InlineData("id = \"lan-address\"")]
    [InlineData("id = \"email-address\"")]
    public void GitleaksKeepsEveryRule(string rule) => Text(".gitleaks.toml").Should().Contain(rule);

    [Fact]
    public void ThePreCommitHookScansAndStopsWithoutGitleaks() =>
        Text(".githooks/pre-commit").Should().Contain("gitleaks git --staged")
            .And.Contain("--config .gitleaks.toml")
            .And.NotContain("exit 0");

    [Fact]
    public void CiScansTheHistoryTestsTheGuardAndChecksPackages() =>
        Text(".github/workflows/ci.yml").Should().Contain("fetch-depth: 0")
            .And.Contain("gitleaks git . --config .gitleaks.toml")
            .And.Contain("node --test .claude/hooks/guard.test.mjs")
            .And.Contain("./scripts/check-vulnerable.sh");

    [Theory]
    [InlineData("csv")]
    [InlineData("msg")]
    [InlineData("pst")]
    [InlineData("ost")]
    public void BankDataAndMailAreKeptFromGitAndFromClaude(string extension)
    {
        File.ReadAllLines(RepositoryPaths.Resolve(".gitignore")).Should().Contain("*." + extension);
        Text(".claude/settings.json").Should().Contain($"\"Read(**/*.{extension})\"");
    }

    [Fact]
    public void ClaudeIsGuardedOnEveryToolCall()
    {
        using JsonDocument settings = JsonDocument.Parse(Text(".claude/settings.json"));
        JsonElement hook = settings.RootElement.GetProperty("hooks").GetProperty("PreToolUse")[0];
        hook.GetProperty("matcher").GetString().Should().Be("*");
        hook.GetProperty("hooks")[0].GetProperty("command").GetString().Should().Contain("guard.mjs").And.EndWith("|| exit 2");
        settings.RootElement.GetProperty("permissions").GetProperty("deny").GetArrayLength().Should().BeGreaterThanOrEqualTo(30);
    }
}
