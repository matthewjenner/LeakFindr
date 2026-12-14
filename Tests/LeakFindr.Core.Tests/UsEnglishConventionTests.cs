using System.Text.RegularExpressions;

namespace LeakFindr.Core.Tests;

/// <summary>
/// US English throughout: code, comments, docs and scripts. The word list is the one Matt's other repositories share
/// (conventions/us-english-words.txt, kept identical). They check it with a PowerShell script; this repository has
/// none, so this test does the same, and also looks inside compound names such as NormalizePath.
/// </summary>
public sealed partial class UsEnglishConventionTests
{
    private const string ListPath = "conventions/us-english-words.txt";

    // A list that lost entries would still pass, so it has a floor. Raise it when words are added; never lower it.
    private const int MinimumWordCount = 242;

    [Fact]
    public void NothingInTheRepositoryUsesABritishSpelling()
    {
        Dictionary<string, string> words = ReadWords();
        Regex pattern = PatternFor(words);
        var hits = new List<string>();
        foreach (string file in RepositoryFiles.Authored())
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
                foreach (string wrong in Find(lines[i], pattern))
                    hits.Add($"{Path.GetRelativePath(RepositoryPaths.Root, file)}:{i + 1}  {wrong} -> {words[wrong]}");
        }
        hits.Should().BeEmpty();
    }

    [Fact]
    public void TheWordListHasNotLostEntries() =>
        ReadWords().Count.Should().BeGreaterThanOrEqualTo(MinimumWordCount, "the list is append-only");

    // The words come from the list, so that this file does not trip over its own examples.
    [Fact]
    public void EveryListedWordIsFoundAloneAndInsideNames()
    {
        Dictionary<string, string> words = ReadWords();
        Regex pattern = PatternFor(words);
        foreach (string wrong in words.Keys)
        {
            string capitalized = char.ToUpperInvariant(wrong[0]) + wrong[1..];
            foreach (string text in new[] { $"a {wrong}.", capitalized, $"Get{capitalized}Path", $"get_{wrong}_path", wrong.ToUpperInvariant() })
                Find(text, pattern).Should().Contain(wrong, $"it is in '{text}'");
        }
    }

    private static Dictionary<string, string> ReadWords()
    {
        var words = new Dictionary<string, string>();
        foreach (string line in File.ReadLines(RepositoryPaths.Resolve(ListPath)).Select(l => l.Trim()))
        {
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            parts.Should().HaveCount(2, $"'{line}' should be 'wrong right'");
            words.TryAdd(parts[0].ToLowerInvariant(), parts[1]).Should().BeTrue($"'{parts[0]}' should be listed once");
        }
        return words;
    }

    private static Regex PatternFor(Dictionary<string, string> words) =>
        new($@"\b(?:{string.Join('|', words.Keys.Select(Regex.Escape))})\b", RegexOptions.IgnoreCase);

    private static IEnumerable<string> Find(string text, Regex pattern) =>
        pattern.Matches(NameBoundary().Replace(FrameworkName().Replace(text, ""), " ")).Select(m => m.Value.ToLowerInvariant());

    // Names .NET itself spells this way, which code has no choice about. Exact names only, never a word.
    [GeneratedRegex("StringMarshalling")]
    private static partial Regex FrameworkName();

    // getName -> get Name, HTTPName -> HTTP Name, get_name -> get name
    [GeneratedRegex(@"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])|_")]
    private static partial Regex NameBoundary();
}
