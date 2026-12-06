using Microsoft.Data.SqlClient;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Dialects;

namespace NikSms.Connector.Tests;

public sealed class SqlServerDialectTests
{
    [Fact]
    public void CreateConnection_DefaultsTrustServerCertificateToTrue_WhenNotSpecified()
    {
        var dialect = new DbDialectFactory().Resolve(DatabaseEngine.SqlServer);
        using var conn = dialect.CreateConnection(
            "App=NikSms.Web;Data Source=192.168.0.54;Initial Catalog=TestDb;User Id=sa;Password=pass;");

        var builder = new SqlConnectionStringBuilder(conn.ConnectionString);
        Assert.True(builder.TrustServerCertificate);
    }

    [Fact]
    public void CreateConnection_RespectsExplicitTrustServerCertificateFalse()
    {
        var dialect = new DbDialectFactory().Resolve(DatabaseEngine.SqlServer);
        using var conn = dialect.CreateConnection(
            "Data Source=192.168.0.54;Initial Catalog=TestDb;User Id=sa;Password=pass;TrustServerCertificate=False;");

        var builder = new SqlConnectionStringBuilder(conn.ConnectionString);
        Assert.False(builder.TrustServerCertificate);
    }

    [Fact]
    public void CreateConnection_RespectsExplicitEncryptStrict()
    {
        var dialect = new DbDialectFactory().Resolve(DatabaseEngine.SqlServer);
        using var conn = dialect.CreateConnection(
            "Data Source=192.168.0.54;Initial Catalog=TestDb;User Id=sa;Password=pass;Encrypt=Strict;");

        var builder = new SqlConnectionStringBuilder(conn.ConnectionString);
        Assert.False(builder.TrustServerCertificate);
    }
}
