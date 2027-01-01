using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LeakFindr.Core.Tests;

/// <summary>
/// All logic lives in Core and Platform; the front ends only collect input and show results. These read the real
/// project files and sources, so a violation fails the tests.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly string[] SharedProjects = ["LeakFindr.Core", "LeakFindr.Platform"];
    private static readonly string[] FrontEnds = ["LeakFindr.App", "LeakFindr.Cli"];

    // What a front end must never do itself, and how that looks in code.
    private static readonly (string What, string Pattern)[] NotInFrontEnds =
    [
        ("network access", @"\bSystem\.Net\b|\bHttp(Client|Request|Listener)\w*|\bSocket\w*|\bTcp\w+"),
        ("file access", @"\b(File|Directory)\s*\.|\b(FileInfo|DirectoryInfo|FileStream|StreamReader|StreamWriter)\b"),
        ("cryptography", @"\bCryptography\b|\bAesGcm\b|\bX509\w*|\bRandomNumberGenerator\b"),
        ("credential storage", @"\bISecretStore\b|\bSecretBytes\b|\bWindowsCredentialStore\b|\bClientCertificateStore\b"),
        ("native calls", @"\b(DllImport|LibraryImport)\b"),
        ("JSON handling", @"\bSystem\.Text\.Json\b|\bJson(Serializer|Document)\b"),
        ("environment variables", @"\bGetEnvironmentVariable"),
    ];

    private static readonly (string What, string Pattern)[] NotInCore =
    [
        .. NotInFrontEnds.Where(r => r.What is "network access" or "file access" or "native calls" or "environment variables"),
        ("processes", @"\bSystem\.Diagnostics\.Process\b|\bProcess\.Start\b"),
    ];

    private static readonly string[] MailProjects = ["LeakFindr.Mail", "LeakFindr.Mail.Cli", "LeakFindr.Mail.App"];
    private static readonly string[] UiPackages = ["Avalonia", "Avalonia.Desktop", "Avalonia.Themes.Fluent", "CommunityToolkit.Mvvm"];

    // The one place that writes: the folder and the old address, so that they need not be typed every time.
    private const string MailSettingsFile = "MailSettingsStore.cs";

    // The mail program reads a folder and shows what it found. It reaches nothing and changes nothing.
    private static readonly (string What, string Pattern)[] NotInMail =
    [
        ("network access", @"\bSystem\.Net\.\w|\bHttp\w+|\bSocket\w*|\bTcp\w+|\bUdp\w+|\bDns\b|\bWebClient\b|\bWebRequest\b|\bSmtp\w+"),
        ("changing files", @"\bFile\s*\.\s*(?!Exists\b)|\bDirectory\s*\.\s*(?!Exists\b|EnumerateFiles\b)|\bStreamWriter\b|\b(File|Directory)Info\b|\bFileMode\.(?!Open\b)|\bFileAccess\.(?!Read\b)"),
        ("processes", @"\bSystem\.Diagnostics\b|\bProcess\b"),
        ("native calls", @"\b(DllImport|LibraryImport)\b"),
    ];

    [Fact]
    public void SharedProjectsUseNoPackages()
    {
        foreach (string project in SharedProjects)
            References(project, "PackageReference").Should().BeEmpty(project + " is meant to have no packages");
    }

    [Fact]
    public void CoreReferencesNothingAndPlatformOnlyCore()
    {
        References("LeakFindr.Core", "ProjectReference").Should().BeEmpty();
        References("LeakFindr.Platform", "ProjectReference").Should().Equal("LeakFindr.Core");
    }

    [Fact]
    public void FrontEndsReferenceOnlyTheSharedProjects()
    {
        foreach (string project in FrontEnds)
            References(project, "ProjectReference").Should().BeSubsetOf(SharedProjects);
    }

    [Fact]
    public void FrontEndPackagesAreTheApprovedOnes()
    {
        foreach (string project in new[] { "LeakFindr.App", "LeakFindr.Mail.App", "LeakFindr.Launcher" })
            References(project, "PackageReference").Should().BeEquivalentTo(UiPackages);
        References("LeakFindr.Cli", "PackageReference").Should().BeEquivalentTo("Spectre.Console.Cli");
    }

    [Fact]
    public void FrontEndsHoldNoLogic() =>
        FrontEnds.SelectMany(p => Violations(p, NotInFrontEnds)).Should().BeEmpty();

    [Fact]
    public void CoreDoesNoInputOrOutput() => Violations("LeakFindr.Core", NotInCore).Should().BeEmpty();

    [Fact]
    public void SharedProjectsKnowNoUiFramework() =>
        SharedProjects.SelectMany(p => Violations(p, [("a UI framework", @"\b(Avalonia|Spectre)\b")])).Should().BeEmpty();

    [Fact]
    public void NothingCallsAPaymentOrTransferEndpoint() =>
        SharedProjects.Concat(FrontEnds)
            .SelectMany(p => Violations(p, [("moving money", @"(?i)/(payments?|transfers?)\b|\b(payment|transfer)_?(initiation|create|intent)")]))
            .Should().BeEmpty();

    /// <summary>Every Plaid endpoint the app may use. Adding one is a decision: some cost money, some use up connections.</summary>
    [Fact]
    public void OnlyTheseProviderEndpointsAreCalled()
    {
        string client = File.ReadAllText(RepositoryPaths.Resolve("Src/LeakFindr.Platform/Plaid/PlaidClient.cs"));
        Regex.Matches(client, "\"(/[a-z_/]+)\"").Select(m => m.Groups[1].Value).Should().BeEquivalentTo(
            "/link/token/create", "/link/token/get", "/item/public_token/exchange", "/item/remove", "/accounts/get", "/transactions/sync");
    }

    [Fact]
    public void NothingListensOnTheNetwork() =>
        SharedProjects.Concat(FrontEnds)
            .SelectMany(p => Violations(p, [("a listener", @"\b(Http|Tcp)Listener\b|\bKestrel\b|\bWebApplication\b|\.Listen\s*\(")]))
            .Should().BeEmpty();

    [Fact]
    public void TheMailProgramAndTheBankAppKnowNothingOfEachOther()
    {
        References("LeakFindr.Mail", "ProjectReference").Should().BeEmpty();
        References("LeakFindr.Mail.Cli", "ProjectReference").Should().Equal("LeakFindr.Mail");
        References("LeakFindr.Mail.App", "ProjectReference").Should().Equal("LeakFindr.Mail");
        foreach (string project in new[] { "LeakFindr.Mail", "LeakFindr.Mail.Cli" })
            References(project, "PackageReference").Should().BeEmpty();
        foreach (string project in SharedProjects.Concat(FrontEnds))
            References(project, "ProjectReference").Should().NotContain(r => r.StartsWith("LeakFindr.Mail", StringComparison.Ordinal));
    }

    [Fact]
    public void TheMailProgramOnlyReadsFilesExceptForItsSettings()
    {
        MailProjects.SelectMany(p => Violations(p, NotInMail))
            .Where(v => !v.Contains(MailSettingsFile) && !v.EndsWith("Sandbox.cs: native calls", StringComparison.Ordinal)).Should().BeEmpty();
        Violations("LeakFindr.Mail", NotInMail).Should().ContainSingle().Which.Should().EndWith(MailSettingsFile + ": changing files");
        // All it asks Windows is whether it is in the sandbox.
        Violations("LeakFindr.Mail.App", NotInFrontEnds).Should().ContainSingle().Which.Should().EndWith("Sandbox.cs: native calls");
    }

    [Fact]
    public void TheLauncherLoadsNeitherProgramAndOnlySetsUpTheSandbox()
    {
        XElement[] programs = [.. XDocument.Load(RepositoryPaths.Resolve("Src/LeakFindr.Launcher/LeakFindr.Launcher.csproj")).Descendants("ProjectReference")];
        programs.Should().HaveCount(2).And.OnlyContain(p =>
            (string?)p.Attribute("ReferenceOutputAssembly") == "false" && (string?)p.Attribute("ExcludeAssets") == "all");
        Violations("LeakFindr.Launcher", NotInFrontEnds).Select(v => Path.GetFileName(v)).Should().BeEquivalentTo(
            "MailSandbox.cs: native calls", "MailSandbox.cs: file access", "MailAccess.cs: file access");
        // A capability, such as the network, would have to be named here.
        string sandbox = File.ReadAllText(RepositoryPaths.Resolve("Src/LeakFindr.Launcher/MailSandbox.cs"));
        sandbox.Should().Contain("new Capabilities { Identity = (nint)sid }").And.NotContain("Count =").And.NotContain("List =");
    }

    [Theory]
    [InlineData("new HttpClient()")]
    [InlineData("Dns.GetHostEntry(name)")]
    [InlineData("Process.Start(link)")]
    [InlineData("File.WriteAllText(path, text)")]
    [InlineData("File.Delete(path)")]
    [InlineData("new FileStream(path, FileMode.Create)")]
    [InlineData("[DllImport(\"x\")]")]
    public void TheMailRulesCatch(string code) => NotInMail.Any(rule => Regex.IsMatch(code, rule.Pattern)).Should().BeTrue();

    [Fact]
    public void FrontEndsCannotSeeInsideTheSharedProjects()
    {
        foreach (string project in SharedProjects)
            References(project, "InternalsVisibleTo").Should().NotContain(["LeakFindr", "leakfindr-cli"]);
    }

    [Theory]
    [InlineData("using System.Net.Http;")]
    [InlineData("var c = new HttpClient();")]
    [InlineData("File.ReadAllText(path)")]
    [InlineData("new StreamWriter(path)")]
    [InlineData("using System.Security.Cryptography;")]
    [InlineData("ISecretStore store")]
    [InlineData("[LibraryImport(\"x\")]")]
    [InlineData("JsonSerializer.Serialize(x)")]
    [InlineData("Environment.GetEnvironmentVariable(\"X\")")]
    public void TheFrontEndRulesCatch(string code) =>
        NotInFrontEnds.Any(rule => Regex.IsMatch(code, rule.Pattern)).Should().BeTrue();

    [Fact]
    public void AvaloniaBuildTelemetryStaysOff()
    {
        XElement target = XDocument.Load(RepositoryPaths.Resolve("Directory.Build.targets")).Descendants("Target").Single();
        target.Attribute("Name")!.Value.Should().Be("AvaloniaStats");
        target.HasElements.Should().BeFalse();
    }

    [Fact]
    public void EveryShippedPackageIsInTheNotices()
    {
        string[] named = [.. Regex.Matches(File.ReadAllText(RepositoryPaths.Resolve("THIRD-PARTY-NOTICES.md")), @"`([\w.]+)`").Select(m => m.Groups[1].Value)];
        string[] shipped = [.. Directory.EnumerateFiles(RepositoryPaths.Resolve("Src"), "packages.lock.json", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "\"([\\w.]+)\": \\{\\s*\"type\": \"(?:Direct|Transitive)\"")).Select(m => m.Groups[1].Value).Distinct()];
        shipped.Should().Contain(["Avalonia", "SkiaSharp", "Spectre.Console.Cli"]);
        shipped.Where(p => !named.Any(n => p == n || p.StartsWith(n + ".", StringComparison.Ordinal))).Should().BeEmpty();
    }

    private static List<string> References(string project, string kind) =>
        XDocument.Load(RepositoryPaths.Resolve($"Src/{project}/{project}.csproj"))
            .Descendants(kind)
            .Select(r => r.Attribute("Include")!.Value)
            .Select(include => kind == "ProjectReference" ? Path.GetFileNameWithoutExtension(include) : include)
            .ToList();

    private static List<string> Violations(string project, (string What, string Pattern)[] rules)
    {
        string folder = RepositoryPaths.Resolve("Src/" + project) + Path.DirectorySeparatorChar;
        string[] files = RepositoryFiles.Source()
            .Where(f => f.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && f.EndsWith(".cs", StringComparison.Ordinal))
            .ToArray();
        files.Should().NotBeEmpty("the rules must have something to read in " + project);
        return (from file in files
                let code = WithoutComments(File.ReadAllText(file))
                from rule in rules
                where Regex.IsMatch(code, rule.Pattern)
                select $"{Path.GetRelativePath(RepositoryPaths.Root, file)}: {rule.What}").ToList();
    }

    private static string WithoutComments(string code) => Regex.Replace(code, @"(?m)^\s*//.*$", "");
}
