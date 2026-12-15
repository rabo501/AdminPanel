using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AdminPanel.Models;

public sealed partial class DiskCleanupArea : ObservableObject
{
    [JsonPropertyName("Id")] public string Id { get; set; } = "";
    [JsonPropertyName("Name")] public string Name { get; set; } = "";
    [JsonPropertyName("Bytes")] public long Bytes { get; set; }
    [ObservableProperty] private bool isSelected;
    public string SizeDisplay => Bytes <= 0
        ? "—"
        : Bytes >= 1024L * 1024 * 1024
            ? $"{Bytes / 1024d / 1024d / 1024d:N2} GB"
            : $"{Bytes / 1024d / 1024d:N1} MB";
}

public sealed class DiskCleanupDriver
{
    [JsonPropertyName("PublishedName")] public string PublishedName { get; set; } = "";
    [JsonPropertyName("OriginalName")] public string OriginalName { get; set; } = "";
    [JsonPropertyName("Provider")] public string Provider { get; set; } = "";
    [JsonPropertyName("ClassName")] public string ClassName { get; set; } = "";
    [JsonPropertyName("Version")] public string Version { get; set; } = "";
    [JsonPropertyName("Date")] public string Date { get; set; } = "";
    [JsonPropertyName("BootCritical")] public bool BootCritical { get; set; }
    [JsonPropertyName("Inbox")] public bool Inbox { get; set; }
    [JsonPropertyName("Candidate")] public bool Candidate { get; set; }
    [JsonPropertyName("Status")] public string Status { get; set; } = "";
}

public sealed class DiskCleanupScanResult
{
    [JsonPropertyName("ComputerName")] public string ComputerName { get; set; } = "";
    [JsonPropertyName("Drive")] public string Drive { get; set; } = "C:";
    [JsonPropertyName("TotalBytes")] public long TotalBytes { get; set; }
    [JsonPropertyName("FreeBytes")] public long FreeBytes { get; set; }
    [JsonPropertyName("Areas")] public List<DiskCleanupArea> Areas { get; set; } = [];
    [JsonPropertyName("Drivers")] public List<DiskCleanupDriver> Drivers { get; set; } = [];
    [JsonPropertyName("DriverCandidates")] public List<DiskCleanupDriver> DriverCandidates { get; set; } = [];
    [JsonPropertyName("Success")] public bool Success { get; set; } = true;
    [JsonPropertyName("Message")] public string? Message { get; set; }
}

public sealed class DiskCleanupAreaResult
{
    [JsonPropertyName("Id")] public string Id { get; set; } = "";
    [JsonPropertyName("Name")] public string Name { get; set; } = "";
    [JsonPropertyName("FreedBytes")] public long FreedBytes { get; set; }
    [JsonPropertyName("Message")] public string Message { get; set; } = "";
}

public sealed class DiskCleanupExecutionResult
{
    [JsonPropertyName("ComputerName")] public string ComputerName { get; set; } = "";
    [JsonPropertyName("Success")] public bool Success { get; set; }
    [JsonPropertyName("Message")] public string? Message { get; set; }
    [JsonPropertyName("Results")] public List<DiskCleanupAreaResult> Results { get; set; } = [];
}
