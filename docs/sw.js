/* FolderLock static site — offline shell.
 * The site is deliberately dependency-free. After one successful visit the
 * three pages and their local CSS/JS/images are served from this cache, even
 * when GitHub Pages is slow or unreachable. Navigation requests are answered
 * from cache immediately and refreshed in the background when possible.
 */
"use strict";

var CACHE_NAME = "folderlock-shell-2026-12-26-01";
var CORE = [
  "./",
  "index.html",
  "guide.html",
  "recovery.html",
  "offline.html",
  "assets/css/style.css",
  "assets/css/luminous.css",
  "assets/css/guide.css",
  "assets/css/obsidian.css",
  "assets/css/obsidian-guide.css",
  "assets/css/recovery-obsidian.css",
  "assets/js/main.js",
  "assets/js/guide.js",
  "assets/js/sw-register.js",
  "assets/img/brandmark.png",
  "assets/img/icon-256.png",
  "assets/img/favicon.ico",
  "assets/img/app-empty.png",
  "assets/img/app-locked.png",
  "assets/img/app-unlock.png"
];

function timedFetch(request, timeoutMs) {
  return new Promise(function (resolve) {
    var settled = false;
    function finish(value) {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      resolve(value);
    }
    var timer = setTimeout(function () { finish(null); }, timeoutMs);
    fetch(request).then(finish).catch(function () { finish(null); });
  });
}

self.addEventListener("install", function (event) {
  event.waitUntil(
    caches.open(CACHE_NAME)
      .then(function (cache) { return cache.addAll(CORE); })
      .then(function () { return self.skipWaiting(); })
  );
});

self.addEventListener("activate", function (event) {
  event.waitUntil(
    caches.keys()
      .then(function (keys) {
        return Promise.all(keys.map(function (key) {
          if (key.indexOf("folderlock-shell-") === 0 && key !== CACHE_NAME) {
            return caches.delete(key);
          }
        }));
      })
      .then(function () { return self.clients.claim(); })
  );
});

self.addEventListener("fetch", function (event) {
  var request = event.request;
  if (request.method !== "GET") return;

  var url;
  try { url = new URL(request.url); } catch (e) { return; }
  if (url.origin !== self.location.origin) return;
  if (request.headers.has("range")) return;

  if (request.mode === "navigate") {
    event.respondWith((async function () {
      var cache = await caches.open(CACHE_NAME);
      var cached = await cache.match(request, { ignoreSearch: true });
      var update = timedFetch(request, 6000).then(function (response) {
        if (response && response.ok) cache.put(request, response.clone());
        return response;
      });

      if (cached) {
        event.waitUntil(update.catch(function () {}));
        return cached;
      }
      var fresh = await update;
      if (fresh) return fresh;
      return (await cache.match("offline.html")) ||
        new Response("<!doctype html><meta charset=\"utf-8\"><title>FolderLock</title><p>当前网络不可用，请恢复网络后刷新。</p>", {
          status: 503,
          headers: { "Content-Type": "text/html; charset=utf-8" }
        });
    })());
    return;
  }

  event.respondWith((async function () {
    var cache = await caches.open(CACHE_NAME);
    var cached = await cache.match(request, { ignoreSearch: true });
    var isDownload = url.pathname.indexOf("/downloads/") !== -1;
    var update = timedFetch(request, 8000).then(function (response) {
      if (response && response.ok && !isDownload) cache.put(request, response.clone());
      return response;
    });

    if (cached) {
      event.waitUntil(update.catch(function () {}));
      return cached;
    }
    var fresh = await update;
    if (fresh) return fresh;
    return new Response("", { status: 504, statusText: "Offline" });
  })());
});
