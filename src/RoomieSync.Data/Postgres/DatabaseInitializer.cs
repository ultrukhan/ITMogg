using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RoomieSync.Core.Common;

namespace RoomieSync.Data.Postgres;

[ExcludeFromCodeCoverage]
public sealed class DatabaseInitializer(IDbConnectionFactory factory, ILogger<DatabaseInitializer>? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger<DatabaseInitializer>.Instance;

    public async Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        try
        {
            await using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("RoomieSync.Data.schema.sql")
                ?? throw new InvalidOperationException("Embedded schema.sql not found.");
            using var reader = new StreamReader(stream);
            var sql = await reader.ReadToEndAsync(ct);
            await using var conn = await factory.OpenAsync(ct);
            await using var cmd = conn.Cmd(sql);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Database schema initialization failed");
            throw;
        }
    }
}
