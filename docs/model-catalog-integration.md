# Model catalog integration

Quality Studio treats Token Economy's model-routing policy and price catalog as the
authority for review model identity, capability, thinking levels, and routing status.
The review UI does not maintain a second hand-written model list.

The embedded snapshot is Token Economy `main` at commit
`769cfe2374005f5424e0ad18d090615d149f5ad1`, with policy date **2026-12-21** (QS-152).
It carries TE-124's Claude Opus 5.6 and Sonnet 5.6 and TE-102's `gpt-6.2-sol` route
ladder. The previous snapshot was the tagged v0.3.9 release
(`c8de755d31c806960ab81bc77ba19f9842c1c522`, policy 2026-11-01); no released tag or
package contains the 5.6 models yet, so this snapshot is taken from `main`.

## Integration decision

The preferred long-term integration is a `TokenEconomy` .NET package reference. The
project is packable, but the currently published `0.2.0` package predates
`ModelRoutingKnowledgeBase` and does not contain the required routing-policy API or
embedded `model-routing-policy.json`. Consuming that package would therefore expose
pricing but not the required capability and retirement facts.

Until a package containing the routing knowledge base is released, Quality Studio uses
the defined snapshot path:

- `token-economy-model-routing-policy.json` and `token-economy-model-prices.json` under
  `backend/AgentOrchestrator.CodeQuality/catalogues/` are exact Token Economy files;
- `token-economy-model-catalog.snapshot.json` records the upstream repository, commit,
  policy version, and SHA-256 for both files;
- every routing row needs a price row; a price row without a routing row is valid, because
  Token Economy also prices models that no CLI routes (GLM, MiMo);
- `ReviewModelCatalog` reads only these embedded files and joins routing facts with price
  availability for the API; and
- `npm run catalog:check` verifies snapshot hashes and the routing/price identity join in
  CI. Supplying a Token Economy checkout also performs the upstream drift comparison.

Refresh and verify the snapshot from a clean Token Economy checkout:

```shell
npm run catalog:sync -- --source ../token-economy
npm run catalog:check -- --source ../token-economy
```

`TOKEN_ECONOMY_REPOSITORY` is the equivalent automation input. The sync refuses dirty
upstream catalog files. A catalog update is complete only when both JSON files, the
snapshot manifest, affected tests, and UI behavior change together. Once a released
Token Economy package exposes `ModelRoutingKnowledgeBase`, replace this sync boundary
with the package API and remove the snapshot as one migration.

## Picker and validation behavior

`GET /api/models` exposes every synchronized policy row for diagnostics. The picker
offers only `selectable` and `fallbackOnly` rows and filters them by CLI (`codex`,
`claude`). Unsupported, restricted, and deprecated rows remain visible in the API but
cannot start a run. The host also joins the policy with read-only local CLI discovery
asynchronously during startup, with bounded probes and no synchronous wait on tasks.
`codex debug models` must list each Codex model with `visibility: list` before it is
offered; this rule applies to all Codex policy rows without a separate model-id list.
Policy rows with a `minimumCliVersion` also require an installed version at least that
high. In this snapshot GPT-6.1 Sol requires Codex 0.166.0, Claude Sonnet 5.5 requires
Claude Code 2.1.284, and Claude Opus 5.6 and Sonnet 5.6 require Claude Code 2.1.354. Missing, failed, or malformed
probes do not establish support. Probe failures, including permission and timeout errors,
supply no evidence for that probe; caller cancellation still propagates. A blocked model
stays visible and priced in diagnostics,
but `availableForNewRuns` is false and explicit selection is rejected. Restart the host
after upgrading or changing CLI access to refresh this evidence. The library's
`ReviewModelCatalog.Default` is the policy-only view; the API uses the local evidence
view for both the picker and run validation.

