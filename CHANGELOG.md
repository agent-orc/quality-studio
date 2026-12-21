# Quality Studio change history

Product-level history. The rule library keeps its own in [`rules/CHANGELOG.md`](rules/CHANGELOG.md).

## Unreleased

### Changed — Claude Opus 5.6 and Sonnet 5.6 in the review catalog; Opus 5.6 is the Claude default (QS-152)

- Synchronized the Token Economy routing and price files from `main` (commit `769cfe2`, policy
  `2026-12-21`), which carry TE-124. `claude-opus-5-6` ($4 input / $0.20 cache read / $5 cache
  write / $20 output per million tokens) and `claude-sonnet-5-6` ($2 / $0.10 / $2.50 / $10) are
  priced from 2026-12-21 and selectable with Claude Code 2.1.354 or later. Opus 5.5 and Sonnet 5.5
  stay selectable.
- A Claude review without a model now runs the policy's `cliTaskDefaults` entry for `claude-code`:
  Opus 5.6 at `medium`, or at `high` when the recommendation lands on `sol-xhigh`. A Claude Code
  older than 2.1.354 keeps the earlier policy default, the Sonnet 5 `high` provider fallback.
- The same sync brings TE-102's routes: the score bands are now `sol-low`, `sol-medium`,
  `sol-high` and `sol-xhigh`, all on `gpt-6.2-sol`, and GPT-5.6 Luna, Terra and Sol and GPT-5.4
  mini are `unsupported` for new runs. The Codex default is `gpt-6.2-sol`.
- `catalog:check` accepts price rows without a routing row (Token Economy prices GLM and MiMo,
  which no CLI routes); every routing row still needs a price row.

### Changed — review catalog synced to Token Economy 0.3.9 (QS-136)

- Synchronized the released `v0.3.9` routing and price files (commit `c8de755`, policy
  `2026-11-01`). GPT-6.1 Terra and GPT-6.1 Sol are priced and selectable for explicit
  runs as the policy permits; neither becomes a default or floor equivalent.
- Corrected Claude Sonnet 5.5 cached-read pricing from $0.20 to $0.10 per million tokens
  back to its 2026-09-28 tariff. Usage queries now reprice stored runs with the current
  dated catalog, so a historical cached-read run reflects the correction.
- QS-121's 0.3.7 catalog target is superseded by the QS-127 and QS-136 release syncs.

### Fixed — .NET build scans no longer wait for lingering build servers (QS-128)

- The `roslyn-build-sarif` profile and the `dotnet-build` sensor pass `--disable-build-servers`.
  Without it a reused MSBuild node or the shared compiler server outlived `dotnet build`, kept the
  redirected output open, and the scan reported `dotnet timed out after 00:05:00` on every host
  that does not disable node reuse itself, including both GitHub Build runners.
- The quoted-path change-review test no longer creates a file name with `"` on Windows, where such
  a name cannot exist; a non-ASCII name exercises git's quoted diff headers on every system.

### Fixed — Agent Studio sign-in names the registered project (QS-140, follow-up to QS-132)

- The sign-in redirect for a page load without a session sends `project` as the id of the
  repository's `agent-studio` external reference when its registration carries one. Before, it
  always sent the lowercase repository id, although registrations now carry that reference.
- `GET /api/v1/session` documents `expiresAt`, and the browser's session type declares it. The
  capabilities example in `docs/api.md` lists `deep-link/1`, which every host announces.

### Added — Agent Studio sign-in, capabilities and deep link v1 (QS-132, AGT-3352 slice QSI-2)

- A hosted host configured with `AgentStudio:Federation:Issuer` accepts Agent Studio's signed
  hand-off at `POST /auth/agent-studio` (Ed25519 JWS, audience, 60 s lifetime with 30 s skew, `ver`,
  Studio `Origin`, single-use `jti` kept in the data root) and opens its own `__Host-qs-session`
  (idle 60 min, absolute 12 h). Sessions are authorized per repository from `repos` and by role
  (viewer, operator, owner), need `Origin` and `X-CSRF-Token` on unsafe requests, and spend against
  their user. Page loads without a session redirect to Studio's sign-in start. Without the issuer the
  receiver answers 404 and Local and bearer-hosted modes are unchanged.
