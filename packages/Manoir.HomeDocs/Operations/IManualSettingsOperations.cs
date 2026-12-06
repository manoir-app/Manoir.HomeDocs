namespace Manoir.HomeDocs.Operations;

/// <summary>The settings of the manual itself: one set for the whole house, not one per user.</summary>
public interface IManualSettingsOperations
{
    Task<string?> GetPinHashAsync(CancellationToken cancellationToken = default);

    Task<string> GetLanguageAsync(CancellationToken cancellationToken = default);

    Task SetPinHashAsync(string? pinHash, CancellationToken cancellationToken = default);

    Task SetLanguageAsync(string language, CancellationToken cancellationToken = default);
}
