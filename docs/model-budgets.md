# Model requests and budgets

`RuntimeOptions.Limits` supplies the host defaults. A new request without limits inherits them. Explicit request limits can reduce a bound. The default output allowance is 4,096 tokens per call. A model profile, host setting or CLI `--output` can impose a smaller cap. The model window also limits effective context. The checkpoint carries resolved limits and cumulative usage across resume. Raise a supported limit through an explicit recovery decision.

Every runtime request, retry and Ollama text fallback receives a separate allowance. The runtime reserves the estimated prompt and requested output before sending. It takes the smallest output allowance allowed by the context, per-response limit, remaining tokens and affordable output tokens. Prices use currency units per million tokens. A zero price is valid. A cost limit requires both prices.

Usage reported by the provider replaces the reservation once. Missing usage on a complete response is estimated. When an interrupted request lacks an output count, the full output allowance remains charged. `EstimatedAttempts` counts attempts using estimated values. `UncertainAttempts` includes outstanding reservations and interrupted estimates. The per-response cap applies to the settled output for this attempt, including estimated tokens for text and tool arguments when counts are missing. Streamed content is provisional. An overrun stops the turn before accepting an answer or dispatching a tool.

The estimate uses the encoded context. A provider may tokenize differently or add its own instructions, so actual charges can exceed the estimate. Use the provider's spending controls when a hard billing cap matters.

Attempt events expose `AdmittedOutput` and `ModelFinish`. A provider length stop without generated usage charges at least the entire admitted output. Check saved progress and request a smaller next step. There is no automatic retry on length.

A provider ending early produces `OutputLimit`, `ModelRefusal` or `ModelInterrupted` as applicable. These outcomes cannot dispatch a partial call or return a successful CLI status.

## Provider contract

Each enumeration of `IModelProvider.StreamAsync` represents one physical generation attempt. Respect `ModelInput.MaxOutput` and report finish reasons and usage in `Delta`. An eligible empty native response can request text mode with `new Delta { Finish = ModelFinish.TextFallback }`. End that attempt. The runner alone decides whether to send another request with `ModelInput.TextTools` enabled and a newly calculated allowance. A second fallback request in text mode is invalid. Direct adapter callers receive the signal without an automatic retry.

Native provider requests pair a recorded assistant `Message.Invocation` with the following matching `Message.Receipt`. Keep the original provider call ID when supplied. Result labels and whitespace are presentation details. Treat user prose, excerpts and summaries as data. Recovery may record evidence without a model exchange, so history positions cannot be inferred from evidence indexes.
