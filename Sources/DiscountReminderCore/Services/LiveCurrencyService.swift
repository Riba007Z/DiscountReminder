import Foundation

public enum LiveCurrencyService {
    private static let endpointURL = URL(string: "https://api.frankfurter.app/latest?from=EUR&to=USD,GBP")!

    private struct FrankfurterResponse: Decodable {
        let rates: [String: Double]
    }

    /// Fetches live EUR -> USD and EUR -> GBP exchange rates from the Frankfurter API
    /// and updates `CurrencyFormatter`. Fails silently and returns `false` if offline.
    public static func refreshRates(session: URLSession = .shared) async -> Bool {
        var req = URLRequest(url: endpointURL, timeoutInterval: 6)
        req.httpMethod = "GET"
        req.setValue("application/json", forHTTPHeaderField: "Accept")

        do {
            let (data, response) = try await session.data(for: req)
            if let http = response as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
                return false
            }

            let decoded = try JSONDecoder().decode(FrankfurterResponse.self, from: data)
            guard let usd = decoded.rates["USD"],
                  let gbp = decoded.rates["GBP"],
                  usd > 0, gbp > 0 else {
                return false
            }

            CurrencyFormatter.updateLiveRates(eurToUsd: usd, eurToGbp: gbp)
            return true
        } catch {
            return false
        }
    }
}
