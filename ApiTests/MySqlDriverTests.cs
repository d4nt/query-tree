using System;
using MySqlConnector;
using QueryTree.Enums;
using QueryTree.Managers;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// What QueryTree asks of MySqlConnector and how it reads its values, without a server
    /// (RealDatabaseMatrixApiTests has the live counterpart).
    /// </summary>
    public class MySqlDriverTests
    {
        [Fact]
        public void ConnectionString_KeepsTlsTimeoutsAndLenientValues()
        {
            var builder = new MySqlConnectionStringBuilder(new DbConnectionFactory().ConnectionString(DatabaseType.MySQL, "db", 3307, "u", "p", "sales"));

            Assert.Equal(("db", 3307u), (builder.Server, builder.Port));
            Assert.Equal(MySqlSslMode.Preferred, builder.SslMode);
            Assert.Equal((15u, 30u), (builder.ConnectionTimeout, builder.DefaultCommandTimeout));
            Assert.True(builder.AllowZeroDateTime);
            Assert.Equal(MySqlGuidFormat.None, builder.GuidFormat);
        }

        [Fact]
        public void ResultValue_IsADateTime_EvenForADateThatIsntOne()
        {
            Assert.Equal(new DateTime(2024, 2, 3, 4, 5, 6), DbManager.ResultValue(new MySqlDateTime(2024, 2, 3, 4, 5, 6, 0)));
            Assert.Equal(DateTime.MinValue, DbManager.ResultValue(new MySqlDateTime(0, 0, 0, 0, 0, 0, 0)));
            Assert.Equal(DateTime.MinValue, DbManager.ResultValue(new MySqlDateTime(2024, 5, 0, 0, 0, 0, 0)));
            Assert.Null(DbManager.ResultValue(DBNull.Value));
            Assert.Equal(5, DbManager.ResultValue(5));
        }

        [Theory]
        [InlineData(DatabaseType.MySQL, "BOOL", "TINYINT")]
        [InlineData(DatabaseType.MySQL, "CHAR(36)", "CHAR")]
        [InlineData(DatabaseType.MySQL, "YEAR", "YEAR")]
        [InlineData(DatabaseType.PostgreSQL, "character varying(20)", "character varying")]
        public void ResultColumnType_IsNamedAsInTheSchema(DatabaseType type, string driverName, string expected) =>
            Assert.Equal(expected, DbManager.ResultColumnType(type, driverName));
    }
}
