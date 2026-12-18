using Dapper;
using Npgsql;

namespace Countersign.Server;

/// <summary>The database's history, oldest first. A step that has shipped is never edited: a change is a new step at the end.</summary>
public static class Migrations
{
    public static readonly Action<NpgsqlConnection>[] All = [FirstTables, TestsWithoutPaper, MachinesWithNames, LabInUse];

    /// <summary>One row that says whether anybody has worked in the practice lab since it was last set up. A lab that was already running counts as used.</summary>
    static void LabInUse(NpgsqlConnection c) =>
        c.Execute("CREATE TABLE lab (one BOOLEAN PRIMARY KEY DEFAULT TRUE CHECK (one), used BOOLEAN NOT NULL DEFAULT TRUE); INSERT INTO lab DEFAULT VALUES;");

    /// <summary>A record can say which machine it came from, and can keep a results file as well as a photo.</summary>
    static void MachinesWithNames(NpgsqlConnection c) =>
        c.Execute(
            """
            ALTER TABLE events ADD machine TEXT;
            CREATE INDEX ix_events_machine ON events(machine, at) WHERE machine IS NOT NULL;
            ALTER TABLE photos ADD kind TEXT NOT NULL DEFAULT 'photo';
            """
        );

    /// <summary>Tests already in the database were done on paper, and stay that way.</summary>
    static void TestsWithoutPaper(NpgsqlConnection c) =>
        c.Execute(
            """
            ALTER TABLE samples
                ADD onPaper BOOLEAN NOT NULL DEFAULT TRUE, ADD finishedBy TEXT, ADD finishedAt BIGINT;
            ALTER TABLE samples ALTER onPaper SET DEFAULT FALSE;
            CREATE TABLE marks (
                boxId TEXT NOT NULL, seq BIGINT NOT NULL, sampleId TEXT NOT NULL REFERENCES samples(id), reason TEXT NOT NULL,
                setBy TEXT NOT NULL, setAt BIGINT NOT NULL, PRIMARY KEY (boxId, seq));
            CREATE INDEX ix_marks_sample ON marks(sampleId);
            CREATE TABLE typed (
                id BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY, sampleId TEXT NOT NULL REFERENCES samples(id), step TEXT NOT NULL,
                value DOUBLE PRECISION NOT NULL, typedBy TEXT NOT NULL, typedAt BIGINT NOT NULL);
            CREATE INDEX ix_typed_sample ON typed(sampleId);
            """
        );

    static void FirstTables(NpgsqlConnection c) =>
        c.Execute(
            """
            CREATE TABLE users (
                id TEXT PRIMARY KEY, position INTEGER NOT NULL, name TEXT NOT NULL, role TEXT NOT NULL, title TEXT NOT NULL,
                pinHash TEXT NOT NULL, salt TEXT NOT NULL, pinRounds INTEGER NOT NULL,
                failedPins INTEGER NOT NULL DEFAULT 0, lockedUntil BIGINT);
            CREATE TABLE sessions (token TEXT PRIMARY KEY, userId TEXT NOT NULL REFERENCES users(id), expiresAt BIGINT NOT NULL);
            CREATE TABLE boxes (
                id TEXT PRIMARY KEY, name TEXT NOT NULL, place TEXT NOT NULL, publicKey TEXT, enrolCode TEXT, status TEXT NOT NULL,
                lastSeq BIGINT NOT NULL DEFAULT 0, lastHash TEXT NOT NULL DEFAULT 'start', lastSeen BIGINT);
            CREATE TABLE events (
                boxId TEXT NOT NULL REFERENCES boxes(id), seq BIGINT NOT NULL, type TEXT NOT NULL, at BIGINT NOT NULL,
                sampleId TEXT, step TEXT, value DOUBLE PRECISION, unit TEXT, photoSha TEXT, prevHash TEXT NOT NULL, hash TEXT NOT NULL,
                signature TEXT NOT NULL, receivedAt BIGINT NOT NULL, PRIMARY KEY (boxId, seq));
            CREATE INDEX ix_events_sample ON events(sampleId);
            CREATE TABLE photos (
                sha TEXT PRIMARY KEY, bytes BYTEA NOT NULL, plateFound BOOLEAN NOT NULL, colonies INTEGER NOT NULL, spots TEXT NOT NULL);
            CREATE TABLE samples (
                id TEXT PRIMARY KEY, product TEXT NOT NULL, batch TEXT NOT NULL, methodId TEXT NOT NULL, analystId TEXT NOT NULL REFERENCES users(id),
                status TEXT NOT NULL, createdAt BIGINT NOT NULL, decidedBy TEXT, decidedAt BIGINT, decisionNote TEXT);
            CREATE INDEX ix_samples_batch ON samples(batch);
            CREATE TABLE sheets (
                id BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY, sampleId TEXT NOT NULL REFERENCES samples(id), image BYTEA NOT NULL,
                mime TEXT NOT NULL, sha TEXT NOT NULL, reader TEXT NOT NULL, readMs BIGINT NOT NULL, uploadedBy TEXT NOT NULL,
                uploadedAt BIGINT NOT NULL, replacedProblems TEXT);
            CREATE INDEX ix_sheets_sample ON sheets(sampleId);
            CREATE TABLE entries (
                sheetId BIGINT NOT NULL REFERENCES sheets(id), key TEXT NOT NULL, readValue TEXT, value TEXT, confidence DOUBLE PRECISION NOT NULL,
                box TEXT, confirmedBy TEXT, PRIMARY KEY (sheetId, key));
            CREATE TABLE stickers (
                sheetId BIGINT NOT NULL REFERENCES sheets(id), field TEXT NOT NULL, code TEXT NOT NULL, signed BOOLEAN, PRIMARY KEY (sheetId, field));
            CREATE TABLE findings (
                id BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY, sampleId TEXT NOT NULL REFERENCES samples(id), identity TEXT NOT NULL,
                rule TEXT NOT NULL, severity TEXT NOT NULL, needs TEXT NOT NULL, title TEXT NOT NULL, detail TEXT NOT NULL, field TEXT, step TEXT,
                paper TEXT, device TEXT, seqs TEXT NOT NULL, status TEXT NOT NULL, raisedAt BIGINT NOT NULL, decidedBy TEXT, decidedAt BIGINT,
                reason TEXT, UNIQUE (sampleId, identity));
            CREATE INDEX ix_findings_status ON findings(status);
            CREATE TABLE audit (
                seq BIGINT PRIMARY KEY, at BIGINT NOT NULL, actor TEXT NOT NULL, action TEXT NOT NULL, subject TEXT NOT NULL, detail TEXT NOT NULL,
                prevHash TEXT NOT NULL, hash TEXT NOT NULL);
            CREATE INDEX ix_audit_subject ON audit(subject);
            """
        );
}
