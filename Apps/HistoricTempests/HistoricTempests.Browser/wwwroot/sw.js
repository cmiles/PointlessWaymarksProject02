// Service Worker for HistoricTempests PWA installability
const CACHE_NAME = 'historictempests-pwa-v3';
const PRECACHE_FILES = [
    'index.html',
    'manifest.json',
    'icon-192.png',
    'icon-512.png'
];

function getScopeUrl() {
    return (self.registration && self.registration.scope)
        ? self.registration.scope
        : new URL('./', self.location.href).href;
}

function getIndexUrl() {
    return new URL('index.html', getScopeUrl()).href;
}

self.addEventListener('install', (event) => {
    event.waitUntil(
        caches.open(CACHE_NAME).then(async (cache) => {
            const scope = getScopeUrl();
            await Promise.allSettled(
                PRECACHE_FILES.map((file) => cache.add(new URL(file, scope).href))
            );
        }).then(() => self.skipWaiting())
    );
});

self.addEventListener('activate', (event) => {
    event.waitUntil(
        caches.keys().then((keys) => {
            return Promise.all(
                keys.map((key) => {
                    if (key !== CACHE_NAME) {
                        return caches.delete(key);
                    }
                    return Promise.resolve(false);
                })
            );
        }).then(() => self.clients.claim())
    );
});

self.addEventListener('fetch', (event) => {
    if (event.request.method !== 'GET') return;
    if (event.request.cache === 'only-if-cached' && event.request.mode !== 'same-origin') return;

    const url = new URL(event.request.url);
    if (url.origin !== self.location.origin) return;

    // Navigation requests (launching PWA, directory URLs, or reloading index.html)
    if (event.request.mode === 'navigate') {
        const indexUrl = getIndexUrl();
        const scopePath = new URL(getScopeUrl()).pathname.replace(/\/$/, '');
        const lastSegment = url.pathname.split('/').pop() || '';
        const isDirectory = url.pathname.endsWith('/') ||
            (scopePath && url.pathname === scopePath) ||
            !lastSegment.includes('.');

        const requestToFetch = isDirectory ? indexUrl : event.request;

        event.respondWith((async () => {
            try {
                let response = await fetch(requestToFetch);
                if (response && response.status === 404 && requestToFetch !== indexUrl) {
                    response = await fetch(indexUrl);
                }
                if (response && response.ok && response.type === 'basic') {
                    const cacheCopy = response.clone();
                    caches.open(CACHE_NAME).then((cache) => cache.put(indexUrl, cacheCopy)).catch(() => { });
                }
                if (response) return response;
            } catch (e) {
                // Network failure or aborted navigation — fall back to cached shell below
            }

            const cached = (await caches.match(event.request)) || (await caches.match(indexUrl));
            return cached || Response.error();
        })());
        return;
    }

    // Default network-first handler for same-origin assets (ensures latest WASM / data is always loaded)
    event.respondWith((async () => {
        try {
            const response = await fetch(event.request);
            if (response) return response;
        } catch (e) {
            // Fall through to cache lookup
        }

        const cached = await caches.match(event.request);
        return cached || Response.error();
    })());
});
