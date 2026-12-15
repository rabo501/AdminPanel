using CommunityToolkit.Mvvm.ComponentModel;

namespace AdminPanel.Models;

public sealed class WindowsUpdateScanResult
{
    public string ComputerName { get; init; } = string.Empty;
    public string Status { get; init; } = "Nieznany";
    public int UpdateCount { get; init; }
    public int SearchResultCode { get; init; }
    public string ScannedAt { get; init; } = string.Empty;
    public string WarningMessage { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
    public List<WindowsUpdateInfo> Updates { get; init; } = [];
}

public sealed partial class WindowsUpdateInfo : ObservableObject
{
    public string ComputerName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string KbArticles { get; init; } = string.Empty;
    public string Severity { get; init; } = string.Empty;
    public double SizeMb { get; init; }
    public bool IsDownloaded { get; init; }
    public string Categories { get; init; } = string.Empty;
    public string UpdateId { get; init; } = string.Empty;
    public int RevisionNumber { get; init; }

    [ObservableProperty] private bool isSelected;
}

public sealed class WindowsUpdateSelection
{
    public string UpdateId { get; init; } = string.Empty;
    public int RevisionNumber { get; init; }
    public string Title { get; init; } = string.Empty;
    public string KbArticles { get; init; } = string.Empty;
}

public sealed class WindowsUpdateInstallResult
{
    public string ComputerName { get; init; } = string.Empty;
    public string Status { get; init; } = "Nieznany";
    public bool RebootRequired { get; init; }
    public string DownloadStatus { get; init; } = "Nie rozpoczęto";
    public string InstallStatus { get; init; } = "Nie rozpoczęto";
    public string Message { get; init; } = string.Empty;
    public List<WindowsUpdateInstallItemResult> Items { get; init; } = [];
}

public sealed class WindowsUpdateInstallItemResult
{
    public string UpdateId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string KbArticles { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public int ResultCode { get; init; }
    public int HResult { get; init; }
    public bool RebootRequired { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed partial class WindowsUpdateTarget : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string DnsHostName { get; init; } = string.Empty;
    public string OperatingSystem { get; init; } = string.Empty;
    public bool Enabled { get; init; }

    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private string scanStatus = "Nie skanowano";
    [ObservableProperty] private int updateCount;
    [ObservableProperty] private string errorMessage = string.Empty;
}
