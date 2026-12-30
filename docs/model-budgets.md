# Model requests and budgets

`RuntimeOptions.Limits` supplies the host defaults. A new request without limits inherits them. Explicit request limits can reduce a bound. The model window also limits effective context. The checkpoint carries resolved limits and cumulative usage across resume. Raise a supported limit through an explicit recovery decision.

Every runtime request, retry and Ollama text fallback receives a separate allowance. The runtime reserves the estimated prompt and requested output before sending. It takes the smallest output allowance allowed by the context, per-response limit, remaining tokens and affordable output tokens. Prices use currency units per million tokens. A zero price is valid. A cost limit requires both prices.

Usage reported by the provider replaces the reservation once. Missing usage on a complete response is estimated. When an interrupted request lacks an output count, the full output allowance remains charged. `EstimatedAttempts` counts attempts using estimated values. `UncertainAttempts` includes outstanding reservations and interrupted estimates. The runtime checks actual usage before accepting the answer or dispatching tools.

The estimate uses the encoded context. A provider may tokenize differently or add its own instructions, so actual charges can exceed the estimate. Use the provider's spending controls when a hard billing cap matters.

A provider ending early produces `OutputLimit`, `ModelRefusal` or `ModelInterrupted` as applicable. These outcomes cannot dispatch a partial call or return a successful CLI status. Hosts implementing `IModelProvider` should respect `ModelInput.MaxOutput`, treat `SingleAttempt` as one physical request and report finish reasons and usage in `Delta`.
