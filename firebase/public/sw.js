const CACHE_NAME = "pt-ledger-pwa-v21";
const APP_SHELL = [
  "/",
  "/index.html",
  "/styles.css?v=10",
  "/manifest.json",
  "/logo.png?v=2",
  "/js/env.js?v=8",
  "/js/crypto.js?v=7",
  "/js/db.js?v=7",
  "/js/export.js?v=6",
  "/js/app.js?v=17",
  "/admin/index.html",
  "/admin/styles.css?v=8",
  "/admin/app.js?v=7"
];

self.addEventListener("install", (event) => {
  event.waitUntil(
    caches.open(CACHE_NAME).then((cache) => cache.addAll(APP_SHELL)).catch(() => {})
  );
  self.skipWaiting();
});

self.addEventListener("activate", (event) => {
  event.waitUntil(
    caches.keys().then((keys) =>
      Promise.all(keys.filter((k) => k !== CACHE_NAME).map((k) => caches.delete(k)))
    )
  );
  self.clients.claim();
});

self.addEventListener("fetch", (event) => {
  const req = event.request;
  if (req.method !== "GET") return;
  const url = new URL(req.url);
  if (url.origin !== self.location.origin) return;

  event.respondWith(
    fetch(req, { cache: "no-cache" })
      .then((resp) => {
        if (resp && resp.status === 200) {
          const clone = resp.clone();
          caches.open(CACHE_NAME).then((cache) => cache.put(req, clone)).catch(() => {});
        }
        return resp;
      })
      .catch(() => caches.match(req).then((cached) => cached || caches.match("/index.html")))
  );
});
