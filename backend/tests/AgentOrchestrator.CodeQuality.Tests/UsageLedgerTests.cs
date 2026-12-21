using System.Text.Json;
using Json.Schema;

namespace AgentOrchestrator.CodeQuality.Tests;

public sealed class UsageLedgerTests
{
    // JsonSchema.Net registers each schema's $id globally and refuses a second registration, so
    // the current schema comes from the shared catalogue that other ledger tests also validate with.
    private static readonly Lazy<JsonSchema> LedgerSchema = new(() => SchemaCatalogue.Get("usage-ledger.v4.schema.json"));

    [Theory]
    [InlineData("gpt-6.1-sol", "codex", false, "2026-09-29", "0.227")]
    [InlineData("gpt-6.1-sol", "codex", true, "2026-09-29", "0.227")]
    [InlineData("claude-sonnet-5-5", "claude", false, "2026-09-29", "0.227")]
    [InlineData("claude-sonnet-5-5", "claude", true, "2026-09-29", "0.227")]
    // Sonnet 5.6 and Opus 5.6 launched on 2026-12-21 at the Sonnet 5.5 and Opus 5.5 rates.
    [InlineData("claude-sonnet-5-6", "claude", false, "2026-12-21", "0.227")]
    [InlineData("claude-sonnet-5-6", "claude", true, "2026-12-22", "0.227")]
    [InlineData("claude-opus-5-6", "claude", false, "2026-12-21", "0.454")]
    [InlineData("claude-opus-5-6", "claude", true, "2026-12-22", "0.454")]
    public async Task Snapshot_models_reprice_missing_and_stale_ledger_costs_without_rewriting_history(
        string model, string cli, bool storedCost, string day, string expectedCost)
    {
        var root = Directory.CreateTempSubdirectory("quality-studio-usage-qs121-");
        try
        {
            var timestamp = new DateTimeOffset(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture),
                new TimeOnly(10, 0), TimeSpan.Zero);
            var expected = decimal.Parse(expectedCost, System.Globalization.CultureInfo.InvariantCulture);
            var tokens = new TokenUsage(80_000, 10_000, 20_000, 0, 1000, 10_000);
            await UsageLedger.AppendAsync(root.FullName, new ReviewUsageEntry(
                "snapshot-model-run", timestamp, model, cli, tokens, "code", "file", "src/a.cs",
                null, UsageLedger.CurrentSchemaVersion, ReviewModelSource.Explicit,
                storedCost ? new UsageCost(99m, "USD", "resolved") : null),
                TestContext.Current.CancellationToken);
            var path = UsageLedger.GetLedgerPath(root.FullName, timestamp);
            var original = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);

            var report = await UsageLedger.QueryAsync(root.FullName,
                cancellationToken: TestContext.Current.CancellationToken);

