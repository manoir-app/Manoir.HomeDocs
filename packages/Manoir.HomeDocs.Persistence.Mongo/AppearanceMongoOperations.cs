using Manoir.HomeDocs.Contracts;
using Manoir.HomeDocs.Operations;
using MongoDB.Driver;

namespace Manoir.HomeDocs.Persistence.Mongo;

internal sealed class ThemeMongoOperations(HomeDocsMongoStore store) : IThemeOperations
{
    public async Task<IReadOnlyList<Theme>> ListAsync(CancellationToken cancellationToken = default) =>
        (await store.Themes.Find(FilterDefinition<ThemeDocument>.Empty).ToListAsync(cancellationToken))
            .OrderBy(item => item.Id, StringComparer.Ordinal)
            .Select(item => item.ToContract())
            .ToList();

    public async Task<Theme?> FindAsync(string id, CancellationToken cancellationToken = default) =>
        (await store.Themes.Find(item => item.Id == id).SingleOrDefaultAsync(cancellationToken))?.ToContract();

    public async Task<AppearanceWriteResult> SaveAsync(Theme theme, bool isNew, CancellationToken cancellationToken = default)
    {
        var document = new ThemeDocument
        {
            Id = theme.Id,
            Name = theme.Name,
            ColorScheme = theme.ColorScheme,
            Colors = ThemeColorsDocument.From(theme.Colors),
            Style = ThemeStyleDocument.From(theme.Style),
            Revision = isNew ? 1 : checked(theme.Revision + 1)
        };
        if (isNew)
        {
            try
            {
                await store.Themes.InsertOneAsync(document, cancellationToken: cancellationToken);
                return AppearanceWriteResult.Success;
            }
            catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                return AppearanceWriteResult.Conflict;
            }
        }

        var result = await store.Themes.ReplaceOneAsync(
            item => item.Id == theme.Id && item.Revision == theme.Revision, document, cancellationToken: cancellationToken);
        if (result.MatchedCount == 1) return AppearanceWriteResult.Success;
        return await store.Themes.Find(item => item.Id == theme.Id).AnyAsync(cancellationToken)
            ? AppearanceWriteResult.Conflict
            : AppearanceWriteResult.NotFound;
    }

    public async Task<AppearanceWriteResult> DeleteAsync(string id, long revision, CancellationToken cancellationToken = default)
    {
        var result = await store.Themes.DeleteOneAsync(item => item.Id == id && item.Revision == revision, cancellationToken);
        if (result.DeletedCount == 1) return AppearanceWriteResult.Success;
        return await store.Themes.Find(item => item.Id == id).AnyAsync(cancellationToken)
            ? AppearanceWriteResult.Conflict
            : AppearanceWriteResult.NotFound;
    }
}

internal sealed class ProfileSettingsMongoOperations(HomeDocsMongoStore store) : IProfileSettingsOperations
{
    public async Task<IReadOnlyList<ProfileSettings>> ListAsync(CancellationToken cancellationToken = default) =>
        (await store.ProfileSettings.Find(FilterDefinition<ProfileSettingsDocument>.Empty).ToListAsync(cancellationToken))
            .OrderBy(item => item.ProfileId, StringComparer.Ordinal)
            .Select(item => item.ToContract())
            .ToList();

    public async Task<AppearanceWriteResult> SaveAsync(ProfileSettings settings, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var document = new ProfileSettingsDocument
        {
            ProfileId = settings.ProfileId,
            Theme = ThemeSelectionDocument.From(settings.Theme),
            Layout = ProfileLayoutDocument.From(settings.Layout),
            Revision = checked(expectedRevision + 1)
        };
        if (expectedRevision == 0)
        {
            try
            {
                await store.ProfileSettings.InsertOneAsync(document, cancellationToken: cancellationToken);
                return AppearanceWriteResult.Success;
            }
            catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                return AppearanceWriteResult.Conflict;
            }
        }

