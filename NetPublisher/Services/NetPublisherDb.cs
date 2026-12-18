using System;
using System.IO;
using Microsoft.Data.Sqlite;

namespace NetPublisher.Services
{
    /// <summary>SQLite unico accanto all'exe: profili, snapshot, preferenze, connessioni, licenza.</summary>
    public sealed class NetPublisherDb : IDisposable
    {
        public const string DatabaseFileName = "NetPublisher.db";
        public const int SchemaVersion = 2;
        public const string TabFtp = "tabFtp";
        public const string TabFtpZip = "tabFtpZip";

        private static readonly object Gate = new object();
        private static NetPublisherDb _instance;
        private readonly string _dbPath;
        private SqliteConnection _connection;
        private bool _disposed;

        public string DatabasePath => _dbPath;
        public string DataDirectory => Path.GetDirectoryName(_dbPath) ?? ProfileStore.GetExecutableDirectory();

        public static NetPublisherDb Instance
        {
            get
            {
                EnsureOpened();
                return _instance;
            }
        }

        public static void EnsureOpened()
        {
            if (_instance != null) return;
            lock (Gate)
            {
                if (_instance != null) return;
                var path = Path.Combine(ProfileStore.GetExecutableDirectory(), DatabaseFileName);
                var created = !File.Exists(path);
                var db = new NetPublisherDb(path);
                db.OpenAndMigrate(created);
                _instance = db;
                LicenseDbStore.MigraDaCartellaExeSeNecessario(LicenseHost.CodiceApp);
            }
        }

        private NetPublisherDb(string dbPath)
        {
            _dbPath = dbPath ?? throw new ArgumentNullException(nameof(dbPath));
        }

        private void OpenAndMigrate(bool createdNewFile)
        {
            var dir = Path.GetDirectoryName(_dbPath);
            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            _connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = _dbPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared
            }.ToString());
            _connection.Open();
            using (var pragma = _connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
                pragma.ExecuteNonQuery();
            }
            CreateSchema();
            if (createdNewFile)
                LegacyImport.Run(this);
            else
                LegacyImport.RemoveLeftoverProfilesFolder(this);
        }

        private void CreateSchema()
        {
            using (var cmd = _connection.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS Meta (
  Key TEXT PRIMARY KEY NOT NULL,
  Value TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS Profiles (
  Name TEXT PRIMARY KEY NOT NULL COLLATE NOCASE,
  ProfileId TEXT NOT NULL,
  SolutionPath TEXT NOT NULL DEFAULT '',
  LastUsed TEXT NOT NULL DEFAULT '',
  Json TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS Snapshots (
  Key TEXT PRIMARY KEY NOT NULL COLLATE NOCASE,
  ProfileName TEXT NOT NULL COLLATE NOCASE,
  TabItemId TEXT NOT NULL,
  Label TEXT NOT NULL DEFAULT '',
  GeneratedUtc TEXT NOT NULL DEFAULT '',
  Json TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_Snapshots_ProfileName ON Snapshots(ProfileName);
CREATE TABLE IF NOT EXISTS Preferences (
  Id INTEGER PRIMARY KEY CHECK (Id = 1),
  Json TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS FtpConnections (
  Id INTEGER PRIMARY KEY CHECK (Id = 1),
  Json TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS GitConnections (
  Id INTEGER PRIMARY KEY CHECK (Id = 1),
  Json TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS License (
  CodiceApp TEXT PRIMARY KEY NOT NULL COLLATE NOCASE,
  Payload TEXT NOT NULL DEFAULT '',
  ECifrato INTEGER NOT NULL DEFAULT 1,
  AttivazioneRifiutata INTEGER NOT NULL DEFAULT 0,
  RifiutataUtc TEXT NULL,
  AggiornatoUtc TEXT NOT NULL DEFAULT ''
);";
                cmd.ExecuteNonQuery();
            }
            SetMeta("SchemaVersion", SchemaVersion.ToString());
        }

        public SqliteConnection Connection
        {
            get
            {
                ThrowIfDisposed();
                return _connection;
            }
        }

        public SqliteCommand CreateCommand()
        {
            ThrowIfDisposed();
            return _connection.CreateCommand();
        }

        public SqliteTransaction BeginTransaction()
        {
            ThrowIfDisposed();
            return _connection.BeginTransaction();
        }

        public string GetMeta(string key)
        {
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = "SELECT Value FROM Meta WHERE Key = $k LIMIT 1;";
                cmd.Parameters.AddWithValue("$k", key ?? "");
                var v = cmd.ExecuteScalar();
                return v == null || v == DBNull.Value ? null : Convert.ToString(v);
            }
        }

        public void SetMeta(string key, string value)
        {
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
INSERT INTO Meta(Key, Value) VALUES($k, $v)
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;";
                cmd.Parameters.AddWithValue("$k", key ?? "");
                cmd.Parameters.AddWithValue("$v", value ?? "");
                cmd.ExecuteNonQuery();
            }
        }

        public static string BuildSnapshotKey(string profileName, string tabItemId, string label)
        {
            var name = string.IsNullOrWhiteSpace(profileName) ? "default" : profileName.Trim();
            var tab = string.IsNullOrWhiteSpace(tabItemId) ? TabFtp : tabItemId.Trim();
            var lab = string.IsNullOrWhiteSpace(label) ? "" : label.Trim().Replace(' ', '_');
            return name + "_" + tab + "_" + lab;
        }

        public static string TabItemIdFromMode(string mode)
        {
            if (string.Equals(mode, Models.FtpTransferMode.Zip, StringComparison.OrdinalIgnoreCase))
                return TabFtpZip;
            return TabFtp;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed || _connection == null)
                throw new ObjectDisposedException(nameof(NetPublisherDb));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_connection != null)
            {
                _connection.Dispose();
                _connection = null;
            }
        }
    }
}
