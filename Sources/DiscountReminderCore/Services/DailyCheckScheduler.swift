import Foundation

public final class DailyCheckScheduler: @unchecked Sendable {
    private var task: Task<Void, Never>?
    private let lock = NSLock()
    private let action: @Sendable () async -> Void
    public private(set) var intervalHours: Int = 24

    public init(action: @escaping @Sendable () async -> Void) {
        self.action = action
    }

    public func start(intervalHours: Int) {
        let clamped = max(1, intervalHours)
        lock.lock()
        self.intervalHours = clamped
        task?.cancel()
        let action = self.action
        task = Task {
            let intervalNanos = UInt64(clamped) * 3600 * 1_000_000_000
            while !Task.isCancelled {
                do {
                    try await Task.sleep(nanoseconds: intervalNanos)
                } catch {
                    break
                }
                if Task.isCancelled { break }
                await action()
            }
        }
        lock.unlock()
    }

    public func reschedule(intervalHours: Int) {
        start(intervalHours: intervalHours)
    }

    public func stop() {
        lock.lock()
        task?.cancel()
        task = nil
        lock.unlock()
    }

    deinit {
        stop()
    }
}
