using System.Text.RegularExpressions;
using Manoir.HomeDocs.Operations;

namespace Manoir.HomeDocs.Logic;

public enum ManualSettingsChangeResult
{
    Updated,
    InvalidInput
}

public sealed record ManualSettings(bool PinConfigured, string Language);

/// <summary>
/// The settings of the manual: the admin language and the PIN of the public reader. Who may change them is
/// decided by the host (a Manoir user with access to the home-docs zone), not here.
/// </summary>
public sealed class ManualSettingsLogic(IManualSettingsOperations settings, IPasswordOperations passwords)
{
    private static readonly Regex PinPattern = new("\\A[0-9]{6}\\z", RegexOptions.CultureInvariant);

    public async Task<ManualSettings> GetAsync(CancellationToken cancellationToken = default) =>
        new(await settings.GetPinHashAsync(cancellationToken) is not null, await settings.GetLanguageAsync(cancellationToken));

    /// <summary>Sets the PIN, or removes it when <paramref name="pin"/> is null.</summary>
    public async Task<ManualSettingsChangeResult> UpdatePinAsync(string? pin, CancellationToken cancellationToken = default)
    {
        if (pin is not null && !PinPattern.IsMatch(pin)) return ManualSettingsChangeResult.InvalidInput;
        await settings.SetPinHashAsync(pin is null ? null : passwords.Hash(pin), cancellationToken);
        return ManualSettingsChangeResult.Updated;
    }

    public async Task<bool> VerifyPinAsync(string? pin, CancellationToken cancellationToken = default)
    {
        if (pin is null || !PinPattern.IsMatch(pin)) return false;
        var pinHash = await settings.GetPinHashAsync(cancellationToken);
        return pinHash is not null && passwords.Verify(pinHash, pin);
    }

    public async Task<ManualSettingsChangeResult> UpdateLanguageAsync(string? language, CancellationToken cancellationToken = default)
    {
        if (language is not ("fr" or "en")) return ManualSettingsChangeResult.InvalidInput;
        await settings.SetLanguageAsync(language, cancellationToken);
        return ManualSettingsChangeResult.Updated;
    }
}
