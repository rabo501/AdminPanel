using System.Collections.Specialized;
using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Tests;

public sealed class DatabaseAndServicesTests : IAsyncLifetime
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "AdminPanelTests_" + Guid.NewGuid().ToString("N"));
    private DatabaseInitializer _database = null!;
    private IConfiguration _config = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_tempDir);
        _database = new DatabaseInitializer(Path.Combine(_tempDir, "test.db"));
        await _database.InitializeAsync();
        _config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Audit:RecentEntriesLimit"] = "500"
            })
            .Build();
    }

    public Task DisposeAsync()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
        }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task AuditLogService_WritesAndReadsEntries()
    {
        var audit = new AuditLogService(_database, _config);
        await audit.WriteAsync("Test akcji", "PC-01", "Sukces", "Szczegóły testu");

        var entries = await audit.GetRecentAsync(10);
        Assert.Contains(entries, e => e.Action == "Test akcji" && e.Target == "PC-01" && e.Status == "Sukces");

        var csv = AuditLogService.BuildCsv(entries);
        Assert.Contains("\"Test akcji\"", csv);
    }

    [Fact]
    public async Task HostInventoryCacheService_SavesAndFindsWorkstationsAndServers()
    {
        var cache = new HostInventoryCacheService(_database);
        await cache.SaveWorkstationsBatchAsync(
        [
            new WorkstationInventory
            {
                ComputerName = "WS-01.corp.local",
                Status = "Online",
                CurrentUser = "jkowalski",
                MacAddresses = "00:11:22:33:44:55"
            },
            new WorkstationInventory
            {
                ComputerName = "WS-02.corp.local",
                Status = "Online",
                CurrentUser = "anowak"
            }
        ]);

        await cache.SaveServersBatchAsync(
        [
            new ServerHealthSnapshot
            {
                ComputerName = "SRV-01.corp.local",
                Status = "Online"
            }
        ]);

        var workstations = await cache.LoadWorkstationsAsync();
        var servers = await cache.LoadServersAsync();
        var sessions = await cache.FindHostsByUserAsync("jkowalski");

        Assert.Equal(2, workstations.Count);
        Assert.Single(servers);
        Assert.Single(sessions);
        Assert.Contains("WS-01.corp.local", sessions[0]);
    }

    [Fact]
    public async Task PowerShellSnippetService_ProtectsBuiltInSnippetsFromOverwrite()
    {
        var snippets = new PowerShellSnippetService(_database);
        var all = await snippets.GetAllAsync();
        var builtIn = all.First(s => s.IsBuiltIn);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            snippets.SaveAsync(new PowerShellSnippet
            {
                Name = builtIn.Name,
                Category = "Test",
                ScriptBody = "Get-Date"
            }));

        await snippets.SaveAsync(new PowerShellSnippet
        {
            Name = "Custom Test Snippet",
            Category = "Własne",
            Description = "Opis",
            ScriptBody = "Get-Process"
        });

        var refreshed = await snippets.GetAllAsync();
        var custom = Assert.Single(refreshed, s => s.Name == "Custom Test Snippet");
        Assert.False(custom.IsBuiltIn);

        await snippets.DeleteAsync(custom.Id);
    }

    [Fact]
    public async Task MaintenanceWindowService_SavesAndComputesNextOccurrence()
    {
        var audit = new AuditLogService(_database, _config);
        var service = new MaintenanceWindowService(_database, audit);

        var window = new MaintenanceWindow
        {
            Name = "Okno nocne",
            StartLocal = DateTime.Now.AddHours(2),
            DurationMinutes = 120,
            Recurrence = "Codziennie",
            IsEnabled = true
        };

        await service.SaveAsync(window);
        Assert.True(window.Id > 0);
        Assert.NotNull(window.NextOccurrence);

        var loaded = await service.GetAllAsync();
        Assert.Contains(loaded, w => w.Id == window.Id && w.Name == "Okno nocne");

        await service.DeleteAsync(window.Id);
    }

    [Fact]
    public void RangeObservableCollection_ReplaceAllEmitsSingleReset()
    {
        var collection = new RangeObservableCollection<int>([1, 2]);
        var events = new List<NotifyCollectionChangedAction>();
        collection.CollectionChanged += (_, args) => events.Add(args.Action);

        collection.ReplaceAll([10, 20, 30, 40]);

        Assert.Equal([10, 20, 30, 40], collection);
        Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Reset, events[0]);
    }

    [Fact]
    public void AdUser_CachesParsedDates()
    {
        var user = new AdUser
        {
            Name = "Jan Kowalski",
            SamAccountName = "jkowalski",
            LastLogonDate = "2026-01-15T08:30:00Z",
            AccountExpirationDate = "2027-01-15T00:00:00Z"
        };

        Assert.NotNull(user.LastLogonParsed);
        Assert.NotNull(user.AccountExpirationParsed);
    }
}
