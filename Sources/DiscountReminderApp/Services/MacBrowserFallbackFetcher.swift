import AppKit
import DiscountReminderCore
import Foundation
import WebKit

/// Fetches a product page inside an offscreen `WKWebView` when direct HTTP requests are blocked
/// or fail to parse dynamic content. Never bypasses CAPTCHAs or anti-bot challenges — if a challenge
/// marker is detected, immediately returns `nil`.
public final class MacBrowserFallbackFetcher: BrowserFallbackFetcher, @unchecked Sendable {
    private static let defaultTimeoutSeconds: TimeInterval = 12
    private static let userAgent = "Mozilla/5.0 (Macintosh; Intel Mac OS X 14_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15"

    private let timeoutSeconds: TimeInterval

    public init(timeoutSeconds: TimeInterval = 12) {
        self.timeoutSeconds = max(1, timeoutSeconds)
    }

    public func fetchViaHiddenBrowser(url: URL) async -> ProductFetchResult? {
        guard let scheme = url.scheme?.lowercased(), scheme == "http" || scheme == "https" else {
            return nil
        }
        guard !Task.isCancelled else {
            return nil
        }
        return await runFetch(url: url)
    }

    @MainActor
    private func runFetch(url: URL) async -> ProductFetchResult? {
        let session = HiddenBrowserFetchSession(timeoutSeconds: timeoutSeconds, userAgent: Self.userAgent)
        return await session.fetch(url: url)
    }
}

@MainActor
private final class HiddenBrowserFetchSession: NSObject, WKNavigationDelegate {
    private let timeoutSeconds: TimeInterval
    private let userAgent: String

    private var webView: WKWebView?
    private var continuation: CheckedContinuation<ProductFetchResult?, Never>?
    private var timeoutTask: Task<Void, Never>?
    private var evalTask: Task<Void, Never>?
    private var isCompleted = false
    private var hasScheduledEvaluation = false

    init(timeoutSeconds: TimeInterval, userAgent: String) {
        self.timeoutSeconds = timeoutSeconds
        self.userAgent = userAgent
        super.init()
    }

