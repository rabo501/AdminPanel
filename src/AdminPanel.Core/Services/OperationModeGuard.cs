using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

/// <summary>Centralny bezpiecznik blokujący operacje zmieniające stan środowiska w trybie tylko do odczytu.</summary>
public static class OperationModeGuard
{
    public static bool IsReadOnly(IConfiguration configuration) =>
        bool.TryParse(configuration["Application:ReadOnlyMode"], out var enabled) && enabled;

    public static void EnsureWriteAllowed(IConfiguration configuration, string operation)
    {
        if (IsReadOnly(configuration))
            throw new InvalidOperationException(
                $"Tryb „Tylko do odczytu” jest aktywny. Operacja „{operation}” została zablokowana.");
    }
}
