# APIM cached-token policy examples

These are examples, not deployed by this repository. Adapt them to the
effective API policy and test in a nonproduction gateway before use. Configure
an Application Insights logger, API diagnostics and the permissions described
in the [APIM metric policy documentation](https://learn.microsoft.com/en-us/azure/api-management/emit-metric-policy).

Both examples require the actual routing policy to set the `backendHost`
variable to the hostname of the backend that served the request and expose
the deployment as the `deployment-id` matched path parameter. A pool name
or a host chosen before a retry is not necessarily the serving backend. If
either value is absent the examples emit no metric, rather than attributing
usage to an invented value. Verify retries, failover and pools against gateway
logs before using the data for chargeback.

* `cached-tokens-emit-metric.xml` is Option B. It emits one
  `Prompt Cached Tokens` metric from the JSON response usage field, including
  a real zero. It does not emit a value when the field is missing or invalid.
  **It intentionally does not inspect `text/event-stream` responses.** Generic
  policy access to the final streaming usage chunk without buffering the
  response has not been validated; streaming cached usage is therefore missing.
  This is not a production-complete solution for streaming.
* `cached-tokens-llm-policy.xml` is the reference-style Option A. Its
  `llm-emit-token-metric` policy may emit multiple token metric names; streaming
  counts depend on provider support and receipt of the final usage payload.
* `cached-tokens-hybrid-streaming.xml` is an **optional, unvalidated** fallback:
  it uses Option B for non-streaming JSON requests and the built-in LLM policy
  for requests whose JSON body has `"stream": true`. The built-in policy can
  capture supported final streaming usage without reading the SSE response in
  an outbound policy, but emits additional metric names and loses Option B's
  single-metric cardinality advantage for streaming traffic. Some providers
  require `stream_options.include_usage=true`; interrupted streams, model or
  API differences, and missing usage can still lose counts. The routing policy
  must establish the actual `backendHost` **before the inbound LLM policy**;
  that is not established by this example and may be impossible for pools or
  retries. Do not use the fallback for such routes until verified. Validate
  once-only emission and metric dimensions end-to-end before enabling it.

Do not install both examples for the same traffic and metric source without
isolating their results: the report would otherwise count cached tokens twice.
The `Subscription ID`, `Deployment`, and `Backend` dimensions must match the
gateway log join keys. APIM's documented dimension and time-series limits
can silently drop new values. The metrics should be reconciled against known
requests before being used for billing.

Reading a JSON response body with `preserveContent: true` retains the content
for downstream processing, but has cost and latency implications. Test
payload integrity, normal and zero cached counts, missing or malformed usage,
failed requests, latency, client disconnects and retries. Do not use response
body inspection for SSE without proving that it does not buffer the stream.
