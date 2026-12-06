using Manoir.HomeDocs.Contracts;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Manoir.HomeDocs.Persistence.Mongo;

// Stored shapes. They stay internal so that the contracts never carry storage concerns. Times are stored
// as Unix milliseconds: they sort and compare in queries whatever serializer the host registers.

internal sealed class AdministratorDocument
{
    public const int SingletonId = 1;

    [BsonId] public int Id { get; set; } = SingletonId;
    public string UserName { get; set; } = null!;
    public string NormalizedUserName { get; set; } = null!;
    public string PasswordHash { get; set; } = null!;
    public string? PinHash { get; set; }
    public string Language { get; set; } = "fr";
    public long Revision { get; set; } = 1;
}

/// <summary>A page and its Markdown, in one document: a write is atomic without a transaction.</summary>
internal sealed class PageDocument
{
    [BsonId] public Guid Id { get; set; }
    public string Title { get; set; } = null!;
    public string Slug { get; set; } = null!;
    public string Category { get; set; } = null!;
    public List<string> Contexts { get; set; } = [];
    public bool RequiresAuthentication { get; set; }
    public bool IsPublished { get; set; }
    public string Markdown { get; set; } = null!;
    public long Revision { get; set; }

    public ContentPage ToContract() =>
        new(Id, Title, Slug, Category, Contexts, RequiresAuthentication, IsPublished, Markdown, Revision);

    public static PageDocument From(ContentPage page) => new()
    {
        Id = page.Id,
        Title = page.Title,
        Slug = page.Slug,
        Category = page.Category,
        Contexts = [.. page.Contexts],
        RequiresAuthentication = page.RequiresAuthentication,
        IsPublished = page.IsPublished,
        Markdown = page.Markdown,
        Revision = page.Revision
    };
}

/// <summary>A former slug of a published page, kept so that old links keep working.</summary>
internal sealed class PageRedirectDocument
{
    [BsonId] public string Slug { get; set; } = null!;
    public Guid PageId { get; set; }
}

internal sealed class TreeNodeDocument
{
    [BsonId] public Guid Id { get; set; }
    public Guid? ParentNodeId { get; set; }
    public Guid PageId { get; set; }
    public bool IsLink { get; set; }
    public int Position { get; set; }
}

internal sealed class UsageContextDocument
{
    [BsonId] public string Id { get; set; } = null!;
    public string Name { get; set; } = null!;
    public Guid? RootNodeId { get; set; }
}

internal sealed class PageVersionDocument
{
    // Left out when empty so that an upsert lets the server generate it.
    [BsonId, BsonIgnoreIfDefault] public ObjectId Id { get; set; }
    public Guid PageId { get; set; }
    public long Revision { get; set; }
    public string Event { get; set; } = null!;
    public string Title { get; set; } = null!;
    public string Slug { get; set; } = null!;
    public string Category { get; set; } = null!;
    public List<string> Contexts { get; set; } = [];
    public bool RequiresAuthentication { get; set; }
    public bool IsPublished { get; set; }
    public string Markdown { get; set; } = null!;
    public long SavedAtUnixMilliseconds { get; set; }
    public long? RestoredFromRevision { get; set; }
}

/// <summary>Metadata of a media item. The bytes live in the GridFS bucket, under <see cref="FileId"/>.</summary>
internal sealed class MediaDocument
{
    [BsonId] public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public string Kind { get; set; } = null!;
    public string ContentType { get; set; } = null!;
    public long Size { get; set; }
    public string Title { get; set; } = null!;
    public string AltText { get; set; } = null!;
    public string Folder { get; set; } = null!;
    public long CreatedAtUnixMilliseconds { get; set; }
    public long Revision { get; set; }
    public ObjectId FileId { get; set; }

    public MediaItem ToContract() => new(
        Id, Name, Kind, ContentType, Size, Title, AltText, Folder,
        DateTimeOffset.FromUnixTimeMilliseconds(CreatedAtUnixMilliseconds), Revision);
}

internal sealed class ThemeColorsDocument
{
    public string Background { get; set; } = null!;
    public string Surface { get; set; } = null!;
    public string Text { get; set; } = null!;
    public string MutedText { get; set; } = null!;
    public string Accent { get; set; } = null!;
    public string AccentText { get; set; } = null!;
    public string Border { get; set; } = null!;
    public string Focus { get; set; } = null!;

    public ThemeColors ToContract() => new(Background, Surface, Text, MutedText, Accent, AccentText, Border, Focus);

    public static ThemeColorsDocument From(ThemeColors colors) => new()
    {
        Background = colors.Background,
        Surface = colors.Surface,
        Text = colors.Text,
        MutedText = colors.MutedText,
        Accent = colors.Accent,
        AccentText = colors.AccentText,
        Border = colors.Border,
        Focus = colors.Focus
    };
}

internal sealed class ThemeStyleDocument
{
    public string FontFamily { get; set; } = null!;
    public int RadiusPx { get; set; }
    public string Shadow { get; set; } = null!;
    public int IconSizePx { get; set; }

    public ThemeStyle ToContract() => new(FontFamily, RadiusPx, Shadow, IconSizePx);

    public static ThemeStyleDocument From(ThemeStyle style) => new()
    {
        FontFamily = style.FontFamily,
        RadiusPx = style.RadiusPx,
        Shadow = style.Shadow,
        IconSizePx = style.IconSizePx
    };
}

