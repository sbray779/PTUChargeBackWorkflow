using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Parquet;
using ZipCsvFunction;

string[] headers =
[
    "ReportDate", "ApimSubscriptionId", "ProductId", "Luma", "Workspace",
    "DeploymentName", "ModelName", "AccountName", "ResourceID", "SubscriptionId",
    "SkuName", "SkuCapacity", "BackendHost", "PromptTokens", "CachedTokens",
    "NonCachedPromptTokens", "CompletionTokens", "TotalTokens", "Calls",
    "CachedSourceMatched", "FirstSeen", "LastSeen", "BackendId", "Endpoint",
    "Regions", "CallerIpAddresses", "CachedSourceStatus"
];
string[] matched =
[
    "2025-01-02", "apim-id", "product", "org", "workspace", "deployment",
    "model", "account", "resource", "azure-id", "sku", "3", "backend.invalid",
    "100", "40", "60", "50", "150", "2", "true", "2025-01-02T01:00:00Z",
    "2025-01-02T02:00:00Z", "backend", "endpoint", "region", "address", "Matched"
];
string[] unmatched =
[
    "2025-01-02", "other-id", "", "", "", "deployment", "", "", "", "", "", "",
    "backend.invalid", "", "12", "", "", "", "", "false", "", "", "", "", "", "",
    "UnmatchedMetric"
];

var csv = string.Join(",", headers) + "\n" + string.Join(",", matched) + "\n" +
          string.Join(",", unmatched) + "\n";
var converter = new CsvToParquet(NullLogger<CsvToParquet>.Instance);
var parse = typeof(CsvToParquet).GetMethod("ParseCsv", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new InvalidOperationException("CSV parser not found");
var write = typeof(CsvToParquet).GetMethod("WriteParquetAsync", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new InvalidOperationException("Parquet writer not found");
var rows = parse.Invoke(converter, [csv]) ?? throw new InvalidOperationException("CSV parse failed");
using var output = new MemoryStream();
await (Task)(write.Invoke(converter, [rows, output]) ?? throw new InvalidOperationException("Parquet write failed"));
output.Position = 0;
using var reader = await ParquetReader.CreateAsync(output);
var fields = reader.Schema.GetDataFields();
if (!fields.Select(field => field.Name).SequenceEqual(headers))
    throw new InvalidOperationException("Parquet columns do not match the report");

using var group = reader.OpenRowGroupReader(0);
async Task Check(string name, object? first, object? second)
{
    var field = fields.Single(f => f.Name == name);
    var values = (await group.ReadColumnAsync(field)).Data;
    if (values.Length != 2 || !Equals(values.GetValue(0), first) || !Equals(values.GetValue(1), second))
        throw new InvalidOperationException($"Unexpected values in {name}");
}

await Check("ApimSubscriptionId", "apim-id", "other-id");
await Check("PromptTokens", 100L, null);
await Check("CachedTokens", 40L, 12L);
await Check("NonCachedPromptTokens", 60L, null);
await Check("CachedSourceMatched", true, false);
await Check("FirstSeen", new DateTime(2025, 1, 2, 1, 0, 0, DateTimeKind.Utc), null);
await Check("CachedSourceStatus", "Matched", "UnmatchedMetric");
Console.WriteLine("Parquet report smoke test passed.");
