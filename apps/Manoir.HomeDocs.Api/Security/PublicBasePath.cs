using System.Net;

namespace Manoir.HomeDocs.Api.Security;

/// <summary>
/// The public prefix this application is published under, such as "/home-docs" behind the Manoir gateway. As
/// for the other Manoir admin UIs, it is either announced by the gateway (X-Forwarded-Prefix, the prefix already
/// removed from the path) or configured (MANOIR_ADMINUI_PUBLIC_BASE_PATH, or HomeDocs:PublicBasePath), in
/// which case it is removed here. The application itself only ever sees paths without the prefix.
/// </summary>
public static class PublicBasePath
{
    public const string EnvironmentVariableName = "MANOIR_ADMINUI_PUBLIC_BASE_PATH";
    private const string ItemKey = "HomeDocs.PublicBasePath";

    /// <summary>One leading slash, no trailing one; empty for the root of the origin.</summary>
    public static string Normalize(string? value)
    {
        var trimmed = value?.Trim().Trim('/');
        return string.IsNullOrEmpty(trimmed) ? string.Empty : "/" + trimmed;
    }

    public static string Of(HttpContext context) =>
        context.Items.TryGetValue(ItemKey, out var value) && value is string prefix ? prefix : string.Empty;

    public static void UseHomeDocsPublicBasePath(this WebApplication app)
    {
        var configured = Normalize(app.Configuration["HomeDocs:PublicBasePath"]
            ?? Environment.GetEnvironmentVariable(EnvironmentVariableName));
        app.Use((context, next) =>
        {
            var forwarded = Normalize(context.Request.Headers["X-Forwarded-Prefix"].ToString());
            if (forwarded.Length > 0)
            {
                context.Items[ItemKey] = forwarded;
            }
            else if (configured.Length > 0 &&
                context.Request.Path.StartsWithSegments(configured, StringComparison.OrdinalIgnoreCase, out var rest))
            {
                context.Items[ItemKey] = configured;
                context.Request.Path = rest.HasValue ? rest : new PathString("/");
            }
            return next();
        });
    }

    /// <summary>The admin index, made to work under the prefix: its asset links and the prefix the SPA reads at runtime.</summary>
    public static string RewriteAdminIndex(string html, string prefix)
    {
        var script = "<script>window.__MANOIR_ADMIN_UI_CONFIG__={publicBasePath:" +
            (prefix.Length == 0 ? "null" : System.Text.Json.JsonSerializer.Serialize(prefix)) + "};</script>";
        var rewritten = prefix.Length == 0 ? html : html.Replace("\"/admin/assets/", $"\"{WebUtility.HtmlEncode(prefix)}/admin/assets/");
        var head = rewritten.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return head < 0 ? script + rewritten : rewritten.Insert(head, script);
    }
}
