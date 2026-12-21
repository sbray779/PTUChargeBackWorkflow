using System.Text.Json;
using System.Text.RegularExpressions;
using Kusto.Language;
using Kusto.Language.Symbols;

var workflow = args.Length > 0 ? args[0] : Path.Combine("CreateChargeBackReport", "workflow.json");
var actions = JsonDocument.Parse(File.ReadAllText(workflow)).RootElement
    .GetProperty("definition").GetProperty("actions");
var queries = new Dictionary<string, string>
{
    ["chunk"] = actions.GetProperty("Process_Time_Chunks").GetProperty("actions")
        .GetProperty("Submit_Chunk_Query").GetProperty("inputs").GetProperty("body").GetProperty("query").GetString()!,
    ["daily"] = actions.GetProperty("Submit_Daily_Query").GetProperty("inputs")
        .GetProperty("body").GetProperty("query").GetString()!,
    ["ingestion"] = actions.GetProperty("Poll_For_Ingestion").GetProperty("actions")
        .GetProperty("Check_Ingestion_Count").GetProperty("inputs").GetProperty("body").GetProperty("query").GetString()!,
    ["cached"] = actions.GetProperty("Process_Cached_Tokens").GetProperty("actions")
        .GetProperty("If_Cached_Source_Configured").GetProperty("actions")
        .GetProperty("Submit_Cached_Query").GetProperty("inputs").GetProperty("body").GetProperty("query").GetString()!
};

// These schemas are approximations, not a substitute for querying the deployed workspace.
var database = new DatabaseSymbol("test",
    new TableSymbol("ApiManagementGatewayLogs", "(TimeGenerated:datetime,ResponseCode:int,CorrelationId:string,BackendUrl:string,ApimSubscriptionId:string,ProductId:string,BackendId:string,Region:string,CallerIpAddress:string,ResponseHeaders:dynamic)"),
    new TableSymbol("ApiManagementGatewayLlmLog", "(TimeGenerated:datetime,SequenceNumber:int,TotalTokens:int,CompletionTokens:int,PromptTokens:int,CorrelationId:string)"),
    new TableSymbol("CognitiveServicesInventory_CL", "(TimeGenerated:datetime,AccountEndpoint:string,DeploymentName:string,ModelName:string,SkuName:string,SkuCapacity:real,AccountName:string,SubscriptionId:string,AccountId:string)"),
    new TableSymbol("AppMetrics", "(TimeGenerated:datetime,_ResourceId:string,Name:string,Properties:dynamic,Sum:real,ItemCount:int)"),
    new TableSymbol("ChargeBackChunks_CL", "(TimeGenerated:datetime,ReportDate:string,WorkflowRunId:string,ChunkId:real,ApimSubscriptionId:string,BackendHost:string,ProductId:string,Luma:string,Workspace:string,DeploymentName:string,ModelName:string,AccountName:string,SubscriptionId:string,ResourceID:string,SkuName:string,SkuCapacity:real,BackendId:string,Endpoint:string,PromptTokens:real,CachedTokens:real,CompletionTokens:real,TotalTokens:real,Calls:real,FirstSeen:datetime,LastSeen:datetime,Regions:string,CallerIpAddresses:string)"),
    new TableSymbol("CachedTokenChunks_CL", "(TimeGenerated:datetime,ReportDate:string,WorkflowRunId:string,BatchId:real,SubscriptionId:string,Deployment:string,Backend:string,CachedTokens:real)")
);
var globals = GlobalState.Default.WithDatabase(database);
var failed = false;
foreach (var (name, original) in queries)
{
    var query = Regex.Replace(original, @"@\{[^}]*\}", m => m.Value.StartsWith("@{if(") ? "true" : "0");
    var diagnostics = KustoCode.ParseAndAnalyze(query, globals).GetDiagnostics();
    Console.WriteLine($"{name}: {diagnostics.Count} diagnostics with simulated table schemas");
    foreach (var diagnostic in diagnostics)
        Console.WriteLine($"  {diagnostic}");
    failed |= diagnostics.Count != 0;
}
return failed ? 1 : 0;
