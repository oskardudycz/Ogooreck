using System.Reflection;

namespace Ogooreck.Mcp.Tests.Fixtures;

internal static class Sources
{
    public const string Fixture = "Ogooreck.Mcp.Fixture";
    public const string TestingPlatformProject = "Ogooreck.Mcp.TestingPlatformFixture";
    public const string TestingPlatformSolution = "Ogooreck.Mcp.Tests/Fixtures/Ogooreck.Mcp.TestingPlatformFixture.slnx";
    public const string FailingTest = "Ogooreck.Mcp.Fixture.ProductTests.RegisteringAProduct_RespondsWithOk";
    public const string HangingTest = "Ogooreck.Mcp.Fixture.ProductTests.WaitingForAResponseThatNeverComes_Hangs";
    public const string FailingWhen = "src/dotnet/Ogooreck.Mcp.Fixture/ProductTests.cs:28";
    public const string XunitProject = "Ogooreck.Mcp.XunitFixture";
    public const string XunitFailingTest = "Ogooreck.Mcp.XunitFixture.ProductTests.RegisteringAProduct_RespondsWithOk";
    public const string XunitFailingWhen = "src/dotnet/Ogooreck.Mcp.XunitFixture/ProductTests.cs:27";
    public const string XunitTrxReportProject = "Ogooreck.Mcp.XunitTrxReportFixture";
    public const string TrxOptionsSolution = "Ogooreck.Mcp.Tests/Fixtures/Ogooreck.Mcp.TrxOptionsFixtures.slnx";
    public const string SameAssemblyNameSolution = "Ogooreck.Mcp.Tests/Fixtures/Ogooreck.Mcp.SameAssemblyNameFixtures.slnx";
    public const string TimestampedTrxSolution = "Ogooreck.Mcp.Tests/Fixtures/Ogooreck.Mcp.TimestampedTrxFixtures.slnx";

    public static readonly string Configuration =
        typeof(Sources).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;

    public static readonly string Server = Path.Combine(AppContext.BaseDirectory, "Ogooreck.Mcp.dll");

    public static readonly string SourceDirectory = SolutionDirectory();

    private static string SolutionDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "Ogooreck.slnx")))
            directory = directory.Parent!;
        return directory.FullName;
    }
}
