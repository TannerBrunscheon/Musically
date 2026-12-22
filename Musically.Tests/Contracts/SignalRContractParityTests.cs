using System.Reflection;
using System.Text.RegularExpressions;
using Musically.API.Contracts;

namespace Musically.Tests.Contracts;

/// <summary>
/// Cross-layer contract guardrail ensuring every server-to-client callback on C# <see cref="IGameClient"/>
/// is registered in TypeScript <c>Musically.Web/src/services/hub/hubContracts.ts</c> (<c>SERVER_EVENT_NAMES</c>).
/// </summary>
public sealed class SignalRContractParityTests
{
    [Fact]
    public void IGameClient_Callbacks_MatchFrontendServerEventNames()
    {
        string repoRoot = LocateRepoRoot();
        string hubContractsPath = Path.Combine(
            repoRoot,
            "Musically.Web",
            "src",
            "services",
            "hub",
            "hubContracts.ts");
        Assert.True(File.Exists(hubContractsPath), $"Missing frontend hubContracts.ts at {hubContractsPath}");

        string content = File.ReadAllText(hubContractsPath);
        Match arrayMatch = Regex.Match(
            content,
            @"export const SERVER_EVENT_NAMES\s*:\s*readonly\s+GameClientEventName\[\]\s*=\s*\[(?<body>.*?)\];",
            RegexOptions.Singleline);
        Assert.True(arrayMatch.Success, "Could not locate SERVER_EVENT_NAMES array in hubContracts.ts");

        string[] tsEvents = Regex.Matches(arrayMatch.Groups["body"].Value, @"'([^']+)'")
            .Select(m => m.Groups[1].Value)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        string[] csEvents = typeof(IGameClient)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(m => m.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        string[] missingInTs = csEvents.Except(tsEvents, StringComparer.Ordinal).ToArray();
        string[] extraInTs = tsEvents.Except(csEvents, StringComparer.Ordinal).ToArray();

        Assert.True(
            missingInTs.Length == 0 && extraInTs.Length == 0,
            $"IGameClient <-> SERVER_EVENT_NAMES drift! Missing in TS: [{string.Join(", ", missingInTs)}]; Extra in TS: [{string.Join(", ", extraInTs)}]");
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Musically.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Musically.sln above test output directory.");
    }
}
