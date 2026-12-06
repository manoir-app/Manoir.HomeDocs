using MaNoir.Core.Contracts.Models.Authorization;
using MaNoir.Core.Contracts.Models.Contributions;

namespace Manoir.HomeDocs.Api.Plugin;

/// <summary>
/// What HomeDocs declares to the Core: its administration pages, in the "home" domain, so that they appear in the
/// shared "Maison" menu next to the other modules of that domain.
/// </summary>
public static class HomeDocsPluginDescriptorProvider
{
    public const string PluginId = "home-docs";
    public const string RepositoryUrl = "https://github.com/manoir-app/Manoir.HomeDocs";
    public const string AdminUiAccessZoneId = "home-docs.admin-ui";
    public const string HomeDomain = "home";

    public static PluginDescriptor Create(string? version)
    {
        var resolvedVersion = string.IsNullOrWhiteSpace(version) ? "0.0.0" : version;

        return new PluginDescriptor
        {
            Id = PluginId,
            Label = "Home manual",
            Version = resolvedVersion,
            Description = "The manual of the house: guides and instructions for the people who live in it.",
            Publisher = "MaNoir",
            RepositoryUrl = RepositoryUrl,
            DependencyRepositoryUrls = [],
            AccessZones =
            [
                new AccessZoneDefinition
                {
                    Id = AdminUiAccessZoneId,
                    Label = "Home manual administration",
                    Description = "Access to the home manual administration pages."
                }
            ],
            // Keep in sync with catalog.contributions in manoir.plugin.yaml and with localPages in ui/admin/src/AdminShell.tsx.
            Contributions =
            [
                new ContributionDefinition
                {
                    Id = "home-docs.admin.pages",
                    Kind = ContributionKind.AdminUiPage,
                    Label = "Home manual",
                    Description = "Home manual administration pages.",
                    CanCreateInstances = false,
                    CanInstallMultipleTimes = false,
                    Tags = ["home-docs"],
                    AdminUi = new AdminUiContributionDefinitionData
                    {
                        Domains = [HomeDomain],
                        AccessZoneId = AdminUiAccessZoneId,
                        RequiredAccessLevel = AccessLevel.Contribute,
                        Pages =
                        [
                            Page("Pages", "/admin/pages", "Pages", "Pages"),
                            Page("Tree", "/admin/tree", "Tree", "Arborescence"),
                            Page("Contexts", "/admin/contexts", "Contexts", "Contextes"),
                            Page("Media", "/admin/media", "Media", "Medias"),
                            Page("Appearance", "/admin/appearance", "Appearance", "Apparence"),
                            Page("Settings", "/admin/settings/preferences", "Settings", "Reglages"),
                        ]
                    }
                }
            ],
        };
    }

    private static AdminUiPageDefinition Page(string name, string relativePath, string labelEn, string labelFr) =>
        new()
        {
            Category = "Manual",
            Name = name,
            RelativePath = relativePath,
            Labels = new Dictionary<string, string> { ["en"] = labelEn, ["fr-FR"] = labelFr }
        };
}
