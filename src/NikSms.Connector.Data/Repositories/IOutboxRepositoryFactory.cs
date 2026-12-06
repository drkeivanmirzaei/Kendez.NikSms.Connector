using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Models;
using NikSms.Connector.Data.Abstractions;

namespace NikSms.Connector.Data.Repositories;

/// <summary>
/// Creates engine-specific <see cref="IOutboxRepository"/> instances from connector database settings.
/// </summary>
public interface IOutboxRepositoryFactory
{
    IOutboxRepository Create(DatabaseEngine engine, string connectionString, string? schemaName, string tableName);
    IOutboxRepository CreateFromConfig(ConnectorConfig config, string decryptedConnectionString);
}
