using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Models;
using NikSms.Connector.Data.Abstractions;
using NikSms.Connector.Data.Dialects;

namespace NikSms.Connector.Data.Repositories;

public sealed class OutboxRepositoryFactory(DbDialectFactory dialectFactory) : IOutboxRepositoryFactory
{
    private readonly DbDialectFactory _dialectFactory = dialectFactory ?? throw new ArgumentNullException(nameof(dialectFactory));

    public IOutboxRepository Create(DatabaseEngine engine, string connectionString, string? schemaName, string tableName)
    {
        var dialect = _dialectFactory.Resolve(engine);
        return new OutboxRepository(dialect, connectionString, schemaName, tableName);
    }

    public IOutboxRepository CreateFromConfig(ConnectorConfig config, string decryptedConnectionString)
    {
        ArgumentNullException.ThrowIfNull(config);
        return Create(config.Database.Engine, decryptedConnectionString, config.Database.SchemaName, config.Database.TableName);
    }
}
