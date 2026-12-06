using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Abstractions;

namespace NikSms.Connector.Data.Dialects;

public sealed class DbDialectFactory
{
    public IDbDialect Resolve(DatabaseEngine engine) => engine switch
    {
        DatabaseEngine.SqlServer => new SqlServerDialect(),
        DatabaseEngine.PostgreSql => new PostgreSqlDialect(),
        DatabaseEngine.MySql => new MySqlDialect(),
        DatabaseEngine.Oracle => new OracleDialect(),
        DatabaseEngine.Sqlite => new SqliteDialect(),
        _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, "Unsupported database engine.")
    };
}