    func fetch(url: URL) async -> ProductFetchResult? {
        await withCheckedContinuation { continuation in
            self.continuation = continuation

            let config = WKWebViewConfiguration()
            config.websiteDataStore = .nonPersistent()

            let view = WKWebView(frame: NSRect(x: 0, y: 0, width: 1280, height: 900), configuration: config)
            view.navigationDelegate = self
            view.customUserAgent = userAgent
            self.webView = view

            self.timeoutTask = Task { @MainActor [weak self] in
                let delayNs = UInt64((self?.timeoutSeconds ?? 12) * 1_000_000_000)
                do {
                    try await Task.sleep(nanoseconds: delayNs)
                } catch {
                    return
                }
                guard !Task.isCancelled else { return }
                self?.finish(with: nil)
            }

            var request = URLRequest(url: url, timeoutInterval: timeoutSeconds)
            request.setValue(userAgent, forHTTPHeaderField: "User-Agent")
            view.load(request)
        }
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        guard !isCompleted, !hasScheduledEvaluation else { return }
        hasScheduledEvaluation = true
        scheduleEvaluation(attempt: 0, delayNanoseconds: 600_000_000)
    }

    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        finish(with: nil)
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        finish(with: nil)
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        finish(with: nil)
    }

    private func scheduleEvaluation(attempt: Int, delayNanoseconds: UInt64) {
        evalTask?.cancel()
        evalTask = Task { @MainActor [weak self] in
            do {
                try await Task.sleep(nanoseconds: delayNanoseconds)
            } catch {
                return
            }
            guard !Task.isCancelled else { return }
            self?.evaluatePage(attempt: attempt)
        }
    }

    private func evaluatePage(attempt: Int) {
        guard !isCompleted, let webView else { return }
        webView.evaluateJavaScript(Self.extractionScript) { [weak self] value, error in
            let hasError = (error != nil)
            let dict = value as? [String: Any]
            let hasValidDict = (dict != nil)
            let isBlocked = (dict?["blocked"] as? Bool) == true || (dict?["blocked"] as? NSNumber)?.boolValue == true
            let title = (dict?["title"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            let priceCents = (dict?["priceCents"] as? NSNumber)?.intValue
            let currency = ((dict?["currency"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines))
                .flatMap { $0.isEmpty ? nil : $0.uppercased() } ?? "EUR"
            let imageUrl = dict?["imageUrl"] as? String
            let ean = dict?["ean"] as? String
            let isInStock = (dict?["isInStock"] as? NSNumber)?.boolValue ?? (dict?["isInStock"] as? Bool) ?? true

            Task { @MainActor [weak self] in
                guard let self, !self.isCompleted else { return }
                // Never bypass CAPTCHAs or anti-bot challenges.
                if hasError || !hasValidDict || isBlocked {
                    self.finish(with: nil)
                    return
                }

                if let priceCents, priceCents > 0, !title.isEmpty {
                    let result = ProductFetchResult.success(
                        title: title,
                        imageUrl: imageUrl,
                        currentPriceCents: priceCents,
                        currency: currency,
                        ean: ean,
                        isInStock: isInStock
                    )
                    self.finish(with: result)
                    return
                }

                if attempt == 0 {
                    self.scheduleEvaluation(attempt: 1, delayNanoseconds: 1_500_000_000)
                } else {
                    self.finish(with: nil)
                }
            }
        }
    }

    private func finish(with result: ProductFetchResult?) {
        guard !isCompleted else { return }
        isCompleted = true

        timeoutTask?.cancel()
        timeoutTask = nil

        evalTask?.cancel()
        evalTask = nil

        webView?.stopLoading()
        webView?.navigationDelegate = nil
        webView = nil

        let pending = continuation
        continuation = nil
        pending?.resume(returning: result)
    }

    private static let extractionScript = """
    (function() {
      const pageTitle = String(document.title || '');
      const html = (document.documentElement && document.documentElement.outerHTML) ? String(document.documentElement.outerHTML) : '';
      const lowerTitle = pageTitle.toLowerCase();
      const lowerHtml = html.toLowerCase();
      const markers = [
        'just a moment',
        'attention required',
        'robot check',
        'cf-turnstile',
        'validatecaptcha',
        'captchacharacters'
      ];
      for (const marker of markers) {
        if (lowerTitle.includes(marker) || lowerHtml.includes(marker)) {
          return { blocked: true };
        }
      }

      const parseCents = (raw) => {
        if (raw === null || raw === undefined) return null;
        const s = String(raw).replace(/\\u00a0/g, ' ').trim();
        const m = s.match(/(\\d{1,3}(?:[.,\\s]\\d{3})+|\\d+)(?:[.,](\\d{1,2}))?/);
        if (!m) return null;
        const whole = m[1].replace(/[.,\\s]/g, '');
        const frac = (m[2] || '00').padEnd(2, '0');
        const cents = parseInt(whole, 10) * 100 + parseInt(frac, 10);
        return Number.isFinite(cents) && cents > 0 ? cents : null;
      };

      const detectCurrency = (raw, fallback) => {
        if (!raw) return fallback;
        const s = String(raw);
        if (s.includes('$') || /\\bUSD\\b/i.test(s)) return 'USD';
        if (s.includes('£') || /\\bGBP\\b/i.test(s)) return 'GBP';
        if (s.includes('€') || /\\bEUR\\b/i.test(s)) return 'EUR';
        return fallback;
      };

      let title = null;
      let priceCents = null;
      let currency = 'EUR';
      let imageUrl = null;
      let ean = null;
      let isInStock = true;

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
              if (!ean && (node.gtin13 || node.gtin12 || node.gtin || node.ean)) {
                ean = String(node.gtin13 || node.gtin12 || node.gtin || node.ean).trim();
              }
              if (!imageUrl && node.image) {
                imageUrl = Array.isArray(node.image)
                  ? String(node.image[0] || '')
                  : (typeof node.image === 'object' ? String(node.image.url || '') : String(node.image));
                if (!imageUrl) imageUrl = null;
              }
              const offersList = Array.isArray(node.offers) ? node.offers : (node.offers ? [node.offers] : []);
              for (const offer of offersList) {
                if (!offer || typeof offer !== 'object') continue;
                if (offer.availability) {
                  const avail = String(offer.availability).toLowerCase();
                  if (avail.includes('outofstock') || avail.includes('soldout') || avail.includes('discontinued')) {
                    isInStock = false;
                  }
                }
                const p = offer.price ?? offer.lowPrice ?? (offer.priceSpecification && offer.priceSpecification.price);
                const parsed = parseCents(p);
                if (parsed && !priceCents) priceCents = parsed;
                if (offer.priceCurrency) currency = String(offer.priceCurrency).toUpperCase();
              }
            }
          }
        } catch (err) {
          // Ignore malformed JSON-LD blocks
        }
      }

      if (!title) {
        title = document.querySelector('#productTitle')?.textContent?.trim()
          || document.querySelector('meta[property="og:title"]')?.content?.trim()
          || document.querySelector('h1')?.textContent?.trim()
          || pageTitle.trim()
          || null;
      }

      if (!imageUrl) {
        imageUrl = document.querySelector('#landingImage')?.getAttribute('data-old-hires')
          || document.querySelector('#landingImage')?.src
          || document.querySelector('meta[property="og:image"]')?.content
          || document.querySelector('meta[name="twitter:image"]')?.content
          || null;
      }

      if (!priceCents) {
        const metaPrice = document.querySelector('meta[property="product:price:amount"], meta[property="og:price:amount"], meta[itemprop="price"], meta[name="price"]')?.content;
        const parsedMeta = parseCents(metaPrice);
        if (parsedMeta) {
          priceCents = parsedMeta;
          const metaCur = document.querySelector('meta[property="product:price:currency"], meta[property="og:price:currency"], meta[itemprop="priceCurrency"], meta[name="priceCurrency"]')?.content;
          if (metaCur) currency = String(metaCur).toUpperCase();
        }
      }

      if (!priceCents) {
        const selectors = [
          '.priceToPay .a-offscreen',
          '#corePriceDisplay_desktop_feature_div .a-offscreen',
          '#corePrice_feature_div .a-offscreen',
          '.price-box .price',
          '[data-price-amount]',
          '.product-price',
          '.price__current',
          '.price-current',
          '.current-price',
          '.price'
        ];
        for (const sel of selectors) {
          const el = document.querySelector(sel);
          if (!el) continue;
          const raw = el.getAttribute('data-price-amount') || el.textContent;
          const parsed = parseCents(raw);
          if (parsed) {
            priceCents = parsed;
            currency = detectCurrency(raw, currency);
            break;
          }
        }
      }

      return { blocked: false, title, priceCents, currency, imageUrl, ean, isInStock };
    })();
    """
}
