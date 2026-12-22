# Cached-token merge: validation spike

Status: **Option B selected; streaming support and live validation remain open.**
The reference repository was inspected at commit
[`9d4d698`](https://github.com/sbray779/APIM-APP-INSIGHTS-TOKEN-METRICS/tree/9d4d698b61c5ba3db1bbdb3dfb453bf520e3ca28):
its [README](https://github.com/sbray779/APIM-APP-INSIGHTS-TOKEN-METRICS/blob/9d4d698b61c5ba3db1bbdb3dfb453bf520e3ca28/README.md),
[APIM policy](https://github.com/sbray779/APIM-APP-INSIGHTS-TOKEN-METRICS/blob/9d4d698b61c5ba3db1bbdb3dfb453bf520e3ca28/modules/apim/main.tf),
and [report workflow](https://github.com/sbray779/APIM-APP-INSIGHTS-TOKEN-METRICS/blob/9d4d698b61c5ba3db1bbdb3dfb453bf520e3ca28/modules/logicapp/workflows/CreateTokenUsageReport/workflow.json).

## Findings and evidence

| Question | Finding |
| --- | --- |
| LLM log schema | The published [`ApiManagementGatewayLlmLog` schema](https://learn.microsoft.com/en-us/azure/azure-monitor/reference/tables/apimanagementgatewayllmlog) has `PromptTokens`, `CompletionTokens`, and `TotalTokens`, but no dedicated cached-token column. `ResponseMessages` is dynamic and described only as response messages; the schema does not promise a full response or its `usage` object. |
| Cached data in messages | **Unverified in this environment.** Microsoft's [LLM logging documentation](https://learn.microsoft.com/en-us/azure/api-management/api-management-howto-llm-logs) describes optional prompt/completion messages, splitting and size limits, not a guarantee that `usage.prompt_tokens_details.cached_tokens` is retained. The configured source workspace could not be resolved in the current Azure context. A negative sample cannot establish that the property never occurs, and a text match alone could be ordinary message content. Do not conclude that Application Insights is the only possible source without examining representative data and other configured telemetry. |
| Metric name | The reference report queries **`Prompt Cached Tokens`**, alongside `Prompt Tokens`, `Completion Tokens`, and `Total Tokens`; it uses `sum(valueSum)` for token quantities. The reference README says the LLM policy emits nine metric names, but its workflow identifies only these four names. The full set and the cached name's actual presence remain to be confirmed in the target resource. Microsoft's [LLM metric policy](https://learn.microsoft.com/en-us/azure/api-management/llm-emit-token-metric-policy) describes cached-token metrics as preview and provider/model dependent. |
| Field mapping | In workspace-based logs the corresponding [AppMetrics schema](https://learn.microsoft.com/en-us/azure/azure-monitor/reference/tables/appmetrics) uses `Name`, `Sum`, `ItemCount`, `Properties`, and `TimeGenerated`, rather than the Application Insights API's `name`, `valueSum`, `valueCount`, `customDimensions`, and `timestamp`. Use `sum(Sum)` for cached token values; counting metric records is not a token total. Confirm the dimensions' actual location and aggregation in the target workspace. |
| Join keys | The reference policy uses the built-in `Subscription ID` dimension, `context.Request.MatchedParameters["deployment-id"]`, and an explicit `backendHost` variable. The reference workflow reads those exact dimension names. The gateway schema does not document the precise `ApimSubscriptionId` representation, and no target metric data was accessible, so equality of subscription IDs and hosts is **not yet confirmed**. APIM subscription IDs are not Azure subscription IDs. |

The pre-existing local, uncommitted workflow also extracts `CachedTokens` from
the `X-Cached-Tokens` response header. That is a separate, configuration-dependent
source; this work does not establish that the header is present or accurate.
The daily report uses the App Insights metric, not that header. The workflow
and column-aware Parquet schema must be deployed together.

The new metric query uses `Prefer: wait=180` instead of the requested `wait=0`:
Microsoft documents [`wait` as a server query timeout](https://learn.microsoft.com/en-us/azure/azure-monitor/logs/api/prefer-options),
with a timeout returning a 504, not as a switch for asynchronous execution.
The prior chunk and daily query behavior is unchanged.

## Cardinality and policy options

Azure Monitor documents a **50,000 active custom-metric time-series** limit
per Azure subscription and region over 12 hours, shared across applicable
resources. A series is distinguished by metric and dimension values; measure
observed combinations rather than assuming a full Cartesian product. See
[custom metric quotas](https://learn.microsoft.com/en-us/azure/azure-monitor/metrics/metrics-custom-overview#quotas-and-limits).
The [APIM LLM policy documentation](https://learn.microsoft.com/en-us/azure/api-management/llm-emit-token-metric-policy#limits-for-custom-metrics)
and [emit-metric documentation](https://learn.microsoft.com/en-us/azure/api-management/emit-metric-policy#limits-for-custom-metrics)
also state limits of **100 unique values per dimension** and **1,000 active
series per metric namespace**, with new values or series silently discarded.
Validate the applicable service limits and observed loss for the target gateway
before relying on either policy for chargeback.

For illustration only, if all nine metrics emit for the same 556 distinct
subscription/deployment/backend tuples, that is approximately 5,004 series;
if there are 556 subscriptions and 10 deployments with every combination
active, it is approximately 50,040. A one-metric policy would use about one
ninth as many series **only when the same tuples occur and all nine metrics
are emitted**. Multiple backends, default dimensions, APIM instances and
other metrics can add series. This does not bypass the documented APIM limits.

### Option A: retain `llm-emit-token-metric`

Keep the reference policy's metrics and optionally add an `AppMetrics`
workspace transformation such as `source | where Name in ('Prompt Cached Tokens')`.
This filters Log Analytics ingestion, **not the upstream emitted metrics or
metrics-store series**. `AppMetrics` supports workspace transformations.
Only one workspace transformation DCR can be associated with a workspace;
existing transformations must be preserved and coordinated. An unscoped
name-only filter affects matching table traffic from **all** Application
Insights resources on that workspace and can remove unrelated custom metrics.
Resource-scoped filtering must first be verified against fields available
at transformation time.

For Analytics or Basic logs, filtering more than 50% of incoming bytes can
incur a processing charge on the excess; Microsoft documents an exception
for Analytics tables when Microsoft Sentinel is enabled. This means lower
ingestion is not automatically lower total cost. See
[workspace transformations and pricing](https://learn.microsoft.com/en-us/azure/azure-monitor/data-collection/data-collection-transformations#cost-for-transformations).
The reference policy supports LLM usage capture, including supported streaming
cases, but missing final usage or interrupted streams can lose counts; some
models require `include_usage=true`.

The optional `enableCachedTokenDcr` parameter creates an **unlinked**
workspace transformation DCR. It is off by default and does not change the
workspace association or filter anything by itself. If enabled, set
`cachedTokenDcrLocation` to the metrics workspace's region and inspect the
`cachedTokenTransformDcrId` deployment output. The generated default DCR name
is different on each deployment, so turn the option off after creating the
candidate; do not override the name with an existing DCR name.

Before any association, inventory all AppMetrics producers and agree to the
data loss and cost implications above. Check the workspace's existing default
DCR and the AppMetrics table's transformation support using the Azure portal.
If another workspace DCR exists, do **not** link the candidate: incorporate a
reviewed AppMetrics flow into the existing DCR while preserving every other
flow and destination. If none exists, follow Microsoft's
[workspace transformation procedure](https://learn.microsoft.com/en-us/azure/azure-monitor/logs/tutorial-workspace-transformations-api)
to prepare the table and explicitly link the candidate. Verify the table's
incoming rows and existing transformations after the change. Coordinate
workspace changes with other owners; no concurrency-safe automatic link is
performed by this repository.

### Option B: single `emit-metric`

One custom metric could reduce metric-name cardinality if it emits the cached
value once per request with the same three dimensions. The generic
[`emit-metric` policy](https://learn.microsoft.com/en-us/azure/api-management/emit-metric-policy)
supports expressions and outbound use, but its documentation does **not**
establish that a policy can inspect the final SSE usage chunk while preserving
streaming. Normal JSON response inspection and missing usage also need tests;
[body access](https://learn.microsoft.com/en-us/azure/api-management/set-body-policy)
requires care to preserve the response. APIM recommends
[`buffer-response="false"`](https://learn.microsoft.com/en-us/azure/api-management/forward-request-policy)
for immediate SSE delivery. Do not claim streaming support or deploy this
option until non-streaming and streaming tests verify counts, once-only
emission, unchanged client payload, and time to first token.

Option B was selected for implementation. It is not yet an established
replacement for the LLM policy on streaming routes: the example currently
emits for JSON responses only and explicitly skips SSE.
An optional hybrid sample uses the built-in LLM policy for streaming requests,
but it emits additional metrics and requires a verified serving backend before
the inbound policy runs. It is not the selected single-metric default and
remains unvalidated against the target gateway.

### Turning off metrics-store dimensions

[Application Insights metrics documentation](https://learn.microsoft.com/en-us/azure/azure-monitor/app/metrics-overview#custom-metrics-dimensions-and-preaggregation)
states that log-based custom metrics retain dimensions while the preaggregated
metrics-store copy is nondimensional by default. This suggests substantially
fewer metrics-store series if only that copy is affected. However, the
[APIM integration instructions](https://learn.microsoft.com/en-us/azure/api-management/api-management-howto-app-insights#emit-custom-metrics)
and both APIM policy references explicitly require enabling custom metrics
**with dimensions**. Those sources do not establish that disabling this
setting leaves APIM-emitted dimensioned `AppMetrics` complete or avoids APIM's
own limits. Treat this as an experiment, not a supported bypass: compare
emission, log dimensions, and throttled-series counters before and after in
an isolated nonproduction resource.

## Correctness gates before implementation

1. **Actual selected backend:** the reference policy sets a fixed named-value
   host beside a fixed backend. It does not demonstrate discovery of the
   selected member of an APIM backend pool, failover or retry. Verify that
   `Backend` corresponds to the backend that actually served each request and
   to `parse_url(BackendUrl).Host`, including private DNS, case, ports and
   retries. A pool name or configured host is insufficient evidence.
2. **Identity and isolation:** compare `Subscription ID` with
   `ApimSubscriptionId` for known requests; verify casing and empty values.
   Scope both sources to the intended APIM and Application Insights resources.
   Multiple gateways can reuse subscription/deployment names; the three
   proposed dimensions alone may not identify a unique gateway.
3. **Avoid multiplying cached tokens:** cached metrics grouped only by
   APIM subscription, deployment and backend cannot distinguish multiple
   gateway rows with the same key but different product or other dimensions.
   A plain left join would copy the same cached total to each row. Prove the
   relationship is one-to-one or obtain a suitable attribution key; do not
   silently allocate or duplicate cached usage.
4. **Missing and unmatched are not zero:** distinguish an unavailable
   metrics query, absent matching metric, and a genuine zero; report metrics
   without a corresponding gateway/LLM row separately. Reconcile overcounts,
   sampling, throttling, late ingestion, failed requests, retries, incomplete
   streams, and source timestamp differences. Microsoft cautions that
   [Application Insights telemetry can be sampled or throttled](https://learn.microsoft.com/en-us/azure/azure-monitor/metrics/metrics-custom-overview#using-application-insights-for-auditing).
5. **Keep the requested time-window decision separate:** committed `main`
   currently uses `startofday(now() - 1d)` in its chunk query; the existing
   uncommitted workflow uses `startofday(now())`. The reference metric query
   instead uses `startofday(now()) - 3h`, despite its app-setting description.
   Confirm the intended window before changing either existing behavior.
6. **Schema and access:** verify the source workspace and Application
   Insights resource, permissions, cross-workspace query behavior, DCR
   ownership, and CSV/Parquet null and boolean representation. Preserve
   existing report columns unless removal is explicitly approved.

## Safe live-data checks

Run these in the intended Log Analytics workspace with appropriate permissions.
They return aggregate counts only, not request/response contents. A zero or
empty sample is inconclusive; message logging can be disabled or truncated.
Use approved access and retention practices for prompt and completion data.

```kusto
// Inspect a bounded sample without returning response messages.
ApiManagementGatewayLlmLog
| where TimeGenerated >= ago(24h)
| take 10000
| extend response = parse_json(tostring(ResponseMessages))
| summarize SampledRows = count(),
    RowsWithResponse = countif(isnotempty(tostring(ResponseMessages))),
    RowsMentioningCachedTokens = countif(tostring(ResponseMessages) contains '"cached_tokens"'),
    RowsWithRootUsageCached = countif(isnotnull(response.usage.prompt_tokens_details.cached_tokens))
```

```kusto
// Restrict the workspace and Application Insights resource before using this.
// The placeholder is not an actual resource ID.
AppMetrics
| where TimeGenerated >= ago(24h)
| where _ResourceId =~ '<APPLICATION_INSIGHTS_RESOURCE_ID>'
| where Name == 'Prompt Cached Tokens'
| summarize MetricRows = count(), CachedTokens = sum(Sum),
    MissingSubscription = countif(isempty(tostring(Properties['Subscription ID']))),
    MissingDeployment = countif(isempty(tostring(Properties['Deployment']))),
    MissingBackend = countif(isempty(tostring(Properties['Backend'])))
```

For representative known requests, compare the two source keys in a secure
workspace without exporting subscription IDs, hosts, or message bodies.
Measure matched and unmatched key counts and verify streaming and retry cases.
Do not treat aggregate matches as proof that every request or backend matches.

## Next-phase validation checklist

- [ ] Resolve the correct source resources and run the live checks.
- [ ] Verify metric name, log dimensions, time-series limits and ingestion loss.
- [ ] Validate actual backend selection and APIM subscription ID equality.
- [ ] Resolve duplicate-grain attribution and missing/unmatched semantics.
- [ ] Test Option B streaming and metrics-store-dimension behavior if considered.
- [x] Obtain approval for the policy default (Option B).
- [ ] Obtain approval before any time-window change or existing-column removal.
