import AppKit
import DiscountReminderCore
import SwiftUI
import WebKit

private struct CapturedOfferRow: Identifiable, Hashable {
    var id: String { "\(seller)|\(priceCents)|\(url)" }
    let seller: String
    let priceCents: Int
    let currency: String
    let url: String

    var formattedPrice: String {
        CurrencyFormatter.formatCents(priceCents, currency: currency)
    }
}

private final class ComparisonWebViewController: ObservableObject {
    weak var webView: WKWebView?
    @Published var currentURLString: String
    @Published var isLoading = false
    @Published var canGoBack = false
    @Published var canGoForward = false
    @Published var statusText: String?
    @Published var isError = false
    @Published var capturedOffers: [CapturedOfferRow] = []
    @Published var capturedPageURL: String = ""

    init(initialURL: String) {
        self.currentURLString = initialURL
    }

    func navigate(to raw: String) {
        var str = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !str.isEmpty else { return }
        if !str.lowercased().hasPrefix("http://") && !str.lowercased().hasPrefix("https://") {
            str = "https://" + str
        }
        guard let url = URL(string: str) else { return }
        currentURLString = str
        webView?.load(URLRequest(url: url))
    }

    func goBack() { webView?.goBack() }
    func goForward() { webView?.goForward() }
    func reload() { webView?.reload() }

    func captureAllOffers() {
        guard let webView else { return }
        statusText = "Scanning page HTML for offers…"
        isError = false

        let js = """
        (function() {
          return {
            html: document.documentElement ? document.documentElement.outerHTML : '',
            url: location.href
          };
        })();
        """

        let fallbackURL = currentURLString
        webView.evaluateJavaScript(js) { [weak self] value, error in
            guard let self else { return }
            if let error {
                DispatchQueue.main.async {
                    self.isError = true
                    self.statusText = "Could not read page HTML: \(error.localizedDescription)"
                }
                return
            }

            let dict = value as? [String: Any]
            let html = (dict?["html"] as? String) ?? ""
            let pageURL = (dict?["url"] as? String) ?? fallbackURL

            guard !html.isEmpty else {
                DispatchQueue.main.async {
                    self.isError = true
                    self.statusText = "Page returned empty HTML. Wait for it to finish loading and retry."
                }
                return
            }

            let parsed = ComparisonPageOfferParser.parseOffers(html: html, pageURL: pageURL)
            let rows = parsed.map {
                CapturedOfferRow(
                    seller: $0.seller,
                    priceCents: $0.priceCents,
                    currency: $0.currency,
                    url: $0.url
                )
            }

            DispatchQueue.main.async {
                self.capturedPageURL = pageURL
                self.capturedOffers = rows
                if rows.isEmpty {
                    self.isError = true
                    self.statusText = "No offers detected on this page yet. Open a product comparison page with visible shop prices and retry."
                } else {
                    self.isError = false
                    self.statusText = "Captured \(rows.count) offer(s). Review below and click Import Offers."
                }
            }
        }
    }
}

private struct ComparisonWebViewRepresentable: NSViewRepresentable {
    @ObservedObject var controller: ComparisonWebViewController
    let initialURL: String

    func makeCoordinator() -> Coordinator {
        Coordinator(controller: controller)
    }

    func makeNSView(context: Context) -> WKWebView {
        let config = WKWebViewConfiguration()
        let webView = WKWebView(frame: .zero, configuration: config)
        webView.navigationDelegate = context.coordinator
        webView.customUserAgent = "Mozilla/5.0 (Macintosh; Intel Mac OS X 14_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15"
        controller.webView = webView
        if let url = URL(string: initialURL) {
            webView.load(URLRequest(url: url))
        }
        return webView
    }

    func updateNSView(_ nsView: WKWebView, context: Context) {}

    final class Coordinator: NSObject, WKNavigationDelegate {
        let controller: ComparisonWebViewController
        init(controller: ComparisonWebViewController) { self.controller = controller }

        func webView(_ webView: WKWebView, didStartProvisionalNavigation navigation: WKNavigation!) {
            controller.isLoading = true
            controller.currentURLString = webView.url?.absoluteString ?? controller.currentURLString
        }

        func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
            controller.isLoading = false
            controller.currentURLString = webView.url?.absoluteString ?? controller.currentURLString
            controller.canGoBack = webView.canGoBack
            controller.canGoForward = webView.canGoForward
        }

        func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
            controller.isLoading = false
        }

        func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
            controller.isLoading = false
        }
    }
}

public struct ComparisonCaptureSheet: View {
    let initialURL: String
    let referencePriceCents: Int?
    let referenceCurrency: String
    let quickLinks: [QuickSearchLink]
    let onImportOffers: ([(seller: String, priceCents: Int, currency: String, url: String)], String) -> Void
    let onClose: () -> Void
    @Environment(\.accentPalette) private var accent

    @StateObject private var controller: ComparisonWebViewController

    public init(
        initialURL: String,
        referencePriceCents: Int? = nil,
        referenceCurrency: String = "EUR",
        quickLinks: [QuickSearchLink] = [],
        onImportOffers: @escaping ([(seller: String, priceCents: Int, currency: String, url: String)], String) -> Void,
        onClose: @escaping () -> Void
    ) {
        self.initialURL = initialURL
        self.referencePriceCents = referencePriceCents
        self.referenceCurrency = referenceCurrency
        self.quickLinks = quickLinks
        self.onImportOffers = onImportOffers
        self.onClose = onClose
        _controller = StateObject(wrappedValue: ComparisonWebViewController(initialURL: initialURL))
    }

