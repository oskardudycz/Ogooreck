using System.Globalization;
using System.Xml.Linq;

namespace Ogooreck.Mcp;

public static class TrxResults
{
    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    public static IReadOnlyList<TrxResult> Read(string directory) =>
        LoadReports(directory).SelectMany(ResultsOf).ToArray();

    public static string[] RunErrors(string directory) =>
        LoadReports(directory)
            .SelectMany(trx => trx.Descendants(Trx + "RunInfo"))
            .Where(info => (string?)info.Attribute("outcome") == "Error")
            .Select(info => ((string)info.Element(Trx + "Text")!).Trim())
            .ToArray();

    private static IEnumerable<XDocument> LoadReports(string directory) =>
        Directory.EnumerateFiles(directory, "*.trx", SearchOption.TopDirectoryOnly).Select(XDocument.Load);

    private static IEnumerable<TrxResult> ResultsOf(XDocument trx)
    {
        var methods = trx.Descendants(Trx + "TestMethod")
            .Where(IsTestMethod)
            .ToDictionary(method => (string)method.Parent!.Attribute("id")!);

        return trx.Descendants(Trx + "UnitTestResult")
            .Where(result => methods.ContainsKey((string)result.Attribute("testId")!))
            .GroupBy(result => ((string)result.Attribute("testId")!, (string?)result.Attribute("testName")))
            .Select(results => results.MinBy(StartTimeOf)!)
            .Select(result => ParseResult(result, methods[(string)result.Attribute("testId")!]));
    }

    private static bool IsTestMethod(XElement method) =>
        (string)method.Attribute("className")! != (string)method.Parent!.Attribute("id")!;

    private static TrxResult ParseResult(XElement result, XElement method) =>
        new(
            $"{(string)method.Attribute("className")!}.{(string)method.Attribute("name")!}",
            Path.GetFileName(Path.GetDirectoryName((string)method.Attribute("codeBase")!))!,
            (string)result.Attribute("outcome")!,
            (string?)result.Descendants(Trx + "Message").FirstOrDefault(),
            (string?)result.Descendants(Trx + "StackTrace").FirstOrDefault() ?? "",
            StartTimeOf(result),
            TimeSpan.Parse((string)result.Attribute("duration")!, CultureInfo.InvariantCulture));

    private static DateTimeOffset StartTimeOf(XElement result) =>
        DateTimeOffset.Parse((string)result.Attribute("startTime")!, CultureInfo.InvariantCulture);
}

public sealed record TrxResult(string Name, string Framework, string Outcome, string? Message, string StackTrace, DateTimeOffset Start,
    TimeSpan Duration)
{
    public bool Passed => Outcome == "Passed";
    public bool Skipped => Outcome == "NotExecuted";
    public bool Failed => Outcome is not ("Passed" or "NotExecuted");
}
