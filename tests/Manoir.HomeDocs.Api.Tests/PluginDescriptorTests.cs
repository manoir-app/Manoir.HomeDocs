using Xunit;
using Manoir.HomeDocs.Api.Plugin;
using MaNoir.Core.Contracts.Models.Contributions;

namespace Manoir.HomeDocs.Api.Tests;

public sealed class PluginDescriptorTests
{
    [Fact]
    public void ThePagesAreDeclaredInTheHomeDomainWithLabelsInBothLanguages()
    {
        var descriptor = HomeDocsPluginDescriptorProvider.Create("1.2.3");

        Assert.Equal("1.2.3", descriptor.Version);
        var contribution = Assert.Single(descriptor.Contributions);
        Assert.Equal(ContributionKind.AdminUiPage, contribution.Kind);
        Assert.Equal(["home"], contribution.AdminUi!.Domains);
        Assert.Contains(descriptor.AccessZones, zone => zone.Id == contribution.AdminUi.AccessZoneId);
        Assert.Equal(
            ["/admin/pages", "/admin/tree", "/admin/contexts", "/admin/media", "/admin/appearance", "/admin/settings/preferences"],
            contribution.AdminUi.Pages.Select(page => page.RelativePath));
        Assert.All(contribution.AdminUi.Pages, page =>
        {
            Assert.False(string.IsNullOrWhiteSpace(page.Labels["en"]));
            Assert.False(string.IsNullOrWhiteSpace(page.Labels["fr-FR"]));
        });
    }

    [Fact]
    public void ADescriptorWithoutVersionFallsBackToZero() =>
        Assert.Equal("0.0.0", HomeDocsPluginDescriptorProvider.Create(null).Version);

    [Fact]
    public void TheManifestDeclaresTheSamePages()
    {
        var manifest = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manoir.plugin.yaml"));
        var contribution = HomeDocsPluginDescriptorProvider.Create("0.0.0").Contributions[0];
        foreach (var page in contribution.AdminUi!.Pages)
            Assert.Contains($"relativePath: {page.RelativePath}", manifest);
        Assert.Contains($"id: {HomeDocsPluginDescriptorProvider.AdminUiAccessZoneId}", manifest);
        Assert.Contains("pathPrefix: /home-docs", manifest);
    }
}