        var result = await store.ProfileSettings.ReplaceOneAsync(
            item => item.ProfileId == settings.ProfileId && item.Revision == expectedRevision, document,
            cancellationToken: cancellationToken);
        return result.MatchedCount == 1 ? AppearanceWriteResult.Success : AppearanceWriteResult.Conflict;
    }

    public async Task<AppearanceWriteResult> ResetAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await store.ProfileSettings.DeleteOneAsync(item => item.ProfileId == profileId, cancellationToken);
        return AppearanceWriteResult.Success;
    }
}

internal sealed class DeviceMongoOperations(HomeDocsMongoStore store) : IDeviceOperations
{
    public async Task<IReadOnlyList<Device>> ListAsync(CancellationToken cancellationToken = default) =>
        (await store.Devices.Find(FilterDefinition<DeviceDocument>.Empty).ToListAsync(cancellationToken))
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .Select(item => item.ToContract())
            .ToList();

    public async Task<Device?> FindAsync(string id, CancellationToken cancellationToken = default) =>
        (await store.Devices.Find(item => item.Id == id).SingleOrDefaultAsync(cancellationToken))?.ToContract();

    public async Task<AppearanceWriteResult> SaveAsync(Device device, bool isNew, CancellationToken cancellationToken = default)
    {
        if (isNew)
        {
            try
            {
                await store.Devices.InsertOneAsync(new DeviceDocument
                {
                    Id = device.Id,
                    Name = device.Name,
                    IsActive = device.IsActive,
                    Override = DeviceOverrideDocument.From(device.Override),
                    CustomCss = device.CustomCss,
                    Revision = 1
                }, cancellationToken: cancellationToken);
                return AppearanceWriteResult.Success;
            }
            catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                return AppearanceWriteResult.Conflict;
            }
        }

        // An update, not a replacement: the last connection time is kept.
        var result = await store.Devices.UpdateOneAsync(
            item => item.Id == device.Id && item.Revision == device.Revision,
            Builders<DeviceDocument>.Update
                .Set(item => item.Name, device.Name)
                .Set(item => item.IsActive, device.IsActive)
                .Set(item => item.Override, DeviceOverrideDocument.From(device.Override))
                .Set(item => item.CustomCss, device.CustomCss)
                .Set(item => item.Revision, checked(device.Revision + 1)),
            cancellationToken: cancellationToken);
        if (result.MatchedCount == 1) return AppearanceWriteResult.Success;
        return await store.Devices.Find(item => item.Id == device.Id).AnyAsync(cancellationToken)
            ? AppearanceWriteResult.Conflict
            : AppearanceWriteResult.NotFound;
    }

    public async Task<AppearanceWriteResult> DeleteAsync(string id, long revision, CancellationToken cancellationToken = default)
    {
        var result = await store.Devices.DeleteOneAsync(item => item.Id == id && item.Revision == revision, cancellationToken);
        if (result.DeletedCount == 1) return AppearanceWriteResult.Success;
        return await store.Devices.Find(item => item.Id == id).AnyAsync(cancellationToken)
            ? AppearanceWriteResult.Conflict
            : AppearanceWriteResult.NotFound;
    }

    public async Task TouchAsync(string id, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        // Only a timestamp, written at most once a minute: a screen refreshing every second must not hammer the database.
        var nowMilliseconds = now.ToUnixTimeMilliseconds();
        var threshold = now.AddMinutes(-1).ToUnixTimeMilliseconds();
        var filter = Builders<DeviceDocument>.Filter.Eq(item => item.Id, id) &
            (Builders<DeviceDocument>.Filter.Eq(item => item.LastSeenAtUnixMilliseconds, null) |
             Builders<DeviceDocument>.Filter.Lt(item => item.LastSeenAtUnixMilliseconds, threshold));
        try
        {
            await store.Devices.UpdateOneAsync(filter,
                Builders<DeviceDocument>.Update.Set(item => item.LastSeenAtUnixMilliseconds, nowMilliseconds),
                cancellationToken: cancellationToken);
        }
        catch (MongoException)
        {
            // Best effort: the appearance must be served even when this write fails.
        }
    }
}