internal sealed class ThemeDocument
{
    [BsonId] public string Id { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string ColorScheme { get; set; } = null!;
    public ThemeColorsDocument Colors { get; set; } = null!;
    public ThemeStyleDocument Style { get; set; } = null!;
    public long Revision { get; set; }

    public Theme ToContract() => new(Id, Name, ColorScheme, Colors.ToContract(), Style.ToContract(), false, Revision);
}

internal sealed class ThemeSelectionDocument
{
    public string Mode { get; set; } = null!;
    public string LightThemeId { get; set; } = null!;
    public string DarkThemeId { get; set; } = null!;

    public ThemeSelection ToContract() => new(Mode, LightThemeId, DarkThemeId);

    public static ThemeSelectionDocument From(ThemeSelection selection) => new()
    {
        Mode = selection.Mode,
        LightThemeId = selection.LightThemeId,
        DarkThemeId = selection.DarkThemeId
    };
}

internal sealed class ProfileLayoutDocument
{
    public int FontSizePx { get; set; }
    public double TypeScale { get; set; }
    public double SpacingScale { get; set; }
    public int MaxColumns { get; set; }
    public string CardSize { get; set; } = null!;
    public string InteractionMode { get; set; } = null!;
    public int MinTargetPx { get; set; }
    public int ContentMaxWidthPx { get; set; }
    public bool ShowTouchActions { get; set; }
    public bool ShowPresentation { get; set; }

    public ProfileLayout ToContract() => new(
        FontSizePx, TypeScale, SpacingScale, MaxColumns, CardSize, InteractionMode,
        MinTargetPx, ContentMaxWidthPx, ShowTouchActions, ShowPresentation);

    public static ProfileLayoutDocument From(ProfileLayout layout) => new()
    {
        FontSizePx = layout.FontSizePx,
        TypeScale = layout.TypeScale,
        SpacingScale = layout.SpacingScale,
        MaxColumns = layout.MaxColumns,
        CardSize = layout.CardSize,
        InteractionMode = layout.InteractionMode,
        MinTargetPx = layout.MinTargetPx,
        ContentMaxWidthPx = layout.ContentMaxWidthPx,
        ShowTouchActions = layout.ShowTouchActions,
        ShowPresentation = layout.ShowPresentation
    };
}

internal sealed class ProfileSettingsDocument
{
    [BsonId] public string ProfileId { get; set; } = null!;
    public ThemeSelectionDocument Theme { get; set; } = null!;
    public ProfileLayoutDocument Layout { get; set; } = null!;
    public long Revision { get; set; }

    public ProfileSettings ToContract() => new(ProfileId, Theme.ToContract(), Layout.ToContract(), true, Revision);
}

internal sealed class DeviceOverrideDocument
{
    public string? Mode { get; set; }
    public string? LightThemeId { get; set; }
    public string? DarkThemeId { get; set; }
    public int? FontSizePx { get; set; }
    public double? TypeScale { get; set; }
    public double? SpacingScale { get; set; }
    public int? MaxColumns { get; set; }
    public string? CardSize { get; set; }
    public string? InteractionMode { get; set; }
    public int? MinTargetPx { get; set; }
    public int? ContentMaxWidthPx { get; set; }
    public bool? ShowTouchActions { get; set; }
    public bool? ShowPresentation { get; set; }

    public DeviceOverride ToContract() => new(
        Mode, LightThemeId, DarkThemeId, FontSizePx, TypeScale, SpacingScale, MaxColumns, CardSize,
        InteractionMode, MinTargetPx, ContentMaxWidthPx, ShowTouchActions, ShowPresentation);

    public static DeviceOverrideDocument From(DeviceOverride value) => new()
    {
        Mode = value.Mode,
        LightThemeId = value.LightThemeId,
        DarkThemeId = value.DarkThemeId,
        FontSizePx = value.FontSizePx,
        TypeScale = value.TypeScale,
        SpacingScale = value.SpacingScale,
        MaxColumns = value.MaxColumns,
        CardSize = value.CardSize,
        InteractionMode = value.InteractionMode,
        MinTargetPx = value.MinTargetPx,
        ContentMaxWidthPx = value.ContentMaxWidthPx,
        ShowTouchActions = value.ShowTouchActions,
        ShowPresentation = value.ShowPresentation
    };
}

internal sealed class DeviceDocument
{
    [BsonId] public string Id { get; set; } = null!;
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; }
    public long? LastSeenAtUnixMilliseconds { get; set; }
    public DeviceOverrideDocument Override { get; set; } = new();
    public string CustomCss { get; set; } = string.Empty;
    public long Revision { get; set; }

    public Device ToContract() => new(
        Id, Name, IsActive,
        LastSeenAtUnixMilliseconds is long seen ? DateTimeOffset.FromUnixTimeMilliseconds(seen) : null,
        Override.ToContract(), CustomCss, Revision);
}

/// <summary>Derived from a published page; rebuilt at every start.</summary>
internal sealed class SearchEntryDocument
{
    [BsonId] public Guid PageId { get; set; }
    public string Title { get; set; } = null!;
    public string Slug { get; set; } = null!;
    public string CategoryId { get; set; } = null!;
    public string CategoryLabel { get; set; } = null!;
    public string Summary { get; set; } = null!;
    public string Body { get; set; } = null!;
    public List<string> Contexts { get; set; } = [];
    public bool Locked { get; set; }
}

/// <summary>Records one-shot maintenance steps, such as the import of a former SQLite data directory.</summary>
internal sealed class MaintenanceDocument
{
    [BsonId] public string Id { get; set; } = null!;
    public long DoneAtUnixMilliseconds { get; set; }
    public string Detail { get; set; } = string.Empty;
}
