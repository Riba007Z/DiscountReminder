import Foundation
import SQLite3

private let sqliteTransient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)

public enum SQLiteError: Error, LocalizedError {
    case openFailed(String)
    case executeFailed(String)
    case prepareFailed(String)
    case stepFailed(String)

    public var errorDescription: String? {
        switch self {
        case .openFailed(let msg): return "SQLite open failed: \(msg)"
        case .executeFailed(let msg): return "SQLite execute failed: \(msg)"
        case .prepareFailed(let msg): return "SQLite prepare failed: \(msg)"
        case .stepFailed(let msg): return "SQLite step failed: \(msg)"
        }
    }
}

public enum SQLiteValue: Sendable {
    case null
    case integer(Int64)
    case double(Double)
    case text(String)

    public static func int(_ value: Int) -> SQLiteValue { .integer(Int64(value)) }
    public static func optionalInt(_ value: Int?) -> SQLiteValue {
        guard let value else { return .null }
        return .integer(Int64(value))
    }
    public static func optionalInt64(_ value: Int64?) -> SQLiteValue {
        guard let value else { return .null }
        return .integer(value)
    }
    public static func optionalText(_ value: String?) -> SQLiteValue {
        guard let value else { return .null }
        return .text(value)
    }
    public static func bool(_ value: Bool) -> SQLiteValue { .integer(value ? 1 : 0) }
}

public final class SQLiteRow {
    private let stmt: OpaquePointer

    fileprivate init(stmt: OpaquePointer) {
        self.stmt = stmt
    }

    public func isNull(_ index: Int32) -> Bool {
        sqlite3_column_type(stmt, index) == SQLITE_NULL
    }

    public func int64(_ index: Int32) -> Int64 {
        sqlite3_column_int64(stmt, index)
    }

    public func optionalInt64(_ index: Int32) -> Int64? {
        isNull(index) ? nil : sqlite3_column_int64(stmt, index)
    }

    public func int(_ index: Int32) -> Int {
        Int(sqlite3_column_int64(stmt, index))
    }

    public func optionalInt(_ index: Int32) -> Int? {
        isNull(index) ? nil : Int(sqlite3_column_int64(stmt, index))
    }

    public func bool(_ index: Int32) -> Bool {
        sqlite3_column_int64(stmt, index) != 0
    }

    public func text(_ index: Int32) -> String {
        guard let cStr = sqlite3_column_text(stmt, index) else { return "" }
        return String(cString: cStr)
    }

    public func optionalText(_ index: Int32) -> String? {
        guard !isNull(index), let cStr = sqlite3_column_text(stmt, index) else { return nil }
        return String(cString: cStr)
    }
}

public final class SQLiteDatabase: @unchecked Sendable {
    private var db: OpaquePointer?
    private let lock = NSRecursiveLock()
    public let path: String

    public init(path: String) throws {
        self.path = path
        if path != ":memory:" {
            let url = URL(fileURLWithPath: path)
            try FileManager.default.createDirectory(
                at: url.deletingLastPathComponent(),
                withIntermediateDirectories: true
            )
        }

        var handle: OpaquePointer?
        let flags = SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE | SQLITE_OPEN_FULLMUTEX
        let rc = sqlite3_open_v2(path, &handle, flags, nil)
        guard rc == SQLITE_OK, let opened = handle else {
            let msg = handle.map { String(cString: sqlite3_errmsg($0)) } ?? "unknown error"
            if let handle { sqlite3_close(handle) }
            throw SQLiteError.openFailed(msg)
        }
        self.db = opened
        sqlite3_busy_timeout(opened, 5000)
    }

    deinit {
        lock.lock()
        defer { lock.unlock() }
        if let db {
            sqlite3_close(db)
            self.db = nil
        }
    }

    public func execute(_ sql: String) throws {
        lock.lock()
        defer { lock.unlock() }
        guard let db else { throw SQLiteError.executeFailed("Database closed") }

        var errMsg: UnsafeMutablePointer<CChar>?
        let rc = sqlite3_exec(db, sql, nil, nil, &errMsg)
        if rc != SQLITE_OK {
            let msg = errMsg.map { String(cString: $0) } ?? String(cString: sqlite3_errmsg(db))
            if let errMsg { sqlite3_free(errMsg) }
            throw SQLiteError.executeFailed(msg)
        }
    }

