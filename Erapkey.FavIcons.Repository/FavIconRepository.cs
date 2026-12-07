using Erapkey.FavIcons.Application;
using Microsoft.Data.Sqlite;
using System.Globalization;

namespace Erapkey.FavIcons.Repository
{
    /// <summary>
    /// Favicon cache in SQLite. The table is the one EF Core migrations created in earlier versions, so their
    /// databases keep their icons: GUIDs and times are stored as text in the same formats.
    /// </summary>
    public class FavIconRepository : IFavIconRepository
    {
        /// <summary>Kept in <c>PRAGMA user_version</c>; databases of earlier versions have 0.</summary>
        private const int SchemaVersion = 1;

        private const string Columns = "Id, Host, Size, Bytes, LastCheckedUtc, LastUpdatedUtc, Status";

        // Format of EF Core and Microsoft.Data.Sqlite for DateTime.
        private const string DateTimeFormat = @"yyyy\-MM\-dd HH\:mm\:ss.FFFFFFF";

        private readonly string _connectionString;

        public FavIconRepository(string connectionString)
        {
            _connectionString = connectionString;
        }

        /// <summary>
        /// Creates the table, or adopts the one of the last EF Core migration. Older layouts are dropped:
        /// it is a cache, and the icons are downloaded again. Every step can run again, and the version is
        /// written last, so an interrupted run is finished by the next one.
        /// </summary>
        public async Task Migrate()
        {
            await using var connection = await OpenAsync();
            if (await ScalarAsync<long>(connection, "PRAGMA user_version") == SchemaVersion)
                return;

            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var command = Command(connection, "SELECT name FROM pragma_table_info('FavIcons')"))
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                    columns.Add(reader.GetString(0));
            }

            if (columns.Count > 0 && !columns.Contains("Status"))
                await ExecuteAsync(connection, "DROP TABLE FavIcons");

            await ExecuteAsync(connection, """
                CREATE TABLE IF NOT EXISTS FavIcons (
                    Id TEXT NOT NULL CONSTRAINT PK_FavIcons PRIMARY KEY,
                    Host TEXT NULL,
                    Bytes BLOB NULL,
                    Size INTEGER NOT NULL DEFAULT 0,
                    LastCheckedUtc TEXT NULL,
                    LastUpdatedUtc TEXT NULL,
                    Status INTEGER NOT NULL DEFAULT 0
                );
                CREATE UNIQUE INDEX IF NOT EXISTS IX_FavIcons_Host_Size ON FavIcons (Host, Size);
                DROP TABLE IF EXISTS __EFMigrationsHistory;
                """);
            await ExecuteAsync(connection, $"PRAGMA user_version = {SchemaVersion}");
        }

        public async Task<FavIcon?> Get(FavIconDto favIconDto)
        {
            await using var connection = await OpenAsync();
            await using var command = Command(connection,
                $"SELECT {Columns} FROM FavIcons WHERE Host = $host AND Size = $size LIMIT 1");
            command.Parameters.AddWithValue("$host", favIconDto.Host);
            command.Parameters.AddWithValue("$size", favIconDto.Size);
            await using var reader = await command.ExecuteReaderAsync();
            return await reader.ReadAsync() ? Read(reader) : null;
        }

        public async Task<List<FavIcon>> GetMany(List<FavIconDto> favIconDtos)
        {
            var icons = new List<FavIcon>();
            if (favIconDtos.Count == 0)
                return icons;

            await using var connection = await OpenAsync();
            foreach (var group in favIconDtos.GroupBy(icon => icon.Size))
            {
                // One query per size; SQLite allows 32766 parameters, far more than there are entries.
                var hosts = group.Select(icon => icon.Host).Distinct().ToArray();
                await using var command = Command(connection, string.Empty);
                command.Parameters.AddWithValue("$size", group.Key);
                var names = new string[hosts.Length];
                for (var i = 0; i < hosts.Length; i++)
                {
                    names[i] = "$h" + i.ToString(CultureInfo.InvariantCulture);
                    command.Parameters.AddWithValue(names[i], hosts[i]);
                }
                command.CommandText = $"SELECT {Columns} FROM FavIcons WHERE Size = $size AND Host IN ({string.Join(", ", names)})";

                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    icons.Add(Read(reader));
            }
            return icons;
        }

        /// <summary>Inserts the icon or replaces the row of the same host and size.</summary>
        public async Task Save(FavIcon favIcon)
        {
            if (favIcon.Id == Guid.Empty)
                favIcon.Id = Guid.NewGuid();

            await using var connection = await OpenAsync();
            await using var command = Command(connection, $"""
                INSERT OR REPLACE INTO FavIcons ({Columns})
                VALUES ($id, $host, $size, $bytes, $lastChecked, $lastUpdated, $status)
                """);
            // EF Core wrote GUIDs as upper-case text.
            command.Parameters.AddWithValue("$id", favIcon.Id.ToString().ToUpperInvariant());
            command.Parameters.AddWithValue("$host", (object?)favIcon.Host ?? DBNull.Value);
            command.Parameters.AddWithValue("$size", favIcon.Size);
            command.Parameters.Add("$bytes", SqliteType.Blob).Value = (object?)favIcon.Bytes ?? DBNull.Value;
            command.Parameters.AddWithValue("$lastChecked", FormatTime(favIcon.LastCheckedUtc));
            command.Parameters.AddWithValue("$lastUpdated", FormatTime(favIcon.LastUpdatedUtc));
            command.Parameters.AddWithValue("$status", (int)favIcon.Status);
            await command.ExecuteNonQueryAsync();
        }

        private static FavIcon Read(SqliteDataReader reader) => new()
        {
            Id = Guid.Parse(reader.GetString(0)),
            Host = reader.IsDBNull(1) ? null : reader.GetString(1),
            Size = reader.GetInt32(2),
            Bytes = reader.IsDBNull(3) ? null : (byte[])reader.GetValue(3),
            LastCheckedUtc = ParseTime(reader, 4),
            LastUpdatedUtc = ParseTime(reader, 5),
            Status = (FavIconStatus)reader.GetInt32(6),
        };

        private static object FormatTime(DateTime? value) =>
            value is { } time ? time.ToString(DateTimeFormat, CultureInfo.InvariantCulture) : DBNull.Value;

        private static DateTime? ParseTime(SqliteDataReader reader, int ordinal) =>
            reader.IsDBNull(ordinal)
                ? null
                : DateTime.SpecifyKind(
                    DateTime.Parse(reader.GetString(ordinal), CultureInfo.InvariantCulture, DateTimeStyles.None),
                    DateTimeKind.Utc);

        private async Task<SqliteConnection> OpenAsync()
        {
            var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            return connection;
        }

        private static SqliteCommand Command(SqliteConnection connection, string sql)
        {
            var command = connection.CreateCommand();
            command.CommandText = sql;
            return command;
        }

        private static async Task ExecuteAsync(SqliteConnection connection, string sql)
        {
            await using var command = Command(connection, sql);
            await command.ExecuteNonQueryAsync();
        }

        private static async Task<T> ScalarAsync<T>(SqliteConnection connection, string sql)
        {
            await using var command = Command(connection, sql);
            return (T)(await command.ExecuteScalarAsync())!;
        }
    }
}