    public var body: some View {
        VStack(spacing: 0) {
            // Navigation Toolbar
            HStack(spacing: 8) {
                Button { controller.goBack() } label: {
                    Image(systemName: "chevron.left")
                }
                .buttonStyle(AppleGlassButtonStyle())
                .disabled(!controller.canGoBack)

                Button { controller.goForward() } label: {
                    Image(systemName: "chevron.right")
                }
                .buttonStyle(AppleGlassButtonStyle())
                .disabled(!controller.canGoForward)

                Button {
                    if controller.isLoading {
                        controller.webView?.stopLoading()
                        controller.isLoading = false
                    } else {
                        controller.reload()
                    }
                } label: {
                    Image(systemName: controller.isLoading ? "xmark" : "arrow.clockwise")
                }
                .buttonStyle(AppleGlassButtonStyle())
                .help(controller.isLoading ? "Stop loading" : "Reload page")

                TextField("https://www.ceneje.si/…", text: $controller.currentURLString)
                    .textFieldStyle(.roundedBorder)
                    .onSubmit {
                        controller.navigate(to: controller.currentURLString)
                    }

                Button("Capture All Offers") {
                    controller.captureAllOffers()
                }
                .buttonStyle(ApplePrimaryPillButtonStyle())

                Button("Close") {
                    onClose()
                }
                .buttonStyle(AppleGlassButtonStyle())
            }
            .padding(10)
            .background(.regularMaterial)

            // Quick Comparison Site Switcher
            if !quickLinks.isEmpty {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 6) {
                        Text("Jump to:")
                            .font(.system(size: 10.5, weight: .semibold))
                            .foregroundStyle(Color.secondary)
                        ForEach(quickLinks) { link in
                            Button(link.label) {
                                controller.navigate(to: link.url)
                            }
                            .buttonStyle(AppleGlassButtonStyle())
                        }
                    }
                    .padding(.horizontal, 12)
                    .padding(.vertical, 6)
                }
                .background(Color.primary.opacity(0.04))
            }

            if let status = controller.statusText {
                HStack(spacing: 8) {
                    Image(systemName: controller.isError ? "exclamationmark.triangle.fill" : "checkmark.circle.fill")
                        .foregroundStyle(controller.isError ? LiquidGlass.appleAmber : LiquidGlass.appleGreen)
                    Text(status)
                        .font(.system(size: 12))
                        .lineLimit(2)
                    Spacer()
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background((controller.isError ? LiquidGlass.appleAmber : LiquidGlass.appleGreen).opacity(0.14))
            }

            Divider()

            ComparisonWebViewRepresentable(controller: controller, initialURL: initialURL)

            if !controller.capturedOffers.isEmpty {
                Divider()
                capturedPreviewBar
            }
        }
        .frame(width: 980, height: 680)
    }

    private var capturedPreviewBar: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Label("Captured Offers (\(controller.capturedOffers.count))", systemImage: "list.bullet.rectangle")
                    .font(.system(size: 12.5, weight: .semibold))
                Spacer()
                Button("Import All into Compare") {
                    let tuples = controller.capturedOffers.map {
                        (seller: $0.seller, priceCents: $0.priceCents, currency: $0.currency, url: $0.url)
                    }
                    onImportOffers(tuples, controller.capturedPageURL)
                }
                .buttonStyle(ApplePrimaryPillButtonStyle())
            }

            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    ForEach(controller.capturedOffers) { row in
                        HStack(spacing: 8) {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(row.seller)
                                    .font(.system(size: 11, weight: .semibold))
                                    .lineLimit(1)
                                HStack(spacing: 5) {
                                    Text(row.formattedPrice)
                                        .font(.system(size: 12, weight: .bold, design: .rounded))
                                    if let badge = savingsLabel(for: row) {
                                        Text(badge)
                                            .font(.system(size: 9.5, weight: .bold))
                                            .foregroundStyle(LiquidGlass.appleGreen)
                                    }
                                }
                            }
                            Button {
                                onImportOffers(
                                    [(seller: row.seller, priceCents: row.priceCents, currency: row.currency, url: row.url)],
                                    controller.capturedPageURL
                                )
                            } label: {
                                Image(systemName: "plus.circle.fill")
                                    .foregroundStyle(accent.primary)
                                    .padding(4)
                                    .contentShape(Circle())
                            }
                            .buttonStyle(.plain)
                            .help("Import only this offer")
                        }
                        .padding(.horizontal, 10)
                        .padding(.vertical, 6)
                        .background(RoundedRectangle(cornerRadius: 8).fill(Color.primary.opacity(0.07)))
                    }
                }
            }
        }
        .padding(12)
        .background(.regularMaterial)
    }

    private func savingsLabel(for row: CapturedOfferRow) -> String? {
        guard let ref = referencePriceCents, ref > 0 else { return nil }
        let converted = CurrencyFormatter.convertCents(row.priceCents, from: row.currency, to: referenceCurrency)
        let diff = ref - converted
        guard diff > 0 else { return nil }
        let pct = Int(((Double(diff) * 100.0) / Double(ref)).rounded())
        return "-\(pct)%"
    }
}