- `POST /api/v1/federation/revoke` (service client) ends sessions by `sid` or `sub`;
  `GET /api/v1/session` reports the caller; `GET /api/v1/capabilities` declares
  `agent-studio-integration/1` ([schema](schemas/integration-capabilities.v1.schema.json)). The
  integration routes also answer under `/api/v1/`.
- Deep link v1 is documented in [`docs/api.md`](docs/api.md#deep-link-v1): `view=dashboard` and
  unknown views open the repository dashboard, and `card` renders "Back to <key>".

### Fixed — hosted-mode browser mutations and read-only checkouts (QS-132)

- The browser UI now sends `X-Client-Id` with every mutation in bearer-token hosted mode; before, every
  browser edit there was refused with `401`.
- The container image trusts exactly the registered repository roots as Git `safe.directory` instead
  of `'*'`, and `scripts/check-container-git.mjs` proves Git reads a read-only checkout owned by
  another uid. The image build now copies the review response schema the analysis library embeds,
  without which `dotnet publish` failed.
- Reading the ignore list no longer creates `.quality/findings/` in the checkout, so a read-only
  mounted checkout serves the tree instead of failing with `500`.
### Changed — price catalog synced to Token Economy 0.3.8 (QS-127, covers QS-121)

`npm run catalog:sync` ran against the `v0.3.8` tag (Token Economy `c6d1de5`, policy `2026-10-21`).
The catalog grows from 22 to 30 models.

- Newly priced and selectable: Claude Haiku 5.5, Gemini 4 Argon and Gemini 3.8 Flash. The QS-121
  models GPT-6.1 Sol and Claude Sonnet 5.5 are included, as are Claude Opus 5.5, GPT-6 Sol and
  GPT-6 Luna. The Gemini models are test-only Antigravity pins: they can be chosen explicitly but
  are never a default. Gemini prices are dated, so the introductory rates switch on 2026-12-01
  (Argon) and 2027-01-01 (Flash).
- The policy now points the `luna-medium` route at `gpt-6-luna` and both Sol routes at `gpt-6-sol`.
  Recommendations take each route's model from the synchronized policy instead of hard-coded ids.
  Without that, the default security recommendation (`gpt-5.6-sol`/xhigh) would have fallen below
  its own floor. An explicit `gpt-5.6-sol` run now counts as below every floor.
- `claude-opus-5` and `claude-haiku-4-5` can now be selected explicitly. Thinking-level lists
  follow upstream (for example, `gpt-6-astra` gains `ultra` and `gpt-5.6-luna` loses it).
- Prompt-size tiers are priced. Claude Haiku 5.5 bills a request's whole prompt at the higher rate
  above 100K tokens; GPT-6.1 Sol does the same above 272K. A ledger operation is a CLI run that can
  span several requests, so only an operation whose summed prompt stays below the first tier is
  priced at the base rate. Otherwise its cost has status `ambiguousPromptSize` with `total: null`,
  not the cheap tier, plus `lowerBound` and `upperBound`. The cost cap counts such an operation at
  its upper bound, and the run views label that amount "up to … (ambiguous prompt size)". The
  usage history shows the range. `usage-ledger.v4` and `flow-review.v1` accept the new fields and
  status.

### Fixed — frontend test run reports leaked promise rejections as failures (QS-122)

- The API retry spec `gives up after the configured number of retries` no longer leaves its
  expected `/api/repos/default/tree` 503 as an unhandled promise rejection, which zone.js
  printed as an `ERROR: HttpErrorResponse` line in the middle of an otherwise green run.
- A test-only guard (`frontend/src/testing/unhandled-rejections.spec.ts`) now fails the spec that
  leaks an unhandled promise rejection, or fails the run if it surfaces after the last spec,
  instead of logging it to the console only.

### Added — change-review store, ingest and change view (QS-134, AGT-3352 QSI-5)

- A change-review verdict is computed at most once per repository, range, policy hash, rule-set hash
  and catalogue version. `POST /api/repos/{id}/change-review` answers from the store without a model
  call when the key holds a decisive verdict, and stores every result it computes. Infrastructure
  verdicts are stored but never reused.
- `PUT /api/v1/repos/{id}/change-reviews` ingests a `change-review-verdict.v1` document from Agent
  Studio's Review Plane, with card, round and attempt provenance. Repeating an ingest is safe. An
  unknown schema version answers `422`.
- `GET /api/v1/repos/{id}/change-reviews?base=&head=[&previous=]` returns the stored verdicts of a
  range, newest rule set first, with commit presence, diff excerpts and the "this round only"
  findings.
- The deep link `view=change&base=&head=[&card=][&previous=]` opens a change view. It shows the
  verdict, severity counts, findings above the diff lines they cite, and provenance. A range
  without a verdict shows "Not reviewed" with an operator "Run review". A missing commit shows
  "Commit not present on this host". Infrastructure verdicts show as unavailable, never as pass.
- `GET /api/v1/capabilities` announces contract `agent-studio-integration/1` with feature
  `change-review-store`.

### Fixed — Agent Studio repository preparation (QS-103)

- Frontend tests now select the no-sandbox Chromium launcher on Linux even when the execution
  environment is not forwarded to `npm test`. This prevents Playwright Chromium from aborting
  before Karma starts the suite on the Agent Studio runner. The launcher also avoids `/dev/shm`.

### Added — rule pool management (QS-112)

The named-rule library is now managed, not only inspected. **Review policy → Rules & rationale**
and the repository API write overrides (enablement, severity, reason) per repository and globally,
custom rules, custom packs and per-project applicability, with rule-set import and export as one
versioned `rule-set.v1` file and an append-only audit trail per scope.

- Custom rules in `.quality/rules/custom/` or `<data root>/rules/custom/` use the authored rule
  format and are validated when the pool is resolved; no rebuild is needed. `QS-` stays reserved for
  the built-in library.
- Rule packs per project type (`dotnet-service`, `angular-app`, `public-website`,
  `security-baseline`, plus custom packs) replace the house-style default when a repository or the
  host chooses them in `applicability.json`. Without a choice the `house-style` pack applies, which
  is the previous behaviour.
- Every write is validated against the complete pool first; a change that would add a configuration
  problem is rejected with located diagnostics and nothing is written. A broken hand edit still fails
  reviews closed, and `GET …/rules` now reports it under `diagnostics` instead of answering 422.
- Global changes require a client that may register repositories. Audit trails live in the data
  root (`<project data root>/rules/audit.jsonl`, `<data root>/rules/audit.jsonl`).
- The rule pool's files are part of the hierarchy snapshot key, so a global rule change refreshes the
  tree even though the data root is outside Git's view.
- New schemas `rule-applicability.v1`, `rule-pack.v1`, `rule-pack-catalogue.v1`, `rule-set.v1`,
  `rule-audit.v1`; the id patterns of `rule-catalogue.v1` and `rule-config.v1` admit custom rule ids.
  Contract and API: [`docs/rule-pool-management.md`](docs/rule-pool-management.md).

### Changed — analyzer rules are catalogue citizens (QS-113)

The Roslyn, ESLint and tsc profiles failed on real repositories in the 2026-09-28 evaluation against
the Agent Studio checkout (defects D8-D10). Fixed:

- **Roslyn**: `-p:ErrorLog=…,version=2.1` was split by MSBuild at the comma into a SARIF 1.0 log the
  importer rejected, every project of a solution wrote the same file, and an incremental build logged
  nothing. The profile now forces a compile (`--no-incremental`) and hands MSBuild a generated import that
  gives every project its own SARIF 2.1 log (`%2C`-escaped); the sensor merges the log directory.
- **tsc**: runs the workspace's own compiler through `node` with `-p`, and checks each project a
  solution-style `tsconfig.json` references (`tsc -p` on Angular's root config compiled nothing).
- **ESLint**: the binary, the formatter and the flat config are resolved from the workspace, including
  hoisted `node_modules`, and the `frontend` profile runs in `frontend/`.
- **Probes** run in the analysed repository and the profile's working directory instead of the host's.
  A config, report or log that cannot be read or written makes the sensor unavailable with the reason;
  a probe that still throws marks only its own sensor unavailable in the repository's sensor list.
- The SARIF import honours `suppressions` and reports `suppressedFindings`.

Deterministic sensor results are persisted in the data root (`analyzers/<sensor>.json`) by scans and by
review evidence collection, shown as badges in the explorer and as an analyzer strip and gutter marks in
the editor (`GET /api/repos/{id}/analyzers`, `…/analyzers/counts`, and `analyzers` on the file response).

Analyzer ids map to named rules through `deterministicRuleIds` (rule library 1.6.0): twelve rules list the
Roslyn, compiler, ESLint and Angular compiler ids that check them, and two opt-in family rules own
`CS*`/`CA*`/`IDE*` (QS-CS-013) and `TS*` (QS-NG-014). A linked finding reaches the review agent with
`catalogueRuleIds`, so one rule is enforced by the analyzer and explained by the agent.
### Changed — reviewers run isolated from repository and operator instructions (QS-116)

Agent reviews used to run the reviewer CLI in the operator's shared context and let it load the
reviewed checkout's `CLAUDE.md` / `AGENTS.md`, so a repository could steer its own grade (D12).
Every review now runs in a clean per-run CLI home with launch flags that exclude repository
instruction files, project settings and hooks, skills, plugins and MCP servers. After the run the
CLI's own transcript is read back; a run that loaded an instruction file, a skill or an MCP server,
or whose transcript is missing, malformed or lacks its system-prompt record, is refused and writes
no sidecar. The runner's subagent delegation is off for reviews, so the checkout's
`contexts/delegation-economy.md` never reaches the prompt and no agent definitions are written into
the checkout. Repository instruction files are **excluded**, not quoted: they stay readable as
ordinary files, and review guidance belongs in `.quality/inputs/`.
`review-meta.v3` gains an optional `reviewer.context` block recording the loaded and excluded
instruction files, skills, MCP servers, and the system-prompt and prompt sizes. `gemini` and
`antigravity` are refused as reviewer CLIs because they cannot be isolated. See
[`docs/reviewer-isolation.md`](docs/reviewer-isolation.md).

### Fixed — Claude usage accounting, caps and cost estimates (QS-110)

The ledger dropped Claude's `cache_creation_input_tokens` and priced Claude's cache reads as if
they were a share of the fresh input, so the 2026-09-28 agent-studio-dev sweep recorded USD 12.50
against USD 22.53 billed, token and cost caps saw only part of the input, and the preflight
predicted USD 56.59 for a USD 10.61 run (defects D5-D6).

- The review agent reads cache-write tokens from the Claude CLI's raw `result` line (the runner's
  usage summary drops them). `inputTokens` now counts every input token — fresh, cache read and
  cache write — with `cachedInputTokens` and the new `cacheWriteInputTokens` as subsets, each priced
  at its catalogue rate. Token caps and cost caps therefore count all input.
- Usage ledger schema 4 (`schemas/usage-ledger.v4.schema.json`). Earlier entries are not rewritten:
  pre-schema-4 Claude entries are normalized and repriced on read and flagged with an
  `accountingNote` as under-priced (their cache writes were never captured); `GET /api/usage`
  reports `underPricedRuns` and `cacheWriteInputTokens`, and the usage history shows both.
- The preflight estimate learns only from recorded operations of the same CLI, model and review
  kind, per level; without such history it falls back to the rendered prompt size. The estimate
  carries its `basis` (`history` or `prompt-size`) and cache classes, and the preflight sheet shows
  the basis.

### Added — metrics beyond grades: coverage producer and complexity (QS-115)

- **Coverage producer.** The `coverage` sensor can run a host-owned, time-boxed profile before it
  ingests: `dotnet-test-coverage` (`dotnet test --collect "Code Coverage;Format=cobertura"`, 900 s),
  `vitest-frontend-coverage` and `vitest-root-coverage` (600 s). Opt-in per repository through
  `configuration.profile`; each run writes to `coverage/produced/<profile>/<run-id>/` in the data root, never the
  checkout. A failed producer keeps the last snapshot. Analyzer profiles gained `timeoutSeconds`.
- **Complexity.** Cyclomatic and cognitive complexity per function and file for C# (Roslyn syntax) and
  TypeScript/JavaScript, in every risk row (`complexity`), in a new `GET /api/repos/{repoId}/complexity`
  route, and as a sortable column of the risk view. It feeds the risk score as a 20 % component; files
  without a measurement keep the earlier weights.
- **Directory grade projection.** A directory without its own review shows the line-weighted mean of
  its files' grades, labelled `projection` (`≈C · 79`), with how many of its files it rests on.

### Changed — keep host-dependent tests out of the Windows pre-main gate (QS-120)

The 15-second boundary inventory scale budget is `MachineBound`, matching the
QS-115 change. The fake Codex 100 KiB stdin transport is `MachineBound` only on
Windows, where the QS-97 pre-main gate failed it under load; it remains in the
Linux gate, and the fake Claude transport remains in both gates. The test-lane
guideline now classifies timing budgets and host-dependent live-process transports.

### Changed — review output contract, finding identity and failure handling (QS-109)

From the 2026-09-28 evaluation of the Agent Studio checkout (defects D2-D4):

- **Answers are read, not matched.** The first complete JSON object in an agent answer is read with a
  string-aware reader instead of a lazy fence regex, so valid JSON whose strings contain a code fence
  is accepted. Every review prompt carries the new
  [`review-response.v1.schema.json`](schemas/review-response.v1.schema.json). A refused answer is
  retried once with the refusal reason; each refused answer is kept, capped at 32,768 characters, in
  `runs/<runId>/rejections.jsonl`.
- **Findings keep their identity across reruns.** A re-reported finding keeps an earlier identity by
  rule id plus overlapping anchor span on content with the same hash, never by its wording or by the
  text of the code it encloses alone: a finding that matches no earlier anchor gets a fingerprint no
  lifecycle record uses, so it cannot inherit a disposition by text. A finding
  missing from a rerun of unchanged code is `not-reobserved`, never `resolved`; the run report delta
  lists such findings under `notReobserved`.
- **Identical provider failures stop the sweep.** After `ReviewJobs:ProviderFailureStopThreshold`
  (default 3) consecutive identical provider or authentication failures the run ends as `failed`
  with the reason and skips the remaining files. `GET /api/quotas` returns each provider's login
  state in `auth`, and the top bar shows it next to the quota.
### Changed — no hidden builds: sensor evidence is cached per commit and build sensors are opt-in (QS-111)

A review run used to execute every enabled sensor on the whole repository before it started — with
the build sensor enabled, a full Release build per run (defect D7 of the 2026-09-28 evaluation) —
and a security review rescanned the repository once per file prompt.

- Sensor results are stored per commit and inputs under `sensor-cache/` in the data root; a run on
  an unchanged working copy reuses them instead of running the sensors. `refreshSensors: true`
  ignores stored results.
- Security evidence runs once per run and is projected onto each subject.
- `dotnet-build` and `angular-compiler` run only when the run names them in `optInSensors`.
- The review preflight lists which sensors the run executes, reuses, or holds for opt-in, with
  expected durations; a started run reports what each sensor did.

### Fixed — large and aggregate reviews launch on Windows (QS-108)

The review agent now hands Claude its prompt over stdin (`ClaudePromptTransport.Stdin`) instead of
as a command-line argument; Codex already used stdin. On Windows the 32,767-character command-line
limit had stopped every folder-level review and files above about 20 KB from launching. Limits
per OS and the regression test are described in [`docs/review-runs.md`](docs/review-runs.md#prompt-transport).

### Changed — the studio no longer writes into the checkout it analyses (QS-102)

Everything a run generates now lives in a per-project **data root** outside the analysed working
copy: `%LOCALAPPDATA%\QualityStudio\projects\<project-key>\` by default, overridable with
`QualityStudio:DataRoot` or `QUALITY_STUDIO_DATA_ROOT`. The container image and `docker-compose.yml`
point it at the `/data` volume that was already reserved for this.

Moved out of the checkout: review sidecars, `findings/`, `reports/`, `usage/`, `boundaries/`,
`coverage/`, `changes/`, `flows/`, `runs/` and the attack coverage ledger. Author-owned inputs stay
where they are and are still versioned — `.quality/scope.json`, `.quality/inputs/`,
`.quality/rules/overrides.json`, `.quality/security/` and `.quality/attacks/catalogue.json` — as does
`.quality/preflight/`, which an external analyzer writes under the working directory it runs in.

Review sidecars changed shape as well as location: instead of a `.quality/reviews` folder beside
every reviewed file, one `reviews/` lane in the data root mirrors the subject's directory.

Why: this repository is both the integration checkout of the QS project in Agent Studio and a
project the studio analyses. Every run left the working tree dirty, Agent Studio refuses to
fast-forward a dirty checkout, and QS-85 failed on that on 2026-08-27. Committing 139 generated
files on 2026-09-06 unblocked nine deliveries but was a workaround, not the rule.

### Added

- `.agent-studio/project.yml` and `.agent-studio/prepare` (QS-103): the repository-owned Agent
  Studio M1 execution definition — stack, tool version manifests, prepare/build/test/lint commands,
  named test suites with expected durations, cache paths, capabilities, environment, and the
  development-server lifecycle — validated against `project-execution.schema.json`. See the
  [README](README.md#agent-studio-repository-preparation) for the local commands.
- `quality migrate-data [path] [--dry-run]` moves an existing checkout's generated `.quality` data
  to its data root. Idempotent, refuses to overwrite what the data root already holds, and leaves
  inputs alone.
- The API warns at startup when a registered project root still carries generated studio data or has
  uncommitted changes below a `.quality` folder — the exact condition that blocks integration.

### Fixed

- The live report no longer grades files that are absent from the checked-out branch. Sidecars used
  to be committed, so a branch switch changed which of them existed; the data root is shared across
  branches, and without this a branch that deleted a file would still be graded on it.

### Removed

- Monthly usage ledgers and `.quality/reports/runs/*.json` are no longer versioned. `.gitignore`
  ignores everything under `.quality` and names the author-owned inputs back in. A report meant to
  be shared is exported deliberately with `quality report --output`.
- `.gitattributes` held one rule, `merge=union` for the in-tree usage ledgers. Those ledgers are no
  longer in the tree, so the file is gone.

### Upgrading

`.gitignore` does not untrack a file that is already committed, so an existing checkout needs one
migration and one commit:

```shell
dotnet run --project src/quality-cli -- migrate-data . --dry-run
dotnet run --project src/quality-cli -- migrate-data .
git commit -am "chore(quality): move generated studio data out of the checkout"
```

Two known consequences, both from features that read sidecars out of Git history and therefore can
only see the layout that history was written in:

- The score trend in `quality report` keeps every point up to the migration commit and gains none
  after it. Live grades are read from the data root and are unaffected.
- A change review over a range whose endpoints are both after the migration reports no agent-grade
  movement. Everything it derives from the diff — touched units, boundary and coverage facts,
  evidence economy — is unaffected, and a range spanning older commits still reads their sidecars.

See [`docs/data-root.md`](docs/data-root.md).
