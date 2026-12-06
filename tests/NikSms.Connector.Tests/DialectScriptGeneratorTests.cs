using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Dialects;
using NikSms.Connector.Data.Repositories;

namespace NikSms.Connector.Tests;

public sealed class DialectScriptGeneratorTests
{
    private readonly DbDialectFactory _dialectFactory = new();

    [Theory]
    [InlineData(DatabaseEngine.SqlServer)]
    [InlineData(DatabaseEngine.PostgreSql)]
    [InlineData(DatabaseEngine.MySql)]
    [InlineData(DatabaseEngine.Oracle)]
    [InlineData(DatabaseEngine.Sqlite)]
    public void GenerateDbaScripts_ProducesLeastPrivilegeScriptsForAllEngines(DatabaseEngine engine)
    {
        var dialect = _dialectFactory.Resolve(engine);
        var bundle = dialect.GenerateDbaScripts("sms", "niksms_outbox", "niksms_worker");

        Assert.Equal(engine, bundle.Engine);
        Assert.Contains("niksms_outbox", bundle.CreateTableSql, StringComparison.OrdinalIgnoreCase);

        if (engine != DatabaseEngine.Sqlite)
        {
            Assert.Contains("GRANT SELECT, UPDATE", bundle.LeastPrivilegeGrantSql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("GRANT ALL", bundle.LeastPrivilegeGrantSql, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("niksms_worker", bundle.LeastPrivilegeGrantSql, StringComparison.Ordinal);
        }

        var repo = new OutboxRepository(dialect, "Data Source=:memory:", "sms", "niksms_outbox");
        var transparency = repo.GetSqlTransparency();
        Assert.NotEmpty(transparency.Queries);
        Assert.True(transparency.Queries.ContainsKey("ClaimPending"));
        Assert.True(transparency.Queries.ContainsKey("MarkDeliveryUpdate"));
    }

    [Fact]
    public void OracleDialect_UsesColonPrefixDualProbeAndNumericBool()
    {
        var dialect = _dialectFactory.Resolve(DatabaseEngine.Oracle);

        Assert.Equal(":", dialect.ParameterPrefix);
        Assert.Equal("SELECT 1 FROM DUAL", dialect.BuildTestConnectionSql());
        Assert.Equal(1, dialect.ToDbBool(true));
        Assert.Equal(0, dialect.ToDbBool(false));
        Assert.Contains(":batchSize", dialect.BuildSelectClaimIdsPendingSql("\"NIKSMS_OUTBOX\""), StringComparison.Ordinal);
    }

    [Fact]
    public void SqliteDialect_OmitsSchemaFromQualifiedTableName()
    {
        var dialect = _dialectFactory.Resolve(DatabaseEngine.Sqlite);

        Assert.False(dialect.SupportsSchema);
        Assert.Equal("\"niksms_outbox\"", dialect.FormatTableName("dbo", "niksms_outbox"));
    }

    [Fact]
    public void SqlServerDialect_ClaimCtesProjectAllColumnsRequiredByOutputInserted()
    {
        var dialect = _dialectFactory.Resolve(DatabaseEngine.SqlServer);
        var pendingSql = dialect.BuildSingleStatementClaimPendingSql("[dbo].[niksms_outbox]");
        var expiredSql = dialect.BuildSingleStatementClaimExpiredSql("[dbo].[niksms_outbox]");

        Assert.Contains("SELECT TOP (@batchSize) *", pendingSql, StringComparison.Ordinal);
        Assert.Contains("INSERTED.niksms_operation_id", pendingSql, StringComparison.Ordinal);
        Assert.Contains("INSERTED.error_message", pendingSql, StringComparison.Ordinal);

        Assert.Contains("SELECT TOP (@batchSize) *", expiredSql, StringComparison.Ordinal);
        Assert.Contains("INSERTED.niksms_operation_id", expiredSql, StringComparison.Ordinal);
        Assert.Contains("INSERTED.error_message", expiredSql, StringComparison.Ordinal);
    }
}
