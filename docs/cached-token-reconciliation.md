# Cached-token reconciliation

Run these checks in a workspace with access to both sources, replacing the
placeholder values locally. Use the same report window and restrict the
workspace and Application Insights resource to the intended APIM instance.
Do not commit populated IDs or export request contents.

The selected Option B emits **only** `Prompt Cached Tokens`. Comparing prompt
tokens and calls across sources requires a separately instrumented reference
source that emits `Prompt Tokens` with the same dimensions. Never enable
overlapping cached metric emitters in the same report source.

```kusto
let start = datetime('<UTC_START>');
let end = datetime('<UTC_END>');
let app = '<APPLICATION_INSIGHTS_RESOURCE_ID>';
let llm = ApiManagementGatewayLlmLog
    | where TimeGenerated >= start and TimeGenerated < end
    | where SequenceNumber == 0
    | summarize PromptTokens = sum(PromptTokens) by CorrelationId;
let gateway = ApiManagementGatewayLogs
    | where TimeGenerated >= start and TimeGenerated < end
    | where ResponseCode !in (401, 403, 404)
    | join kind=inner llm on CorrelationId
    | extend Subscription = tostring(ApimSubscriptionId),
             Deployment = extract('/openai/deployments/([^/]+)/', 1, BackendUrl),
             Backend = tolower(tostring(parse_url(BackendUrl).Host))
    | summarize GatewayCalls = count(), GatewayPromptTokens = sum(PromptTokens)
        by Subscription, Deployment, Backend;
let metrics = AppMetrics
    | where TimeGenerated >= start and TimeGenerated < end
    | where _ResourceId =~ app and Name == 'Prompt Tokens'
    | extend Subscription = tostring(Properties['Subscription ID']),
             Deployment = tostring(Properties['Deployment']),
             Backend = tolower(tostring(parse_url(iff(
                 tostring(Properties['Backend']) startswith 'http',
                 tostring(Properties['Backend']),
                 strcat('https://', tostring(Properties['Backend'])))).Host))
    | summarize MetricCalls = sum(ItemCount), MetricPromptTokens = sum(Sum)
        by Subscription, Deployment, Backend;
gateway
| join kind=fullouter metrics on Subscription, Deployment, Backend
| project Subscription = coalesce(Subscription, Subscription1),
          Deployment = coalesce(Deployment, Deployment1),
          Backend = coalesce(Backend, Backend1),
          GatewayCalls, MetricCalls, GatewayPromptTokens, MetricPromptTokens
```

Separately compare cached metrics with staging and the report, including
unmatched and ambiguous rows:

```kusto
AppMetrics
| where TimeGenerated >= datetime('<UTC_START>')
    and TimeGenerated < datetime('<UTC_END>')
| where _ResourceId =~ '<APPLICATION_INSIGHTS_RESOURCE_ID>'
| where Name == 'Prompt Cached Tokens'
| summarize CachedTokens = sum(Sum), MetricCalls = sum(ItemCount)
    by Subscription = tostring(Properties['Subscription ID']),
       Deployment = tostring(Properties['Deployment']),
       Backend = tostring(Properties['Backend'])
```

Inspect `CachedTokenChunks_CL` in the chargeback workspace for the specific
`WorkflowRunId`; compare its totals to the CSV, including `UnmatchedMetric`
and `AmbiguousMetric` rows. Do not sum ambiguous gateway rows as allocations.
Expected drift includes the gateway response-code filter, failed requests,
retries, late ingestion, different timestamps, sampling or throttling, and
streaming requests without a final usage chunk. The Option B sample currently
omits all SSE traffic. Multiple APIM instances sharing dimensions can also
produce ambiguous attribution. A matching aggregate does not validate
individual requests.
