using Microsoft.Data.Sqlite;

namespace CommunityBridge.Core.Data;

/// <summary>Opens connections to the SQLite file and recreates it with seed data.</summary>
public sealed class Database(string path)
{
    public string Path { get; } = path;

    public bool Exists => File.Exists(Path);

    /// <summary>Opens the existing database. Fails if the file is missing; only Reset() creates it.</summary>
    public SqliteConnection Open() => Open(SqliteOpenMode.ReadWrite);

    private SqliteConnection Open(SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = mode,
            Pooling = false,
        }.ToString());
        connection.Open();

        using var pragmas = connection.CreateCommand();
        // Enforce foreign keys on every connection.
        // busy_timeout makes a writer wait for the lock instead of failing at once.
        pragmas.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragmas.ExecuteNonQuery();

        return connection;
    }

    /// <summary>Deletes the database file and recreates the schema and synthetic seed data.</summary>
    public void Reset()
    {
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path));
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        foreach (var file in new[] { Path, Path + "-wal", Path + "-shm" })
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }

        using var connection = Open(SqliteOpenMode.ReadWriteCreate);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode = WAL;" + SchemaSql + SeedSql;
        command.ExecuteNonQuery();
    }

    private const string SchemaSql = """
        CREATE TABLE Nonprofits (
            Id   TEXT PRIMARY KEY,
            Name TEXT NOT NULL
        );

        CREATE TABLE Staff (
            Id          TEXT PRIMARY KEY,
            NonprofitId TEXT NOT NULL REFERENCES Nonprofits(Id),
            Name        TEXT NOT NULL,
            Role        TEXT NOT NULL CHECK (Role IN ('CaseWorker', 'ProgramManager', 'Finance'))
        );

        CREATE TABLE Participants (
            Id          TEXT PRIMARY KEY,
            NonprofitId TEXT NOT NULL REFERENCES Nonprofits(Id),
            Name        TEXT NOT NULL
        );

        CREATE TABLE Funds (
            Id              TEXT PRIMARY KEY,
            NonprofitId     TEXT NOT NULL REFERENCES Nonprofits(Id),
            Name            TEXT NOT NULL,
            AllocationCents INTEGER NOT NULL CHECK (AllocationCents > 0),
            CommittedCents  INTEGER NOT NULL DEFAULT 0,
            PaidCents       INTEGER NOT NULL DEFAULT 0,
            IsActive        INTEGER NOT NULL DEFAULT 1,
            CHECK (CommittedCents >= 0 AND PaidCents >= 0
                   AND CommittedCents + PaidCents <= AllocationCents)
        );

        CREATE TABLE AssistanceRequests (
            Id              INTEGER PRIMARY KEY AUTOINCREMENT,
            NonprofitId     TEXT NOT NULL REFERENCES Nonprofits(Id),
            ParticipantId   TEXT NOT NULL REFERENCES Participants(Id),
            FundId          TEXT NOT NULL REFERENCES Funds(Id),
            Purpose         TEXT NOT NULL CHECK (Purpose IN ('Rent', 'Utilities', 'Transportation', 'Other')),
            AmountCents     INTEGER NOT NULL CHECK (AmountCents > 0),
            Notes           TEXT,
            Status          TEXT NOT NULL CHECK (Status IN ('Pending', 'Approved', 'Rejected', 'Paid')),
            IdempotencyKey  TEXT,
            CreatedBy       TEXT NOT NULL REFERENCES Staff(Id),
            CreatedAt       TEXT NOT NULL,
            DecidedBy       TEXT REFERENCES Staff(Id),
            DecidedAt       TEXT,
            RejectionReason TEXT,
            UNIQUE (NonprofitId, IdempotencyKey)
        );

        -- BR-05: one request per participant and purpose per UTC day, whichever fund it uses.
        -- CreatedAt is a UTC ISO-8601 string, so its first 10 characters are the date.
        CREATE UNIQUE INDEX UX_Requests_OnePerPurposePerDay
            ON AssistanceRequests (NonprofitId, ParticipantId, Purpose, substr(CreatedAt, 1, 10))
            WHERE Status <> 'Rejected';

        CREATE TABLE Payments (
            Id          INTEGER PRIMARY KEY AUTOINCREMENT,
            RequestId   INTEGER NOT NULL UNIQUE REFERENCES AssistanceRequests(Id),
            NonprofitId TEXT NOT NULL REFERENCES Nonprofits(Id),
            AmountCents INTEGER NOT NULL CHECK (AmountCents > 0),
            Reference   TEXT NOT NULL,
            PaidBy      TEXT NOT NULL REFERENCES Staff(Id),
            PaidAt      TEXT NOT NULL
        );

        """;

    private const string SeedSql = """
        INSERT INTO Nonprofits (Id, Name) VALUES
            ('np-cb', 'Community Bridge'),
            ('np-hh', 'Harbor Help');

        INSERT INTO Staff (Id, NonprofitId, Name, Role) VALUES
            ('cw-cb-1',  'np-cb', 'Asha Case Worker',    'CaseWorker'),
            ('pm-cb-1',  'np-cb', 'Ben Program Manager', 'ProgramManager'),
            ('fin-cb-1', 'np-cb', 'Chen Finance',        'Finance'),
            ('cw-hh-1',  'np-hh', 'Dana Case Worker',    'CaseWorker'),
            ('pm-hh-1',  'np-hh', 'Eli Program Manager', 'ProgramManager'),
            ('fin-hh-1', 'np-hh', 'Farah Finance',       'Finance');

        INSERT INTO Participants (Id, NonprofitId, Name) VALUES
            ('p-cb-001', 'np-cb', 'Maria Lopez'),
            ('p-cb-002', 'np-cb', 'James Carter'),
            ('p-cb-003', 'np-cb', 'Priya Nair'),
            ('p-hh-001', 'np-hh', 'Tom Becker'),
            ('p-hh-002', 'np-hh', 'Aisha Khan'),
            ('p-hh-003', 'np-hh', 'Leo Novak');

        INSERT INTO Funds (Id, NonprofitId, Name, AllocationCents, IsActive) VALUES
            ('f-cb-housing',  'np-cb', 'Housing Stability Grant',    1000000, 1),
            ('f-cb-utility',  'np-cb', 'Utility Relief Grant',        500000, 1),
            ('f-cb-closed',   'np-cb', 'Closed 2025 Grant',           100000, 0),
            ('f-hh-transit',  'np-hh', 'Transportation Access Fund',  800000, 1),
            ('f-hh-general',  'np-hh', 'General Emergency Fund',      300000, 1);
        """;
}