    @discardableResult
    public func run(_ sql: String, _ params: [SQLiteValue] = []) throws -> Int64 {
        lock.lock()
        defer { lock.unlock() }
        guard let db else { throw SQLiteError.prepareFailed("Database closed") }

        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK, let statement = stmt else {
            throw SQLiteError.prepareFailed(String(cString: sqlite3_errmsg(db)))
        }
        defer { sqlite3_finalize(statement) }

        try bind(params, to: statement)
        let rc = sqlite3_step(statement)
        guard rc == SQLITE_DONE || rc == SQLITE_ROW else {
            throw SQLiteError.stepFailed(String(cString: sqlite3_errmsg(db)))
        }
        return sqlite3_last_insert_rowid(db)
    }

    public func withTransaction<T>(_ body: () throws -> T) throws -> T {
        lock.lock()
        defer { lock.unlock() }
        guard let db else { throw SQLiteError.executeFailed("Database closed") }

        var errMsg: UnsafeMutablePointer<CChar>?
        let beginRc = sqlite3_exec(db, "BEGIN IMMEDIATE;", nil, nil, &errMsg)
        if beginRc != SQLITE_OK {
            let msg = errMsg.map { String(cString: $0) } ?? String(cString: sqlite3_errmsg(db))
            if let errMsg { sqlite3_free(errMsg) }
            throw SQLiteError.executeFailed(msg)
        }

        do {
            let result = try body()
            var commitErr: UnsafeMutablePointer<CChar>?
            let commitRc = sqlite3_exec(db, "COMMIT;", nil, nil, &commitErr)
            if commitRc != SQLITE_OK {
                let msg = commitErr.map { String(cString: $0) } ?? String(cString: sqlite3_errmsg(db))
                if let commitErr { sqlite3_free(commitErr) }
                _ = sqlite3_exec(db, "ROLLBACK;", nil, nil, nil)
                throw SQLiteError.executeFailed(msg)
            }
            return result
        } catch {
            _ = sqlite3_exec(db, "ROLLBACK;", nil, nil, nil)
            throw error
        }
    }

    public func query<T>(_ sql: String, _ params: [SQLiteValue] = [], map: (SQLiteRow) -> T) throws -> [T] {
        lock.lock()
        defer { lock.unlock() }
        guard let db else { throw SQLiteError.prepareFailed("Database closed") }

        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK, let statement = stmt else {
            throw SQLiteError.prepareFailed(String(cString: sqlite3_errmsg(db)))
        }
        defer { sqlite3_finalize(statement) }

        try bind(params, to: statement)
        var results: [T] = []
        let row = SQLiteRow(stmt: statement)
        while true {
            let rc = sqlite3_step(statement)
            if rc == SQLITE_ROW {
                results.append(map(row))
            } else if rc == SQLITE_DONE {
                break
            } else {
                throw SQLiteError.stepFailed(String(cString: sqlite3_errmsg(db)))
            }
        }
        return results
    }

    public func queryOne<T>(_ sql: String, _ params: [SQLiteValue] = [], map: (SQLiteRow) -> T) throws -> T? {
        try query(sql, params, map: map).first
    }

    private func bind(_ params: [SQLiteValue], to stmt: OpaquePointer) throws {
        for (idx, param) in params.enumerated() {
            let position = Int32(idx + 1)
            let rc: Int32
            switch param {
            case .null:
                rc = sqlite3_bind_null(stmt, position)
            case .integer(let v):
                rc = sqlite3_bind_int64(stmt, position, v)
            case .double(let v):
                rc = sqlite3_bind_double(stmt, position, v)
            case .text(let s):
                rc = sqlite3_bind_text(stmt, position, s, -1, sqliteTransient)
            }
            guard rc == SQLITE_OK else {
                throw SQLiteError.prepareFailed("Failed binding parameter \(position)")
            }
        }
    }
}
