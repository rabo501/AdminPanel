using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace AdminPanel.Services;

/// <summary>Wspólne reguły walidacji wejścia, bezpiecznego eksportu CSV, parsowania DN i połączeń SQLite.</summary>
public static class InputValidation
{
    public static readonly Regex SafeComputerNameRegex = new(
        @"^[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static readonly Regex SafeSamAccountNameRegex = new(
        @"^[a-zA-Z0-9._-]{1,20}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static readonly Regex SafeWingetIdRegex = new(
        @"^[a-zA-Z0-9][a-zA-Z0-9._-]{0,127}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SafeDomainControllerRegex = new(
        @"^[a-zA-Z0-9][a-zA-Z0-9.:-]{0,252}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string ValidateComputerName(string? value, string paramName = "computerName")
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Nazwa komputera nie może być pusta.", paramName);

        var trimmed = value.Trim();
        if (!SafeComputerNameRegex.IsMatch(trimmed))
            throw new ArgumentException($"Nieprawidłowa nazwa komputera: {trimmed}", paramName);

        return trimmed;
    }

    public static string ValidateSamAccountName(string? value, string paramName = "samAccountName")
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Login użytkownika nie może być pusty.", paramName);

        var trimmed = value.Trim();
        if (!SafeSamAccountNameRegex.IsMatch(trimmed))
            throw new ArgumentException("Login musi mieć 1–20 znaków: litery, cyfry, kropka, podkreślenie lub łącznik.", paramName);

