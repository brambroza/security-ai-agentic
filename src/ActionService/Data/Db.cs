using System.Data.Common;
using Npgsql;

namespace ActionService.Data;

/// <summary>จุดเดียวที่ผูกกับ Npgsql ส่วนอื่นใช้แค่ DbDataSource</summary>
public static class DbSetup
{
    public static DbDataSource Create(string connectionString) => NpgsqlDataSource.Create(connectionString);
}
