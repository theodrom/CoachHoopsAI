using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence.Repositories
{
    internal static class DbExceptions
    {
        // A unique index or primary key rejected the write. Recognizes SQL Server (the
        // app's database) and SQLite (the persistence tests' database).
        public static bool IsUniqueViolation(DbUpdateException ex) => IsUniqueViolationCore(ex.InnerException);

        // The same check for a bulk ExecuteUpdate/ExecuteDelete, which surfaces the
        // provider's exception directly instead of wrapping it in a DbUpdateException.
        public static bool IsUniqueViolation(Exception ex) => ex switch
        {
            DbUpdateException update => IsUniqueViolation(update),
            _ => IsUniqueViolationCore(ex)
        };

        private static bool IsUniqueViolationCore(Exception? ex) => ex switch
        {
            SqlException sql => sql.Number is 2601 or 2627,
            SqliteException sqlite => sqlite.SqliteErrorCode == 19 && sqlite.SqliteExtendedErrorCode is 2067 or 1555,
            _ => false
        };
    }
}