        return trimmed;
    }

    public static string ValidateOptionalDomainController(string? value, string paramName = "domainController")
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var trimmed = value.Trim();
        if (!SafeDomainControllerRegex.IsMatch(trimmed))
            throw new ArgumentException($"Nieprawidłowa nazwa kontrolera domeny: {trimmed}", paramName);

        return trimmed;
    }

    public static string ValidateDistinguishedName(string? value, string paramName, bool requireOuPrefix = false)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Identyfikator DN nie może być pusty.", paramName);

        var trimmed = value.Trim();
        if (ContainsControlChars(trimmed))
            throw new ArgumentException("Identyfikator DN zawiera niedozwolone znaki sterujące.", paramName);

        if (requireOuPrefix && !trimmed.StartsWith("OU=", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Ścieżka OU musi zaczynać się od „OU=”.", paramName);

        if (!trimmed.Contains('=', StringComparison.Ordinal))
            throw new ArgumentException("Nieprawidłowy format DistinguishedName.", paramName);

        return trimmed;
    }

    public static string ValidateOptionalDistinguishedName(string? value, string paramName, bool requireOuPrefix = false)
        => string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : ValidateDistinguishedName(value, paramName, requireOuPrefix);

    public static string ValidateServiceName(string? value, string paramName = "serviceName")
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Nazwa usługi nie może być pusta.", paramName);

        var trimmed = value.Trim();
        if (trimmed.Length > 256 || ContainsControlChars(trimmed) ||
            trimmed.IndexOfAny(['"', '\'', ';', '|', '&', '`', '$', '<', '>']) >= 0)
            throw new ArgumentException("Nazwa usługi zawiera niedozwolone znaki.", paramName);

        return trimmed;
    }

    public static string ValidateSingleLineText(string? value, int maxLength, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var trimmed = value.Trim();
        if (trimmed.IndexOfAny(['\r', '\n', '\0']) >= 0)
            throw new ArgumentException("Tekst nie może zawierać znaków nowej linii ani znaków sterujących.", paramName);

        if (trimmed.Length > maxLength)
            throw new ArgumentException($"Tekst przekracza maksymalną długość {maxLength} znaków.", paramName);

        return trimmed;
    }

    public static string ValidateRemoteDesktopClientPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "mstsc.exe";

        var trimmed = value.Trim();
        if (ContainsControlChars(trimmed) || trimmed.Contains("://", StringComparison.Ordinal))
            throw new ArgumentException("Ścieżka klienta RDP zawiera niedozwolone znaki lub schemat URL.");

        if (string.Equals(trimmed, "mstsc.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "mstsc", StringComparison.OrdinalIgnoreCase))
            return "mstsc.exe";

        if (!Path.IsPathFullyQualified(trimmed) || !trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Ścieżka klienta RDP musi wskazywać „mstsc.exe” lub pełną ścieżkę do pliku .exe.");

        return Path.GetFullPath(trimmed);
    }

    public static string ResolveRemoteDesktopExecutable(string? configuredPath)
    {
        var validated = ValidateRemoteDesktopClientPath(configuredPath);
        if (string.Equals(validated, "mstsc.exe", StringComparison.OrdinalIgnoreCase))
            return ResolveSystemExecutable("mstsc.exe");

        if (!File.Exists(validated))
            throw new FileNotFoundException($"Nie znaleziono klienta RDP pod ścieżką: {validated}", validated);

        return validated;
    }

    public static string ResolveSystemExecutable(string executableName)
    {
        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var candidates = new List<string>();
        if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess)
            candidates.Add(Path.Combine(windowsDirectory, "Sysnative", executableName));
        candidates.Add(Path.Combine(systemDirectory, executableName));
        candidates.Add(Path.Combine(windowsDirectory, "System32", executableName));

        var resolved = candidates.Distinct(StringComparer.OrdinalIgnoreCase).FirstOrDefault(File.Exists);
        if (resolved is null)
            throw new FileNotFoundException($"Nie znaleziono pliku systemowego {executableName}.", candidates.FirstOrDefault() ?? executableName);

        return resolved;
    }

    public static bool ContainsControlChars(string value)
    {
        foreach (var c in value)
        {
            if (char.IsControl(c))
                return true;
        }
        return false;
    }

    /// <summary>Koduje komórkę CSV zgodnie z RFC 4180 i neutralizuje wstrzykiwanie formuł arkuszy kalkulacyjnych.</summary>
    public static string CsvEscape(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0)
        {
            var trimmedStart = text.TrimStart(' ');
            if (text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ||
                (trimmedStart.Length > 0 && trimmedStart[0] is '=' or '+' or '-' or '@'))
            {
                text = "'" + text;
            }
        }
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>Zwraca nadrzędny DistinguishedName (po pierwszym nieeskejpowanym przecinku RFC 4514).</summary>
    public static string GetParentDistinguishedName(string? distinguishedName)
    {
        if (string.IsNullOrWhiteSpace(distinguishedName))
            return string.Empty;

        var escaped = false;
        for (var i = 0; i < distinguishedName.Length; i++)
        {
            var ch = distinguishedName[i];
            if (escaped)
            {
                escaped = false;
                continue;
            }
            if (ch == '\\')
            {
                escaped = true;
                continue;
            }
            if (ch == ',')
                return distinguishedName[(i + 1)..].Trim();
        }

        return string.Empty;
    }

    /// <summary>Wyodrębnia czytelne nazwy OU z DistinguishedName z obsługą znaków ucieczki \, w nazwach RDN.</summary>
    public static string ExtractOuPathDisplay(string? distinguishedName)
    {
        if (string.IsNullOrWhiteSpace(distinguishedName))
            return string.Empty;

        var parts = SplitDistinguishedName(distinguishedName);
        return string.Join(",", parts.Where(p => p.StartsWith("OU=", StringComparison.OrdinalIgnoreCase)));
    }

    public static List<string> SplitDistinguishedName(string distinguishedName)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var escaped = false;

        foreach (var ch in distinguishedName)
        {
            if (escaped)
            {
                current.Append(ch);
                escaped = false;
                continue;
            }

            if (ch == '\\')
            {
                current.Append(ch);
                escaped = true;
                continue;
            }

            if (ch == ',')
            {
                result.Add(current.ToString().Trim());
                current.Clear();
                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
            result.Add(current.ToString().Trim());

        return result;
    }

    public static SqliteConnection CreateSqliteConnection(
        string databasePath,
        SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = mode,
            Cache = SqliteCacheMode.Default,
            DefaultTimeout = 15
        };
        return new SqliteConnection(builder.ToString());
    }

    public static async Task<SqliteConnection> OpenSqliteConnectionAsync(
        string databasePath,
        SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate,
        CancellationToken cancellationToken = default)
    {
        var connection = CreateSqliteConnection(databasePath, mode);
        await connection.OpenAsync(cancellationToken);

        await using var pragma = connection.CreateCommand();
        pragma.CommandText = """
            PRAGMA busy_timeout = 5000;
            PRAGMA synchronous = NORMAL;
            PRAGMA foreign_keys = ON;
            """;
        await pragma.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }
}
