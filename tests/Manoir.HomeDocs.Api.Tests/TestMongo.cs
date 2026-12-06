using System.Security.Cryptography;
using System.Text;
using MongoDB.Driver;
using Testcontainers.MongoDb;

namespace Manoir.HomeDocs.Api.Tests;

/// <summary>
/// One MongoDB for the whole test run: the server named by MONGODB_CONNECTIONSTRING when it is set, otherwise a
/// container started on first use. Each test data directory gets its own database, derived from its path, so that
/// tests run in parallel and a restarted host finds the data of the same test.
/// </summary>
internal static class TestMongo
{
    private static readonly Lazy<string> Connection = new(Start, LazyThreadSafetyMode.ExecutionAndPublication);

    private static string Start()
    {
        var existing = Environment.GetEnvironmentVariable("MONGODB_CONNECTIONSTRING");
        if (!string.IsNullOrWhiteSpace(existing)) return existing;
        // Testcontainers removes the container when the test process ends.
        var container = new MongoDbBuilder("mongo:7.0").Build();
        container.StartAsync().GetAwaiter().GetResult();
        var connectionString = container.GetConnectionString();
        Environment.SetEnvironmentVariable("MONGODB_CONNECTIONSTRING", connectionString);
        return connectionString;
    }

    public static string DatabaseFor(string dataPath)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(dataPath)));
        return "homedocs-test-" + Convert.ToHexStringLower(hash)[..20];
    }

    /// <summary>The host settings of a test: its data directory and its own database.</summary>
    public static Dictionary<string, string?> Settings(string dataPath, string? databaseKey = null)
    {
        _ = Connection.Value;
        return new Dictionary<string, string?>
        {
            ["HomeDocs:DataPath"] = dataPath,
            ["HomeDocs:Plugin:Publish"] = "false",
            ["MaNoir:Authentication:UsersJwt:SigningKey"] = TestAuth.SigningKey,
            ["HomeDocs:Mongo:Database"] = DatabaseFor(databaseKey ?? dataPath)
        };
    }

    public static IMongoDatabase Database(string dataPath, string? databaseKey = null) =>
        new MongoClient(Connection.Value).GetDatabase(DatabaseFor(databaseKey ?? dataPath));

    public static void Drop(string dataPath, string? databaseKey = null)
    {
        if (!Connection.IsValueCreated) return;
        new MongoClient(Connection.Value).DropDatabase(DatabaseFor(databaseKey ?? dataPath));
    }

    /// <summary>Removes a test data directory and its database.</summary>
    public static void CleanUp(string root, string? databaseKey = null)
    {
        Drop(root, databaseKey);
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
