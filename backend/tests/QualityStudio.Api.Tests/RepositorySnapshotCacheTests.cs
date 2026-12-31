using System.Text.Json.Nodes;
using AgentOrchestrator.CodeQuality;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using QualityStudio.Testing;
using Xunit;

namespace QualityStudio.Api.Tests;

[Trait("Category", "ToolBound")]
public sealed class RepositorySnapshotCacheTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(
        Path.GetTempPath(), "quality-studio-snapshot-tests", Guid.NewGuid().ToString("N"));
    private readonly string hostRoot = Path.Combine(
        Path.GetTempPath(), "quality-studio-snapshot-host-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Persisted_snapshot_restores_and_invalidates_on_registry_or_worktree_change()
    {
        var registration = Registration();
        var firstHierarchy = new RepositoryHierarchyCache();
        var firstDashboards = new ProjectDashboardService();
        var firstStore = Store(firstHierarchy, firstDashboards);
        var snapshot = firstHierarchy.Get(root);
        var dashboard = firstDashboards.Get(root, snapshot);
        await firstStore.SaveAsync(
            registration,
            snapshot,
            dashboard,
            new Dictionary<string, SensorAvailability>(),
            TestContext.Current.CancellationToken);

        var restoredHierarchy = new RepositoryHierarchyCache();
        var restoredDashboards = new ProjectDashboardService();
        var restoredStore = Store(restoredHierarchy, restoredDashboards);
        Assert.True(await restoredStore.TryRestoreAsync(
            registration, null, TestContext.Current.CancellationToken));
        Assert.True(restoredHierarchy.GetMeasured(root).CacheHit);
        Assert.True(restoredDashboards.GetMeasured(root, restoredHierarchy.Get(root)).CacheHit);

        var changedRegistration = registration with { DisplayName = "Renamed repository" };
        var registryChangedStore = Store(new RepositoryHierarchyCache(), new ProjectDashboardService());
        Assert.False(await registryChangedStore.TryRestoreAsync(
            changedRegistration, null, TestContext.Current.CancellationToken));

        await File.WriteAllTextAsync(
            Path.Combine(root, "Sample.cs"),
            "namespace Sample; public sealed class Changed;",
            TestContext.Current.CancellationToken);
        var worktreeChangedStore = Store(new RepositoryHierarchyCache(), new ProjectDashboardService());
        Assert.False(await worktreeChangedStore.TryRestoreAsync(
            registration, null, TestContext.Current.CancellationToken));

        RunGit("add", "Sample.cs");
        RunGit("commit", "--quiet", "-m", "Change fixture HEAD");
        var headChangedStore = Store(new RepositoryHierarchyCache(), new ProjectDashboardService());
        Assert.False(await headChangedStore.TryRestoreAsync(
            registration, null, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("sensorAvailability")]
    [InlineData("dashboard")]
    public async Task Incomplete_snapshot_does_not_seed_partial_caches_on_restart(string missingSection)
    {
        var token = TestContext.Current.CancellationToken;
        var hierarchy = new RepositoryHierarchyCache();
        var dashboards = new ProjectDashboardService();
        var snapshot = hierarchy.Get(root);
        await Store(hierarchy, dashboards).SaveAsync(
            Registration(), snapshot, dashboards.Get(root, snapshot), new Dictionary<string, SensorAvailability>(), token);
        var path = Path.Combine(hostRoot, ".quality-studio", "cache", "repositories", "default.json");
        var persisted = JsonNode.Parse(await File.ReadAllTextAsync(path, token))!.AsObject();
        Assert.True(persisted.Remove(missingSection));
        await File.WriteAllTextAsync(path, persisted.ToJsonString(), token);

        var restoredHierarchy = new RepositoryHierarchyCache();
        var restoredDashboards = new ProjectDashboardService();
        Assert.False(await Store(restoredHierarchy, restoredDashboards).TryRestoreAsync(Registration(), null, token));
        var rebuilt = restoredHierarchy.GetMeasured(root);
        Assert.False(rebuilt.CacheHit);
        Assert.False(restoredDashboards.GetMeasured(root, rebuilt.Snapshot).CacheHit);
    }

    [Fact]
    public async Task Corrupt_persisted_snapshot_falls_back_to_cold_rebuild()
    {
        var cachePath = Path.Combine(hostRoot, ".quality-studio", "cache", "repositories");
        Directory.CreateDirectory(cachePath);
        await File.WriteAllTextAsync(
            Path.Combine(cachePath, "default.json"),
            "{not-json",
            TestContext.Current.CancellationToken);

        var hierarchy = new RepositoryHierarchyCache();
        var dashboards = new ProjectDashboardService();
        var store = Store(hierarchy, dashboards);
        Assert.False(await store.TryRestoreAsync(
            Registration(), null, TestContext.Current.CancellationToken));
        Assert.False(hierarchy.GetMeasured(root).CacheHit);
    }

    [Fact]
    public async Task Sensor_availability_is_cached_by_repository_state_and_registry_entry()
    {
        // Zero fingerprint TTL: this test is about the invalidation rule, not about the window in
        // which one Git fingerprint is deliberately reused.
        var hierarchy = new RepositoryHierarchyCache(TimeSpan.Zero);
        var cache = new RepositorySensorAvailabilityCache(hierarchy);
        var sensor = new CountingSensor();
        var sensors = new SensorRegistry([sensor]);
        var registration = Registration() with
        {
            Sensors = [new RepositorySensorConfiguration(sensor.Id)],
        };

        var first = await cache.GetAsync(registration, sensors, TestContext.Current.CancellationToken);
        var warm = await cache.GetAsync(registration, sensors, TestContext.Current.CancellationToken);
        Assert.False(first.CacheHit);
        Assert.True(warm.CacheHit);
        Assert.Equal(1, sensor.Probes);

        var registryChanged = await cache.GetAsync(
            registration with { DisplayName = "Renamed repository" },
            sensors,
            TestContext.Current.CancellationToken);
        Assert.False(registryChanged.CacheHit);
        Assert.Equal(2, sensor.Probes);

        await File.WriteAllTextAsync(
            Path.Combine(root, "Sample.cs"),
            "namespace Sample; public sealed class Changed;",
            TestContext.Current.CancellationToken);
        var worktreeChanged = await cache.GetAsync(
            registration with { DisplayName = "Renamed repository" },
            sensors,
            TestContext.Current.CancellationToken);
        Assert.False(worktreeChanged.CacheHit);
        Assert.Equal(3, sensor.Probes);
    }

    [Fact]
    public async Task A_probe_that_throws_marks_only_its_sensor_unavailable()
    {
        var cache = new RepositorySensorAvailabilityCache(new RepositoryHierarchyCache(TimeSpan.Zero));
        var counting = new CountingSensor();
        var sensors = new SensorRegistry([new ThrowingProbeSensor(), counting]);

        var measured = await cache.GetAsync(Registration(), sensors, TestContext.Current.CancellationToken);

        var failed = measured.Availability["throwing"];
        Assert.False(failed.Available);
        Assert.Contains("Access to the path", failed.UnavailableReason, StringComparison.Ordinal);
        Assert.True(measured.Availability[counting.Id].Available);
        Assert.Equal(1, counting.Probes);
    }

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(hostRoot);
        await File.WriteAllTextAsync(
            Path.Combine(root, "Sample.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        await File.WriteAllTextAsync(
            Path.Combine(root, "Sample.cs"),
            "namespace Sample; public sealed class Initial;");
        GitTestRepository.Initialize(root);
        RunGit("add", ".");
        RunGit("commit", "--quiet", "-m", "Initial fixture");
    }

    public ValueTask DisposeAsync()
    {
        TemporaryDirectory.Delete(root);
        TemporaryDirectory.Delete(hostRoot);
        return ValueTask.CompletedTask;
    }

    private RepositoryRegistration Registration() => new(
        "default",
        "Snapshot fixture",
        root,
        null,
        InputResolver.DefaultBudgetCharacters,
        ["code", "security", "performance"],
        []);

    private RepositorySnapshotStore Store(
        RepositoryHierarchyCache hierarchy,
        ProjectDashboardService dashboards) => new(
        new TestHostEnvironment(hostRoot),
        hierarchy,
        dashboards,
        new RepositorySensorAvailabilityCache(hierarchy),
        NullLogger<RepositorySnapshotStore>.Instance);

    private void RunGit(params string[] arguments) => GitTestRepository.Run(root, arguments);

    private sealed class CountingSensor : IReviewSensor
    {
        public string Id => "counting";
        public string Version => "1.0.0";
        public IReadOnlyList<SensorScope> SupportedScopes { get; } = [SensorScope.Repository];
        public int Probes { get; private set; }

        public Task<SensorAvailability> ProbeAvailabilityAsync(CancellationToken cancellationToken = default)
        {
            Probes++;
            return Task.FromResult(new SensorAvailability(true));
        }

        public Task<SensorScanResult> RunAsync(
            SensorScanRequest request,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class ThrowingProbeSensor : IRepositoryProbedSensor
    {
        public string Id => "throwing";
        public string Version => "1.0.0";
        public IReadOnlyList<SensorScope> SupportedScopes { get; } = [SensorScope.Repository];

        public Task<SensorAvailability> ProbeAvailabilityAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The repository probe must be used.");

        public Task<SensorAvailability> ProbeAvailabilityAsync(
            string repositoryRoot,
            IReadOnlyDictionary<string, string>? configuration,
            CancellationToken cancellationToken = default) =>
            throw new UnauthorizedAccessException("Access to the path 'frontend/tsconfig.json' is denied.");

        public Task<SensorScanResult> RunAsync(
            SensorScanRequest request,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class TestHostEnvironment(string contentRoot) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "QualityStudio.Api.Tests";
        public string ContentRootPath { get; set; } = contentRoot;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
