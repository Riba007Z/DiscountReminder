import DiscountReminderCore
import Foundation
import Network

/// Native Network.framework HTTP server on 127.0.0.1:47891 compatible with extension/popup.js.
public final class LocalExtensionBridge: @unchecked Sendable {
    public static let port: UInt16 = 47891

    private struct TrackPayload: Decodable {
        var url: String?
        var title: String?
        var priceCents: Int?
        var originalPriceCents: Int?
        var currency: String?
        var imageUrl: String?
        var category: String?
        var groupId: Int64?
        var priority: Int?
        var targetPriceCents: Int?
    }

    private let repo: DiscountRepository
    private let priceCheckService: PriceCheckService
    private let onItemTracked: @MainActor (Int64) -> Void
    private var listener: NWListener?
    private let queue = DispatchQueue(label: "com.riba007z.discountreminder.bridge")

    public init(
        repo: DiscountRepository,
        priceCheckService: PriceCheckService,
        onItemTracked: @escaping @MainActor (Int64) -> Void
    ) {
        self.repo = repo
        self.priceCheckService = priceCheckService
        self.onItemTracked = onItemTracked
    }

    public func start() {
        guard listener == nil else { return }
        guard let nwPort = NWEndpoint.Port(rawValue: Self.port) else { return }

        let params = NWParameters.tcp
        params.requiredLocalEndpoint = NWEndpoint.hostPort(host: .ipv4(.loopback), port: nwPort)

        do {
            let newListener = try NWListener(using: params)
            newListener.newConnectionHandler = { [weak self] connection in
                self?.handleConnection(connection)
            }
            newListener.stateUpdateHandler = { state in
                if case .failed = state {
                    newListener.cancel()
                }
            }
            newListener.start(queue: queue)
            self.listener = newListener
        } catch {
            // Non-fatal if port is already bound by another instance
        }
    }

    public func stop() {
        listener?.cancel()
        listener = nil
    }

    private func handleConnection(_ connection: NWConnection) {
        connection.start(queue: queue)
        receiveRequest(on: connection, buffer: Data())
    }

