using System.Text.Json;
using QualityStudio.Testing;

namespace AgentOrchestrator.CodeQuality.Tests;

public sealed partial class SarifSensorTests
{
    [Fact]
    public async Task RoslynFixture_MapsRuleMetadataAndDeduplicatesKnownWarning()
    {
        var root = CreateRepository("src/Calculator.cs");
        try
        {
            await using var fixture = File.OpenRead(Fixture("roslyn.sarif.json"));

            var finding = Assert.Single(await SarifSensor.ParseAsync(
                fixture, root, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal("CA1822", finding.RuleId);
            Assert.Equal(FindingSeverity.Medium, finding.Severity);
            Assert.Equal("Mark members as static", finding.Title);
            Assert.Equal("Sample.Calculator.Calculate", Assert.Single(finding.Locations).SymbolId);
            Assert.Equal(FindingSourceKind.Deterministic, finding.Source!.Kind);
            Assert.Equal("Microsoft.CodeAnalysis", finding.Source.Producer);
            Assert.Equal("4.14.0", finding.Source.ProducerVersion);
            using var evidence = JsonDocument.Parse(finding.Evidence!);
            Assert.Equal("Performance",
                evidence.RootElement.GetProperty("rule").GetProperty("properties")
                    .GetProperty("category").GetString());
        }
        finally
        {
            TemporaryDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task EslintFixture_MapsNestedLocationsAndRuleMessage()
    {
        var root = CreateRepository("frontend/src/app.ts", "frontend/src/service.ts");
        try
        {
            await using var fixture = File.OpenRead(Fixture("eslint.sarif.json"));

            var finding = Assert.Single(await SarifSensor.ParseAsync(
                fixture, root, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal("@typescript-eslint/no-floating-promises", finding.RuleId);
            Assert.Equal(FindingSeverity.High, finding.Severity);
            Assert.Equal("Promises must be awaited: loadData().", finding.Description);
            Assert.Equal(3, finding.Locations.Count);
            Assert.Contains(finding.Locations,
                location => location.Path == "frontend/src/service.ts" &&
                            location.Range!.Start.Line == 12);
            Assert.Equal("ESLint", finding.Source!.Producer);
        }
        finally
        {
            TemporaryDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task MissingAnalyzer_IsAnExplicitUnavailableResult()
    {
        var root = CreateRepository("src/a.ts");
        try
        {
            var catalog = new AnalyzerProfileCatalog(
            [
                new AnalyzerProfile("missing", "sarif", "missing-analyzer --sarif {reportPath}"),
            ]);

            var result = await new SarifSensor(new MissingCommandRunner(), catalog).RunAsync(
                new SensorScanRequest(root, Configuration: new Dictionary<string, string>
                {
                    ["profile"] = "missing",
                    ["reportPath"] = ".quality/analyzers/missing.sarif",
                }),
                TestContext.Current.CancellationToken);

            Assert.False(result.Available);
            Assert.Contains("unavailable", result.UnavailableReason, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(result.Findings);
        }
        finally
        {
            TemporaryDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task RoslynSensor_ReportsKnownWarningExactlyOnceWithAnalyzerSource()
    {
        var root = CreateRepository("src/Calculator.cs");
        try
        {
            var report = Path.Combine(root, ".quality", "analyzers", "roslyn.sarif");
            Directory.CreateDirectory(Path.GetDirectoryName(report)!);
            File.Copy(Fixture("roslyn.sarif.json"), report);

            var result = await new RoslynAnalyzerSensor().RunAsync(
                new SensorScanRequest(root, Configuration: new Dictionary<string, string>
                {
                    ["reportPath"] = ".quality/analyzers/roslyn.sarif",
                }),
                TestContext.Current.CancellationToken);

            Assert.True(result.Available);
            var finding = Assert.Single(result.Findings);
            Assert.Equal("CA1822", finding.RuleId);
            Assert.Equal("roslyn", finding.Source!.SensorId);
            Assert.Equal("Microsoft.CodeAnalysis", finding.Source.Producer);
        }
        finally
        {
            TemporaryDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task EslintSensor_runs_configured_local_command_and_maps_its_report()
    {
        var root = CreateRepository(
            "frontend/src/app.ts",
            "frontend/eslint.config.mjs",
            "frontend/node_modules/eslint/bin/eslint.js",
            "frontend/node_modules/@microsoft/eslint-formatter-sarif/sarif.js");
        try
        {
            var sensor = new EslintAnalyzerSensor(new SarifWritingRunner(Fixture("eslint.sarif.json")));

            var result = await sensor.RunAsync(
                new SensorScanRequest(root, Configuration: new Dictionary<string, string>
                {
                    ["profile"] = "eslint-frontend-sarif",
                    ["reportPath"] = ".quality/preflight/eslint.sarif",
                }),
                TestContext.Current.CancellationToken);

            Assert.True(result.Available);
            var finding = Assert.Single(result.Findings);
            Assert.Equal("@typescript-eslint/no-floating-promises", finding.RuleId);
            Assert.Equal("eslint", finding.Source!.SensorId);
            Assert.Equal(FindingSourceKind.Deterministic, finding.Source.Kind);
        }
        finally
        {
            TemporaryDirectory.Delete(root);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Concurrent_scans_read_their_own_report_when_the_output_path_is_shared(bool cancelFirst)
    {
        var root = CreateRepository("src/Sample.cs");
        try
        {
            var token = TestContext.Current.CancellationToken;
            var request = new SensorScanRequest(root, Configuration: new Dictionary<string, string>
            {
                ["profile"] = "fixture",
                ["reportPath"] = "fixture.sarif",
            });
            var profiles = new AnalyzerProfileCatalog([new AnalyzerProfile("fixture", "sarif", "scan {reportPath}")]);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var firstRun = CancellationTokenSource.CreateLinkedTokenSource(token);
            var first = new SarifSensor(new ReportRunner("first", release.Task), profiles).RunAsync(request, firstRun.Token);
            var second = new SarifSensor(new ReportRunner("second", Task.CompletedTask), profiles).RunAsync(request, token);
            if (cancelFirst)
            {
                await firstRun.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            }
            else
            {
                release.SetResult();
                Assert.Equal("first", Assert.Single((await first).Findings).RuleId);
            }
            Assert.Equal("second", Assert.Single((await second).Findings).RuleId);
        }
        finally
        {
            TemporaryDirectory.Delete(root);
        }
    }

    [Fact]
    public void TypeScriptOutput_MapsOneDiagnosticWithRuleAndSource()
    {
        var root = CreateRepository("frontend/src/app.ts");
        try
        {
            var output = """
                frontend/src/app.ts(7,11): error TS2322: Type 'string' is not assignable to type 'number'.
                frontend/src/app.ts(7,11): error TS2322: Type 'string' is not assignable to type 'number'.
                """;

            var finding = Assert.Single(TypeScriptAnalyzerSensor.Parse(output, root));

            Assert.Equal("TS2322", finding.RuleId);
            Assert.Equal("frontend/src/app.ts", Assert.Single(finding.Locations).Path);
            Assert.Equal("tsc", finding.Source!.SensorId);
            Assert.Equal(FindingSourceKind.Deterministic, finding.Source.Kind);
        }
        finally
        {
            TemporaryDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task TypeScriptSensor_CapturesConfiguredNoEmitReport()
    {
        var root = CreateRepository("frontend/src/app.ts", "frontend/node_modules/typescript/bin/tsc");
        File.WriteAllText(Path.Combine(root, "frontend", "tsconfig.json"), """{ "include": ["src"] }""");
        try
        {
            var sensor = new TypeScriptAnalyzerSensor(new RecordedRunner(
                2,
                "src/app.ts(7,11): error TS2322: Type 'string' is not assignable to type 'number'.\n"));

            var result = await sensor.RunAsync(
                new SensorScanRequest(root, Configuration: new Dictionary<string, string>
                {
                    ["profile"] = "tsc-noemit",
                    ["reportPath"] = ".quality/analyzers/tsc.txt",
                    ["workingDirectory"] = "frontend",
                    ["producerVersion"] = "5.9.2",
                }),
                TestContext.Current.CancellationToken);

            Assert.True(result.Available);
            Assert.Equal("TS2322", Assert.Single(result.Findings).RuleId);
            Assert.True(File.Exists(Path.Combine(root, ".quality", "analyzers", "tsc.txt")));
            Assert.Equal("5.9.2", result.Provenance.ToolVersions["typescript"]);
        }
        finally
        {
            TemporaryDirectory.Delete(root);
        }
    }

    private static string Fixture(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "sarif", name);

    private static string CreateRepository(params string[] paths)
    {
        var root = Directory.CreateTempSubdirectory("quality-studio-sarif-").FullName;
        foreach (var path in paths)
        {
            var absolute = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
            File.WriteAllText(absolute, string.Empty);
        }
        return root;
    }

    private sealed class ReportRunner(string rule, Task completion) : ISensorCommandRunner
    {
        public async Task<SensorCommandResult> RunAsync(
            string executable, IReadOnlyList<string> arguments, string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            File.WriteAllText(Assert.Single(arguments), SarifDocument(
                $$"""{"results":[{"ruleId":"{{rule}}","message":{"text":"A finding"} }]}"""));
            await completion.WaitAsync(cancellationToken);
            return new SensorCommandResult(0, "", "");
        }
    }

    private sealed class MissingCommandRunner : ISensorCommandRunner
    {
        public Task<SensorCommandResult> RunAsync(
            string executable,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            CancellationToken cancellationToken = default) =>
            throw new SecurityScannerUnavailableException("executable was not found");
    }

    private sealed class RecordedRunner(int exitCode, string output) : ISensorCommandRunner
    {
        public Task<SensorCommandResult> RunAsync(
            string executable,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SensorCommandResult(exitCode, output, string.Empty));
    }

    private sealed class SarifWritingRunner(string fixturePath) : ISensorCommandRunner
    {
        public Task<SensorCommandResult> RunAsync(
            string executable,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            var outputIndex = arguments.ToList().IndexOf("--output-file");
            Assert.True(outputIndex >= 0);
            var reportPath = arguments[outputIndex + 1];
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            File.Copy(fixturePath, reportPath, overwrite: true);
            return Task.FromResult(new SensorCommandResult(1, string.Empty, string.Empty));
        }
    }
}
