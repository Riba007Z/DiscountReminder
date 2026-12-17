const BRIDGE = "http://127.0.0.1:47891";

function extractProductFromPage() {
  const parsePriceCents = (raw) => {
    if (!raw) return null;
    const str = String(raw).replace(/\u00a0/g, " ").trim();
    const m = str.match(/(\d{1,3}(?:[.\s]\d{3})+|\d+)(?:[,.](\d{1,2}))?/);
    if (!m) return null;
    const whole = m[1].replace(/[.\s]/g, "");
    const frac = (m[2] || "00").padEnd(2, "0");
    const cents = parseInt(whole, 10) * 100 + parseInt(frac, 10);
    return Number.isFinite(cents) && cents > 0 ? cents : null;
  };

  let title = null;
  let priceCents = null;
  let currency = "EUR";
  let imageUrl = null;

  // 1. JSON-LD Product / ProductGroup
  for (const script of document.querySelectorAll('script[type="application/ld+json"]')) {
    try {
      const data = JSON.parse(script.textContent || "");
      const queue = Array.isArray(data) ? [...data] : [data];
      while (queue.length > 0) {
        const node = queue.shift();
        if (!node || typeof node !== "object") continue;
        if (Array.isArray(node["@graph"])) queue.push(...node["@graph"]);
        const t = Array.isArray(node["@type"]) ? node["@type"].join(",") : String(node["@type"] || "");
        if (/Product/i.test(t)) {
          if (!title && node.name) title = String(node.name).trim();
          if (!imageUrl && node.image) {
            imageUrl = Array.isArray(node.image) ? node.image[0] : (typeof node.image === "object" ? node.image.url : node.image);
          }
          const offers = Array.isArray(node.offers) ? node.offers[0] : node.offers;
          if (offers) {
            const p = offers.price ?? offers.lowPrice ?? offers.priceSpecification?.price;
            const parsed = parsePriceCents(p);
            if (parsed && !priceCents) priceCents = parsed;
            if (offers.priceCurrency) currency = String(offers.priceCurrency).toUpperCase();
          }
        }
      }
    } catch {}
  }

  // 2. OpenGraph & Meta tags
  if (!title) {
    title = document.querySelector('meta[property="og:title"]')?.content
      || document.querySelector("h1")?.textContent
      || document.title;
  }
  if (!imageUrl) {
    imageUrl = document.querySelector('meta[property="og:image"]')?.content || null;
  }
  if (!priceCents) {
    const metaPrice = document.querySelector('meta[property="product:price:amount"], meta[itemprop="price"]')?.content;
    priceCents = parsePriceCents(metaPrice);
    const metaCur = document.querySelector('meta[property="product:price:currency"], meta[itemprop="priceCurrency"]')?.content;
    if (metaCur) currency = metaCur.toUpperCase();
  }

  // 3. Common store DOM selectors (Amazon, BigBang, Mimovrste, WooCommerce, Bolha)
  if (!priceCents) {
    const selectors = [
      ".priceToPay .a-offscreen",
      "#corePriceDisplay_desktop_feature_div .a-offscreen",
      ".price-box .price",
      "[data-price-amount]",
      ".product-price",
      ".price__current",
      ".price"
    ];
    for (const sel of selectors) {
      const el = document.querySelector(sel);
      if (!el) continue;
      const val = el.getAttribute("data-price-amount") || el.textContent;
      const parsed = parsePriceCents(val);
      if (parsed) {
        priceCents = parsed;
        if (val && val.includes("$")) currency = "USD";
        else if (val && val.includes("£")) currency = "GBP";
        break;
      }
    }
  }

  return {
    url: location.href,
    title: title ? title.trim() : document.title,
    priceCents,
    currency,
    imageUrl
  };
}

function formatPrice(cents, currency) {
  if (!cents) return "App will fetch price";
  const val = (cents / 100).toFixed(2).replace(".", ",");
  const sym = currency === "USD" ? "$" : currency === "GBP" ? "£" : "€";
  return currency === "EUR" ? `${val} ${sym}` : `${sym}${val}`;
}

async function init() {
  const connEl = document.getElementById("connStatus");
  const titleEl = document.getElementById("prodTitle");
  const priceEl = document.getElementById("prodPrice");
  const sendBtn = document.getElementById("sendBtn");
  const statusEl = document.getElementById("status");
  const categoryEl = document.getElementById("category");
  const groupEl = document.getElementById("group");
  const priorityEl = document.getElementById("priority");
  const targetPriceEl = document.getElementById("targetPrice");

  let appOnline = false;
  try {
    const r = await fetch(`${BRIDGE}/health`);
    appOnline = r.ok;
  } catch {}

  if (appOnline) {
    try {
      const gr = await fetch(`${BRIDGE}/groups`);
      if (gr.ok) {
        const gdata = await gr.json();
        if (Array.isArray(gdata.groups)) {
          for (const g of gdata.groups) {
            const opt = document.createElement("option");
            opt.value = String(g.id);
            opt.textContent = `Group: ${g.name}`;
            groupEl.appendChild(opt);
          }
        }
      }
    } catch {}
  }

  connEl.textContent = appOnline ? "● App connected" : "○ App not running";
  connEl.style.color = appOnline ? "#10b981" : "#f87171";

  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (!tab?.id || !tab.url?.startsWith("http")) {
    titleEl.textContent = "Open a product page first.";
    return;
  }

  let extracted = { url: tab.url, title: tab.title || tab.url, priceCents: null, currency: "EUR", imageUrl: null };
  try {
    const [res] = await chrome.scripting.executeScript({
      target: { tabId: tab.id },
      func: extractProductFromPage
    });
    if (res?.result) extracted = res.result;
  } catch {}

  titleEl.textContent = extracted.title;
  priceEl.textContent = formatPrice(extracted.priceCents, extracted.currency);
  sendBtn.disabled = !appOnline;

  sendBtn.addEventListener("click", async () => {
    sendBtn.disabled = true;
    statusEl.className = "status";
    statusEl.textContent = "Sending to DiscountReminder...";
    try {
      const groupId = groupEl.value ? parseInt(groupEl.value, 10) : null;
      const priority = priorityEl.value ? parseInt(priorityEl.value, 10) : 0;
      const targetVal = parseFloat(targetPriceEl.value);
      const targetPriceCents = Number.isFinite(targetVal) && targetVal > 0 ? Math.round(targetVal * 100) : null;

      const resp = await fetch(`${BRIDGE}/track`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          ...extracted,
          category: categoryEl.value,
          groupId,
          priority,
          targetPriceCents
        })
      });
      const data = await resp.json();
      if (resp.ok && data.ok) {
        statusEl.className = "status ok";
        statusEl.textContent = data.duplicate
          ? `Already tracked (${data.price}) — opened in app.`
          : `✓ Tracked at ${data.price}!`;
      } else {
        statusEl.className = "status err";
        statusEl.textContent = data.error || "Could not track this page.";
        sendBtn.disabled = false;
      }
    } catch {
      statusEl.className = "status err";
      statusEl.textContent = "Make sure DiscountReminder is running.";
      sendBtn.disabled = false;
    }
  });
}

init();