API smoke and run-store tests share `ReviewModelTestServices.UseSupportedReviewModels`
and inject fixed CLI support evidence (Codex
0.166.0 with the catalog's Codex models listed, Claude Code 2.1.354). This keeps
cost-cap tests, including Haiku 5.5's ambiguous prompt-size upper bound, independent
of the test host's installed CLIs. Catalog and API smoke tests exercise CLI gating
separately, including rejected versions and missing model listings.

Thinking ladders come from the policy rows: GPT-6.2 Sol supports low through max, GPT-6 Sol
supports low through max plus ultra, and GPT-6 Luna supports low through max. These models
reject minimal. Since TE-102 every core-task route runs on GPT-6.2 Sol, and GPT-5.6 Luna,
Terra and Sol are `unsupported` for new runs while staying visible and priced.

A compatible unknown id remains accepted (`gpt-*` for Codex, `claude-*` for Claude,
`gemini-*` for Gemini/Antigravity) so a newly released model is not blocked before the
next catalog sync. Such an id has no asserted capability or price. Known non-routable
models are never reclassified as custom ids.

## Usage pricing

`ReviewPriceCatalog.Default` contains GPT-6.1 Sol from 2026-09-29, Claude Sonnet
5.5 from 2026-09-28 and Claude Sonnet 5.6 from 2026-12-21, independently of local CLI
availability. All three currently have short-context rates of $2 input, $0.10 cache read,
$2.50 cache write, and $10 output per million tokens. Claude Opus 5.6 is priced from
2026-12-21 at the Opus 5.5 rates: $4 input, $0.20 cache read, $5 cache write, and $20
output (one-hour cache writes: $4 for Sonnet 5.6, $8 for Opus 5.6). Sonnet's $0.10 cache-read rate includes the later upstream
correction to the v0.3.7 snapshot's $0.20 transcription.

Ledger queries resolve each entry against its operation date using the synchronized
prices, replacing missing or stale recorded estimates without rewriting ledger history.
`GET /api/usage` exposes the resulting `estimatedCost` and aggregate `costStatus`
(`priced`, `partial`, or `unpriced`); individual successful estimates retain the
existing resolver status `resolved`. For example, 80k total input including 20k cache
reads and 10k cache writes, plus 10k output, costs $0.227 for either model at launch.
Usage that cannot establish a prompt-size tier retains the existing ambiguous-price
behavior rather than claiming a short-context estimate.

The first picker choice is always the policy default. Choosing it sends no model or
thinking override; the API then resolves the routing policy's route for the CLI
(`ReviewModelCatalog.ResolveDefault`) and passes that model and thinking level to the
CLI explicitly, so the run manifest, the run response, the sidecar, and the usage ledger
name the model that actually served the run, tagged `modelSource: policy-default`. For
Codex this is the recommendation itself. For Claude it is the policy's `cliTaskDefaults`
entry for `claude-code`: the `feature` entry (Claude Opus 5.6 / `medium`) for an ordinary
review, and the set's `hardTaskType` entry (`large`, Claude Opus 5.6 / `high`) when the
recommendation lands on the set's `hardScoreRouteId` (`sol-xhigh`, which every security
review reaches). When the local Claude Code cannot run that model (older than 2.1.354) or
the policy names no task default, Claude falls back to the policy's provider fallback for
the recommended route, or the strongest fallback-eligible Claude model when the policy
withholds every fallback from that route (the recommendation still names the floor it
does not reach). Codex policy defaults pass the same local CLI checks as explicit
selections. A blocked recommendation (missing listing or insufficient CLI version)
rejects preflight and run creation; it never silently substitutes the runner default.
Claude fallback selection also filters candidates by local CLI availability.
A CLI without policy rows keeps the runner default and is tagged
`modelSource: runner-default`. The below-floor confirmation applies to explicit routes
only. A selected thinking level is validated against the model policy and passed to
CodingAgentRunner's first-class `ThinkingLevel` request field.

## Correctness-floor ladder

`IsBelowCorrectnessFloor` compares an explicit route against the recommended hard floor
using a ladder read from the synchronized policy, not from a model list in C#:

- every `routes` entry whose `workflowRole` is `coreTask` contributes its `modelId`,
  `thinkingLevel`, and `rank`; a selection qualifies at that rank when it names the same
  model at that thinking level or stronger;
- every `providerFallbacks` entry qualifies its `modelId` at the strongest rank among the
  `forRouteIds` it is declared for, after removing `notForRouteIds`; and
- a model the policy qualifies for no core-task route ranks below every floor above the
  lightest one.

`forRouteIds` is an allow-list, and that is what keeps an equivalent-provider fallback
honest: `claude-sonnet-5` is declared only for `sol-medium` and `sol-high`, so it
satisfies the broad-contract floor and never the correctness-critical one, at any thinking
level. `notForRouteIds` is redundant against the current policy — the two lists do not
overlap — and is applied only so a future policy that contradicts itself resolves in the
restrictive direction. Price and quota still contribute no downward adjustment.

Route ids are the join between this ladder and `Recommend`, which still names its score
bands and floors in code. That join is checked when the catalog loads: a policy missing any
route the recommender can name is a load-time failure rather than a floor that silently
ranks zero, and an unrecognized floor id reports below-floor rather than skipping the gate.
Adding a model to the ladder stays a catalog sync; adding a *route* still needs a code
change here.

## Evidence artifact

Every durable review directory contains `result.json` beside `manifest.json`,
`progress.jsonl`, and `status.json`. It is atomically refreshed with run state and has
top-level `model`, `thinkingLevel`, and `cli` fields for Token Economy evidence import.
Missing overrides are explicit as `runner-default` and `model-default`; they are not
silently inferred. The artifact also includes scope, state, timestamps, counts, usage,
cost status, and stop reason.
