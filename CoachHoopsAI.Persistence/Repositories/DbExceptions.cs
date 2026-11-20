using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Repositories
{
    internal static class DbExceptions
    {
        // A unique index or primary key rejected the write. Recognizes SQL Server (the
        // app's database) and SQLite (the persistence tests' database).
        public static bool IsUniqueViolation(DbUpdateException ex) => ex.InnerException switch
        {
            SqlException sql => sql.Number is 2601 or 2627,
            SqliteException sqlite => sqlite.SqliteErrorCode == 19 && sqlite.SqliteExtendedErrorCode is 2067 or 1555,
            _ => false
        };
    }
}
