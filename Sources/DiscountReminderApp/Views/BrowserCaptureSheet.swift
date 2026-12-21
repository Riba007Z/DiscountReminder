import AppKit
import DiscountReminderCore
import SwiftUI
import WebKit

private final class WebViewController: ObservableObject {
    weak var webView: WKWebView?
    @Published var currentURLString: String
    @Published var isLoading = false
    @Published var canGoBack = false
    @Published var canGoForward = false
    @Published var statusText: String?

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
        webView?.load(URLRequest(url: url))
    }

    func goBack() { webView?.goBack() }
    func goForward() { webView?.goForward() }
    func reload() { webView?.reload() }

    func captureCurrentPage(completion: @escaping (String, ProductFetchResult) -> Void) {
        guard let webView else { return }
        let js = """
        (function() {
          const parseCents = (raw) => {
            if (!raw) return null;
            const s = String(raw).replace(/\\u00a0/g, ' ').trim();
            const m = s.match(/(\\d{1,3}(?:[.,\\s]\\d{3})+|\\d+)(?:[.,](\\d{1,2}))?/);
            if (!m) return null;
            const whole = m[1].replace(/[.,\\s]/g, '');
            const frac = (m[2] || '00').padEnd(2, '0');
            const cents = parseInt(whole, 10) * 100 + parseInt(frac, 10);
            return Number.isFinite(cents) && cents > 0 ? cents : null;
          };
          let title = null, priceCents = null, currency = 'EUR', imageUrl = null, ean = null;
          for (const script of document.querySelectorAll('script[type="application/ld+json"]')) {
            try {
              const data = JSON.parse(script.textContent || '');
              const queue = Array.isArray(data) ? [...data] : [data];
              while (queue.length) {
                const node = queue.shift();
                if (!node || typeof node !== 'object') continue;
                if (Array.isArray(node['@graph'])) queue.push(...node['@graph']);
                const t = Array.isArray(node['@type']) ? node['@type'].join(',') : String(node['@type'] || '');
                if (/Product/i.test(t)) {
                  if (!title && node.name) title = String(node.name).trim();
                  if (!ean && (node.gtin13 || node.gtin || node.ean)) ean = String(node.gtin13 || node.gtin || node.ean);
                  if (!imageUrl && node.image) {
                    imageUrl = Array.isArray(node.image) ? node.image[0] : (typeof node.image === 'object' ? node.image.url : node.image);
                  }
                  const offers = Array.isArray(node.offers) ? node.offers[0] : node.offers;
                  if (offers) {
                    const p = offers.price ?? offers.lowPrice ?? offers.priceSpecification?.price;
                    const parsed = parseCents(p);
                    if (parsed && !priceCents) priceCents = parsed;
                    if (offers.priceCurrency) currency = String(offers.priceCurrency).toUpperCase();
                  }
                }
              }
            } catch {}
          }
          if (!title) {
            title = document.querySelector('#productTitle')?.textContent?.trim()
              || document.querySelector('meta[property="og:title"]')?.content
              || document.querySelector('h1')?.textContent?.trim()
              || document.title;
          }
          if (!imageUrl) {
            imageUrl = document.querySelector('#landingImage')?.getAttribute('data-old-hires')
              || document.querySelector('#landingImage')?.src
              || document.querySelector('meta[property="og:image"]')?.content
              || null;
          }
          if (!priceCents) {
            const metaPrice = document.querySelector('meta[property="product:price:amount"], meta[itemprop="price"]')?.content;
            priceCents = parseCents(metaPrice);
            const metaCur = document.querySelector('meta[property="product:price:currency"], meta[itemprop="priceCurrency"]')?.content;
            if (metaCur) currency = metaCur.toUpperCase();
          }
          if (!priceCents) {
            const selectors = [
              '.priceToPay .a-offscreen',
              '#corePriceDisplay_desktop_feature_div .a-offscreen',
              '.price-box .price',
              '[data-price-amount]',
              '.product-price',
              '.price__current',
              '.price'
            ];
            for (const sel of selectors) {
              const el = document.querySelector(sel);
              if (!el) continue;
              const raw = el.getAttribute('data-price-amount') || el.textContent;
              const parsed = parseCents(raw);
              if (parsed) {
                priceCents = parsed;
                if (raw && raw.includes('$')) currency = 'USD';
                else if (raw && raw.includes('£')) currency = 'GBP';
                break;
              }
            }
          }
          return { url: location.href, title, priceCents, currency, imageUrl, ean };
        })();
        """

        webView.evaluateJavaScript(js) { value, error in
            if let error {
                DispatchQueue.main.async {
                    self.statusText = "Capture failed: \(error.localizedDescription)"
                }
                return
            }
            guard let dict = value as? [String: Any],
                  let url = dict["url"] as? String else {
                DispatchQueue.main.async {
                    self.statusText = "Could not read page contents."
                }
                return
            }
            let title = (dict["title"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            let priceCents = (dict["priceCents"] as? NSNumber)?.intValue
            let currency = (dict["currency"] as? String) ?? "EUR"
            let imageUrl = dict["imageUrl"] as? String
            let ean = dict["ean"] as? String

            DispatchQueue.main.async {
                guard let priceCents, priceCents > 0, !title.isEmpty else {
                    self.statusText = "No price detected on this page yet. Open a product page and retry."
                    return
                }
                let result = ProductFetchResult.success(
                    title: title,
                    imageUrl: imageUrl,
                    currentPriceCents: priceCents,
                    currency: currency,
                    ean: ean
                )
                completion(url, result)
            }
        }
    }
}

private struct WebViewRepresentable: NSViewRepresentable {
    @ObservedObject var controller: WebViewController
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
        let controller: WebViewController
        init(controller: WebViewController) { self.controller = controller }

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

public struct BrowserCaptureSheet: View {
    let initialURL: String
    let onCapture: (String, ProductFetchResult) -> Void
    let onClose: () -> Void

    @StateObject private var controller: WebViewController

    public init(
        initialURL: String,
        onCapture: @escaping (String, ProductFetchResult) -> Void,
        onClose: @escaping () -> Void
    ) {
        self.initialURL = initialURL
        self.onCapture = onCapture
        self.onClose = onClose
        _controller = StateObject(wrappedValue: WebViewController(initialURL: initialURL))
    }

    public var body: some View {
        VStack(spacing: 0) {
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

                TextField("https://…", text: $controller.currentURLString)
                    .textFieldStyle(.roundedBorder)
                    .onSubmit {
                        controller.navigate(to: controller.currentURLString)
                    }

                Button("Capture Current Page") {
                    controller.captureCurrentPage(completion: onCapture)
                }
                .buttonStyle(ApplePrimaryPillButtonStyle())

                Button("Close") {
                    onClose()
                }
                .buttonStyle(AppleGlassButtonStyle())
            }
            .padding(10)
            .background(.regularMaterial)

            if let status = controller.statusText {
                HStack {
                    Image(systemName: "info.circle.fill")
                        .foregroundStyle(LiquidGlass.appleAmber)
                    Text(status)
                        .font(.system(size: 12))
                    Spacer()
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(LiquidGlass.appleAmber.opacity(0.14))
            }

            Divider()

            WebViewRepresentable(controller: controller, initialURL: initialURL)
        }
        .frame(width: 960, height: 640)
    }
}