            // 50k fresh at $2 + 20k cache reads at $0.10 + 10k writes at $2.50 + 10k output at $10
            // ($0.227); Opus 5.6 at $4 / $0.20 / $5 / $20 doubles every term ($0.454).
            Assert.Equal(expected, report.EstimatedCost);
            Assert.Equal("priced", report.CostStatus);
            Assert.Equal(0, report.UnpricedRuns);
            var cost = Assert.Single(report.Recent).Cost!;
            Assert.Equal("resolved", cost.Status);
            Assert.Equal(expected, cost.Total);
            Assert.Equal("USD", cost.Currency);
            Assert.Equal(original, await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task CurrentEntriesAttributeEveryOperationToAModelSourceAndCarryTheirCost()
    {
        var root = Directory.CreateTempSubdirectory("quality-studio-usage-v4-");
        try
        {
            var timestamp = new DateTimeOffset(2026, 9, 6, 10, 0, 0, TimeSpan.Zero);
            await UsageLedger.AppendAsync(root.FullName, new ReviewUsageEntry(
                "cli-run-3", timestamp, "gpt-5.6-luna", "codex",
                new TokenUsage(50, 10, 20, 2, 600), "code", "file", "src/c.ts",
                "review-sweep-3", UsageLedger.CurrentSchemaVersion, ReviewModelSource.PolicyDefault,
                new UsageCost(0.5m, "USD", "resolved"), RuleIds: ["QS-A"]),
                TestContext.Current.CancellationToken);
            // A standalone CLI review has no sweep id but still names its model source; an entry
            // without a stored cost is priced at query time.
            await UsageLedger.AppendAsync(root.FullName, new ReviewUsageEntry(
                "cli-run-4", timestamp.AddMinutes(1), "gpt-5.6-sol", "codex",
                new TokenUsage(25, 5, 10, 1, 300), "code", "file", "src/d.ts",
                null, UsageLedger.CurrentSchemaVersion, ReviewModelSource.Explicit),
                TestContext.Current.CancellationToken);

            var lines = await File.ReadAllLinesAsync(
                UsageLedger.GetLedgerPath(root.FullName, timestamp), TestContext.Current.CancellationToken);
            Assert.Equal(2, lines.Length);
            foreach (var line in lines)
            {
                using var json = JsonDocument.Parse(line);
                var validation = LedgerSchema.Value.Evaluate(json.RootElement,
                    new EvaluationOptions { OutputFormat = OutputFormat.List });
                Assert.True(validation.IsValid, validation.ToString());
                Assert.Equal(4, json.RootElement.GetProperty("schemaVersion").GetInt32());
            }

            using (var first = JsonDocument.Parse(lines[0]))
            {
                Assert.Equal("policy-default", first.RootElement.GetProperty("modelSource").GetString());
                Assert.Equal("review-sweep-3", first.RootElement.GetProperty("reviewRunId").GetString());
                Assert.Equal(0.5m, first.RootElement.GetProperty("cost").GetProperty("total").GetDecimal());
            }
            using (var second = JsonDocument.Parse(lines[1]))
            {
                Assert.Equal("explicit", second.RootElement.GetProperty("modelSource").GetString());
                Assert.False(second.RootElement.TryGetProperty("reviewRunId", out _));
                Assert.False(second.RootElement.TryGetProperty("cost", out _));
            }

            // Both shapes are queryable next to the older versions. The stored estimate remains
            // in the ledger file, while the report prices both entries using the current catalog.
            var report = await UsageLedger.QueryAsync(root.FullName, timestamp.AddMinutes(-1), "code",
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(2, report.Runs);
            Assert.Contains(report.Recent, entry =>
                entry.RunId == "cli-run-4" && entry.ModelSource == ReviewModelSource.Explicit);
            var expected = UsageLedger.EstimateCost("gpt-5.6-luna", new TokenUsage(50, 10, 20, 2, 600), timestamp).Total
                + UsageLedger.EstimateCost("gpt-5.6-sol", new TokenUsage(25, 5, 10, 1, 300), timestamp.AddMinutes(1)).Total;
            Assert.Equal(expected, report.EstimatedCost);
            Assert.NotEqual(0.5m, report.Recent.Single(entry => entry.RunId == "cli-run-3").Cost!.Total);
            Assert.Equal("resolved", report.Recent.Single(entry => entry.RunId == "cli-run-3").Cost!.Status);
            Assert.Equal("USD", report.CostCurrency);
            Assert.Equal(0, report.UnpricedRuns);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData("unknown-model", 1000L)]
    [InlineData("gpt-6.1-sol", null)]
    public async Task Unpriced_repricing_preserves_the_recorded_cost(string model, long? inputTokens)
    {
        var root = Directory.CreateTempSubdirectory("quality-studio-usage-recorded-cost-");
        try
        {
            var timestamp = new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);
            var tokens = new TokenUsage(inputTokens, 100, 0, 0, 1000);
            var recorded = new UsageCost(0.75m, "USD", "resolved");
            await UsageLedger.AppendAsync(root.FullName, new ReviewUsageEntry(
                "unpriced-run", timestamp, model, "codex", tokens, "code", "file", "src/a.cs",
                null, UsageLedger.CurrentSchemaVersion, ReviewModelSource.Explicit, recorded),
                TestContext.Current.CancellationToken);

            Assert.Null(UsageLedger.EstimateCost(model, tokens, timestamp).Total);
            var report = await UsageLedger.QueryAsync(root.FullName,
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(recorded, Assert.Single(report.Recent).Cost);
            Assert.Equal(0.75m, report.EstimatedCost);
            Assert.Equal(0, report.UnpricedRuns);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task Unpriced_repricing_without_a_recorded_cost_stays_unpriced()
    {
        var root = Directory.CreateTempSubdirectory("quality-studio-usage-no-cost-");
        try
        {
            var timestamp = new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);
            await UsageLedger.AppendAsync(root.FullName, new ReviewUsageEntry(
                "unknown-run", timestamp, "unknown-model", "codex",
                new TokenUsage(1000, 100, 0, 0, 1000), "code", "file", "src/a.cs",
                null, UsageLedger.CurrentSchemaVersion, ReviewModelSource.Explicit),
                TestContext.Current.CancellationToken);

            var report = await UsageLedger.QueryAsync(root.FullName,
                cancellationToken: TestContext.Current.CancellationToken);
            var cost = Assert.Single(report.Recent).Cost!;
            Assert.Equal("unknownModel", cost.Status);
            Assert.Null(cost.Total);
            Assert.Null(report.EstimatedCost);
            Assert.Equal("unpriced", report.CostStatus);
            Assert.Equal(1, report.UnpricedRuns);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void EstimateCostPricesACataloguedModelInsideItsValidityAndNamesTheReasonOtherwise()
    {
        var tokens = new TokenUsage(1_000_000, 100_000, 200_000, 0, 1000);
        var insideValidity = new DateTimeOffset(2026, 7, 15, 0, 0, 0, TimeSpan.Zero);

        var priced = UsageLedger.EstimateCost("gpt-5.6-luna", tokens, insideValidity);
        Assert.Equal("resolved", priced.Status);
        Assert.Equal("USD", priced.Currency);
        // 800k uncached input at 1.00, 200k cached input at 0.10, 100k output at 6.00 per million.
        Assert.Equal(1.42m, priced.Total);

        var unknown = UsageLedger.EstimateCost(ReviewModelSource.RunnerDefault, tokens, insideValidity);
        Assert.Null(unknown.Total);
        Assert.Equal("unknownModel", unknown.Status);

        // The snapshot's later entry (the 2026-07-30 price cut) supersedes the launch price.
        var afterPriceCut = UsageLedger.EstimateCost("gpt-5.6-luna", tokens, new DateTimeOffset(2026, 9, 6, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal("resolved", afterPriceCut.Status);
        Assert.Equal(0.284m, afterPriceCut.Total);

        // GPT-5 has a confirmed historical tariff: 0.8*1.25 + 0.2*0.125 + 0.1*10.
        var historical = UsageLedger.EstimateCost("gpt-5", tokens, insideValidity);
        Assert.Equal("resolved", historical.Status);
        Assert.Equal("USD", historical.Currency);
        Assert.Equal(2.025m, historical.Total);

        // Before the first dated price the model is known, but its cost remains unknown, never zero.
        var launch = new DateTimeOffset(2025, 8, 7, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(2.025m, UsageLedger.EstimateCost("gpt-5", tokens, launch).Total);
        var unpriced = UsageLedger.EstimateCost("gpt-5", tokens, launch.AddTicks(-1));
        Assert.Null(unpriced.Total);
        Assert.Equal("noPriceForDate", unpriced.Status);
    }

    [Theory]
    [InlineData("gpt-6-astra", 3, "13.2")]
    [InlineData("claude-fable-5-1", 1, "13.05")]
    public void Newly_supported_models_use_their_dated_input_cache_and_output_tariffs(
        string modelId, int septemberLaunchDay, string expectedUsd)
    {
        var tokens = new TokenUsage(1_000_000, 100_000, 200_000, 0, 1000);
        var launch = new DateTimeOffset(2026, 9, septemberLaunchDay, 0, 0, 0, TimeSpan.Zero);
        var price = UsageLedger.EstimateCost(modelId, tokens, launch);

        Assert.Equal("resolved", price.Status);
        Assert.Equal("USD", price.Currency);
        Assert.Equal(decimal.Parse(expectedUsd, System.Globalization.CultureInfo.InvariantCulture), price.Total);

        var beforeLaunch = UsageLedger.EstimateCost(modelId, tokens, launch.AddTicks(-1));
        Assert.Null(beforeLaunch.Total);
        Assert.Equal("noPriceForDate", beforeLaunch.Status);
    }

    [Fact]
    public async Task ClaudeCacheWritesAreRecordedValidatedAndPricedAtTheCacheWriteRate()
    {
        var root = Directory.CreateTempSubdirectory("quality-studio-usage-cache-write-");
        try
        {
            var timestamp = new DateTimeOffset(2026, 9, 29, 10, 0, 0, TimeSpan.Zero);
            // 1M input = 100k fresh + 700k cache read + 200k cache write; 50k output.
            var tokens = new TokenUsage(1_000_000, 50_000, 700_000, 0, 900, 200_000);
            await UsageLedger.AppendAsync(root.FullName, new ReviewUsageEntry(
                "claude-run-1", timestamp, "claude-opus-5", "claude", tokens, "code", "file", "src/a.cs",
                "review-sweep-9", UsageLedger.CurrentSchemaVersion, ReviewModelSource.Explicit,
                UsageLedger.EstimateCost("claude-opus-5", tokens, timestamp)),
                TestContext.Current.CancellationToken);

            var line = Assert.Single(await File.ReadAllLinesAsync(
                UsageLedger.GetLedgerPath(root.FullName, timestamp), TestContext.Current.CancellationToken));
            using var json = JsonDocument.Parse(line);
            var validation = LedgerSchema.Value.Evaluate(json.RootElement,
                new EvaluationOptions { OutputFormat = OutputFormat.List });
            Assert.True(validation.IsValid, validation.ToString());
            Assert.Equal(200_000, json.RootElement.GetProperty("tokens").GetProperty("cacheWriteInputTokens").GetInt64());

            // 0.1M fresh at 5.00 + 0.7M read at 0.50 + 0.2M write at 6.25 + 0.05M output at 25.00.
            Assert.Equal(3.35m, json.RootElement.GetProperty("cost").GetProperty("total").GetDecimal());

            var report = await UsageLedger.QueryAsync(root.FullName,
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(1_000_000, report.InputTokens);
            Assert.Equal(200_000, report.CacheWriteInputTokens);
            Assert.Equal(200_000, Assert.Single(report.ByModel).CacheWriteInputTokens);
            Assert.Equal(3.35m, report.EstimatedCost);
            Assert.Equal(0, report.UnderPricedRuns);
            Assert.Null(Assert.Single(report.Recent).AccountingNote);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task PreSchema4ClaudeEntriesAreNormalizedRepricedAndFlaggedAsUnderPriced()
    {
        var root = Directory.CreateTempSubdirectory("quality-studio-usage-legacy-");
        try
        {
            // The shape the 2026-09-28 sweep wrote: v3, Claude fresh input only, cache reads beside
            // it, no cache writes, and a stored cost that clamped the cache reads to the fresh input.
            var legacyLine = """
                {"runId":"quality-legacy","timestamp":"2026-09-28T14:02:00+00:00","model":"claude-opus-5","cliType":"claude","tokens":{"inputTokens":1000,"outputTokens":20000,"cachedInputTokens":400000,"reasoningOutputTokens":0,"durationMs":60000},"kind":"code","level":"file","path":"src/a.cs","reviewRunId":"review-0928","schemaVersion":3,"modelSource":"explicit","cost":{"total":0.5005,"currency":"USD","status":"resolved"}}
                """;
            var codexLine = """
                {"runId":"codex-legacy","timestamp":"2026-09-28T14:05:00+00:00","model":"gpt-5.6-luna","cliType":"codex","tokens":{"inputTokens":100000,"outputTokens":1000,"cachedInputTokens":50000,"reasoningOutputTokens":0,"durationMs":6000},"kind":"code","level":"file","path":"src/b.cs","reviewRunId":"review-0928","schemaVersion":3,"modelSource":"explicit"}
                """;
            var timestamp = new DateTimeOffset(2026, 9, 28, 14, 0, 0, TimeSpan.Zero);
            var path = UsageLedger.GetLedgerPath(root.FullName, timestamp);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, legacyLine.Trim() + "\n" + codexLine.Trim() + "\n",
                TestContext.Current.CancellationToken);

            var report = await UsageLedger.QueryAsync(root.FullName,
                cancellationToken: TestContext.Current.CancellationToken);

            var claude = Assert.Single(report.Recent, entry => entry.CliType == "claude");
            // Cache reads join the input so the history counts all input the model processed.
            Assert.Equal(401_000, claude.Tokens.InputTokens);
            Assert.Null(claude.Tokens.CacheWriteInputTokens);
            Assert.Equal(UsageLedger.UnderPricedNote, claude.AccountingNote);
            Assert.True(UsageLedger.IsUnderPriced(claude));
            // Repriced as 1k fresh at 5.00 + 400k read at 0.50 + 20k output at 25.00; still a lower
            // bound because the cache writes were never captured.
            Assert.Equal(0.705m, claude.Cost!.Total);

            var codex = Assert.Single(report.Recent, entry => entry.CliType == "codex");
            Assert.Equal(100_000, codex.Tokens.InputTokens);
            Assert.Null(codex.AccountingNote);
            Assert.False(UsageLedger.IsUnderPriced(codex));

            Assert.Equal(1, report.UnderPricedRuns);
            Assert.Equal(501_000, report.InputTokens);
            // The file itself is append-only history and stays untouched.
            Assert.Contains("\"inputTokens\":1000,", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void PricingUsageSplitsAllInputIntoFreshCacheReadAndCacheWrite()
    {
        var split = UsageLedger.ToPricingUsage(new TokenUsage(1_000, 50, 600, 0, 0, 300));
        Assert.Equal(100, split.Input);
        Assert.Equal(600, split.CacheRead);
        Assert.Equal(300, split.CacheWrite);
        Assert.Equal(50, split.Output);

        // Inconsistent counts never go negative or price more input than was recorded.
        var clamped = UsageLedger.ToPricingUsage(new TokenUsage(500, null, 400, null, 0, 400));
        Assert.Equal(0, clamped.Input);
        Assert.Equal(400, clamped.CacheRead);
        Assert.Equal(100, clamped.CacheWrite);
        Assert.Equal(0, clamped.Output);
    }
}
