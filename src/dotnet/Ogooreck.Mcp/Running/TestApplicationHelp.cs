namespace Ogooreck.Mcp;

internal static class TestApplicationHelp
{
    private static readonly string[] TrxReportOptions = ["--report-trx", "--report-xunit-trx"];

    public static string? TrxReportOption(string[] help)
    {
        var offered = help.SkipWhile(line => line != "Extension Options:")
            .TakeWhile(line => line != "Unavailable extension options:")
            .Select(line => line.Split(' ')[0])
            .ToHashSet();
        var missingInSomeProject = help.SkipWhile(line => line != "Unavailable extension options:").ToHashSet();
        return TrxReportOptions.FirstOrDefault(option => offered.Contains(option) && !missingInSomeProject.Contains(option));
    }
}