    private func receiveRequest(on connection: NWConnection, buffer: Data) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 65536) { [weak self] data, _, isComplete, error in
            guard let self else {
                connection.cancel()
                return
            }
            var accumulated = buffer
            if let data { accumulated.append(data) }

            if let headerRange = accumulated.range(of: Data("\r\n\r\n".utf8)) {
                let headerData = accumulated[..<headerRange.lowerBound]
                let bodyData = accumulated[headerRange.upperBound...]
                let headerString = String(data: headerData, encoding: .utf8) ?? ""
                let contentLength = self.parseContentLength(headerString)

                if bodyData.count >= contentLength || isComplete {
                    let completeBody = Data(bodyData.prefix(max(0, contentLength > 0 ? contentLength : bodyData.count)))
                    self.processHTTPRequest(headerString: headerString, body: completeBody, connection: connection)
                    return
                }
            }

            if isComplete || error != nil {
                connection.cancel()
                return
            }

            self.receiveRequest(on: connection, buffer: accumulated)
        }
    }

    private func parseContentLength(_ header: String) -> Int {
        for line in header.components(separatedBy: "\r\n") {
            let lower = line.lowercased()
            if lower.hasPrefix("content-length:") {
                let val = line.dropFirst("content-length:".count).trimmingCharacters(in: .whitespaces)
                return Int(val) ?? 0
            }
        }
        return 0
    }

    private func processHTTPRequest(headerString: String, body: Data, connection: NWConnection) {
        let lines = headerString.components(separatedBy: "\r\n")
        guard let requestLine = lines.first else {
            sendJSON(connection: connection, status: "400 Bad Request", body: ["ok": false, "error": "Malformed request"])
            return
        }
        let parts = requestLine.split(separator: " ")
        guard parts.count >= 2 else {
            sendJSON(connection: connection, status: "400 Bad Request", body: ["ok": false, "error": "Malformed request line"])
            return
        }

        let method = parts[0].uppercased()
        let rawPath = String(parts[1])
        let path = rawPath.split(separator: "?").first.map(String.init) ?? rawPath

        if method == "OPTIONS" {
            sendResponse(connection: connection, status: "204 No Content", body: Data())
            return
        }

        if method == "GET" && path == "/health" {
            sendJSON(connection: connection, status: "200 OK", body: ["ok": true, "app": "DiscountReminder"])
            return
        }

        if method == "GET" && path == "/groups" {
            let groups = (try? repo.getAllGroups()) ?? []
            let payload: [[String: Any]] = groups.map { ["id": $0.id, "name": $0.name] }
            sendJSON(connection: connection, status: "200 OK", body: ["ok": true, "groups": payload])
            return
        }

        if method == "POST" && path == "/track" {
            Task {
                await self.handleTrack(body: body, connection: connection)
            }
            return
        }

        sendJSON(connection: connection, status: "404 Not Found", body: ["ok": false, "error": "Not found"])
    }

    private func handleTrack(body: Data, connection: NWConnection) async {
        guard let payload = try? JSONDecoder().decode(TrackPayload.self, from: body),
              let urlString = payload.url,
              !urlString.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            sendJSON(connection: connection, status: "400 Bad Request", body: ["ok": false, "error": "Missing product URL."])
            return
        }

        let category = ProductCategory.parse(payload.category)
        let result: AddItemResult
        if let price = payload.priceCents, price > 0, let title = payload.title, !title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            let captured = ProductFetchResult.success(
                title: title.trimmingCharacters(in: .whitespacesAndNewlines),
                imageUrl: payload.imageUrl?.trimmingCharacters(in: .whitespacesAndNewlines),
                currentPriceCents: price,
                originalPriceCents: payload.originalPriceCents,
                currency: (payload.currency ?? "EUR").uppercased()
            )
            result = priceCheckService.saveCapturedItem(rawURL: urlString, captured: captured, category: category)
        } else {
            result = await priceCheckService.addItem(rawURL: urlString, category: category)
        }

        if let item = result.item {
            if let gid = payload.groupId, gid > 0 {
                try? repo.setItemGroupMembership(itemId: item.id, groupId: gid, isMember: true)
            }
            if let prio = payload.priority, (1...5).contains(prio) {
                try? repo.setItemPriority(id: item.id, priority: prio)
            }
            if let target = payload.targetPriceCents, target > 0 {
                try? repo.setItemTargetPrice(id: item.id, targetPriceCents: target)
            }
            let itemId = item.id
            await MainActor.run {
                self.onItemTracked(itemId)
            }
            sendJSON(connection: connection, status: "200 OK", body: [
                "ok": true,
                "duplicate": result.isDuplicate,
                "title": item.title,
                "price": item.formattedCurrentPrice
            ])
            return
        }

        sendJSON(connection: connection, status: "422 Unprocessable Entity", body: [
            "ok": false,
            "error": result.errorMessage ?? "Could not track item."
        ])
    }

    private func sendJSON(connection: NWConnection, status: String, body: [String: Any]) {
        let data = (try? JSONSerialization.data(withJSONObject: body)) ?? Data("{}".utf8)
        sendResponse(connection: connection, status: status, body: data)
    }

    private func sendResponse(connection: NWConnection, status: String, body: Data) {
        let headers = [
            "HTTP/1.1 \(status)",
            "Content-Type: application/json; charset=utf-8",
            "Content-Length: \(body.count)",
            "Access-Control-Allow-Origin: *",
            "Access-Control-Allow-Methods: GET, POST, OPTIONS",
            "Access-Control-Allow-Headers: Content-Type",
            "Connection: close",
            "",
            ""
        ].joined(separator: "\r\n")

        var packet = Data(headers.utf8)
        packet.append(body)
        connection.send(content: packet, completion: .contentProcessed { _ in
            connection.cancel()
        })
    }

    deinit {
        stop()
    }
}
