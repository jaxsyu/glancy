import Foundation
import SQLite3

/// One connection owned by ReadingHistory. Only opaque IDs and authenticated
/// position bytes cross this boundary. Clearing never depends on the Keychain.
final class ReadingHistoryDatabase {
    private let db: OpaquePointer
    private enum Failure: Error { case unavailable }

    init(directory: URL) throws {
        let files = FileManager.default
        try files.createDirectory(at: directory, withIntermediateDirectories: true,
                                  attributes: [.posixPermissions: 0o700])
        let attributes = try files.attributesOfItem(atPath: directory.path)
        guard attributes[.type] as? FileAttributeType == .typeDirectory,
              attributes[.ownerAccountID] as? UInt32 == getuid(),
              let mode = attributes[.posixPermissions] as? Int, mode & 0o077 == 0 else {
            throw Failure.unavailable
        }

        let path = directory.appendingPathComponent("positions.sqlite").path
        var connection: OpaquePointer?
        let flags = SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE | SQLITE_OPEN_NOFOLLOW
        guard sqlite3_open_v2(path, &connection, flags, nil) == SQLITE_OK, let connection else {
            sqlite3_close(connection)
            throw Failure.unavailable
        }
        db = connection
        try execute("""
            PRAGMA secure_delete = ON;
            CREATE TABLE IF NOT EXISTS settings (
                id INTEGER PRIMARY KEY CHECK(id = 1), enabled INTEGER NOT NULL, generation INTEGER NOT NULL
            );
            INSERT OR IGNORE INTO settings VALUES (1, 0, 0);
            CREATE TABLE IF NOT EXISTS positions (id BLOB PRIMARY KEY, record BLOB NOT NULL) WITHOUT ROWID;
            """)
    }

    deinit { sqlite3_close(db) }

    private func execute(_ sql: String) throws {
        guard sqlite3_exec(db, sql, nil, nil, nil) == SQLITE_OK else { throw Failure.unavailable }
    }

    private func statement(_ sql: String, id: Data? = nil, record: Data? = nil) throws -> OpaquePointer {
        var statement: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &statement, nil) == SQLITE_OK, let statement else {
            throw Failure.unavailable
        }
        for (index, value) in [id, record].enumerated() {
            guard let value else { continue }
            let result = value.withUnsafeBytes {
                sqlite3_bind_blob(statement, Int32(index + 1), $0.baseAddress, Int32($0.count),
                                  unsafeBitCast(-1, to: sqlite3_destructor_type.self)) // SQLITE_TRANSIENT
            }
            guard result == SQLITE_OK else {
                sqlite3_finalize(statement)
                throw Failure.unavailable
            }
        }
        return statement
    }

    func settings() throws -> (enabled: Bool, generation: Int64) {
        let query = try statement("SELECT enabled, generation FROM settings WHERE id = 1")
        defer { sqlite3_finalize(query) }
        guard sqlite3_step(query) == SQLITE_ROW, sqlite3_column_type(query, 0) == SQLITE_INTEGER,
              sqlite3_column_type(query, 1) == SQLITE_INTEGER else { throw Failure.unavailable }
        return (sqlite3_column_int64(query, 0) == 1, sqlite3_column_int64(query, 1))
    }

    func hasRecords() throws -> Bool {
        let query = try statement("SELECT EXISTS(SELECT 1 FROM positions)")
        defer { sqlite3_finalize(query) }
        guard sqlite3_step(query) == SQLITE_ROW else { throw Failure.unavailable }
        return sqlite3_column_int(query, 0) != 0
    }

    func read(id: Data, generation: Int64) throws -> Data? {
        let query = try statement("""
            SELECT record FROM positions, settings WHERE positions.id = ? AND enabled = 1 AND generation = ?
            """, id: id)
        defer { sqlite3_finalize(query) }
        guard sqlite3_bind_int64(query, 2, generation) == SQLITE_OK else { throw Failure.unavailable }
        let step = sqlite3_step(query)
        if step == SQLITE_DONE { return nil }
        guard step == SQLITE_ROW else { throw Failure.unavailable }
        guard (1...4096).contains(sqlite3_column_bytes(query, 0)), let bytes = sqlite3_column_blob(query, 0)
        else { return nil }
        return Data(bytes: bytes, count: Int(sqlite3_column_bytes(query, 0)))
    }

    func write(_ record: Data, id: Data, generation: Int64) throws -> Bool {
        // Check the generation inside the write, even if another instance cleared after enqueue.
        let query = try statement("""
            INSERT OR REPLACE INTO positions SELECT ?, ? FROM settings WHERE enabled = 1 AND generation = ?
            """, id: id, record: record)
        defer { sqlite3_finalize(query) }
        guard sqlite3_bind_int64(query, 3, generation) == SQLITE_OK,
              sqlite3_step(query) == SQLITE_DONE else { throw Failure.unavailable }
        return sqlite3_changes(db) == 1
    }

    func clear(disable: Bool) throws {
        do {
            try execute("""
                BEGIN IMMEDIATE;
                UPDATE settings SET generation = generation + 1\(disable ? ", enabled = 0" : "");
                DELETE FROM positions;
                COMMIT;
                """)
        } catch {
            try? execute("ROLLBACK")
            throw error
        }
    }

    func checkWritable() throws {
        try execute("BEGIN IMMEDIATE; ROLLBACK;")
    }

    func enable() throws {
        try execute("UPDATE settings SET enabled = 1 WHERE id = 1")
    }
}
