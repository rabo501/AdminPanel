using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AdminPanel.Models;

namespace AdminPanel.Services;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(WorkstationInventory))]
[JsonSerializable(typeof(List<WorkstationInventory>))]
[JsonSerializable(typeof(WorkstationDiagnosticsResult))]
[JsonSerializable(typeof(WorkstationActionResult))]
[JsonSerializable(typeof(WorkstationMonitoringResult))]
[JsonSerializable(typeof(List<WorkstationMonitoringResult>))]
[JsonSerializable(typeof(ServerHealthSnapshot))]
[JsonSerializable(typeof(DomainControllerHealthInfo))]
[JsonSerializable(typeof(List<DomainControllerHealthInfo>))]
[JsonSerializable(typeof(AdDirectorySnapshot))]
[JsonSerializable(typeof(ComputerRecoveryInfo))]
[JsonSerializable(typeof(AdUserDirectorySnapshot))]
[JsonSerializable(typeof(AdUserOffboardingResult))]
[JsonSerializable(typeof(AdGroupSearchResult))]
[JsonSerializable(typeof(AdGroupMembersResult))]
[JsonSerializable(typeof(WindowsUpdateInstallResult))]
[JsonSerializable(typeof(GpoInventorySnapshot))]
[JsonSerializable(typeof(SecurityAuditSnapshot))]
[JsonSerializable(typeof(LapsStatusSnapshot))]
[JsonSerializable(typeof(LapsPasswordResult))]
[JsonSerializable(typeof(DiskCleanupExecutionResult))]
internal partial class AdminPanelJsonContext : JsonSerializerContext
{
}

public static class AdminPanelJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        TypeInfoResolver = JsonTypeInfoResolver.Combine(
            AdminPanelJsonContext.Default,
            new DefaultJsonTypeInfoResolver())
    };
}
