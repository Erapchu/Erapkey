// Browser services for Erapkey Web: storage, clipboard and user activity. Called from .NET (BrowserStorage.cs).
window.erapkey = (() => {
    const prefix = 'erapkey.';
    const dbName = 'erapkey';
    const storeName = 'files';
    // Prefix of the caches of the published service worker (service-worker.published.js).
    const cachePrefix = 'erapkey-offline-';

    function openDb() {
        return new Promise((resolve, reject) => {
            const request = indexedDB.open(dbName, 1);
            request.onupgradeneeded = () => request.result.createObjectStore(storeName);
            request.onsuccess = () => resolve(request.result);
            request.onerror = () => reject(request.error);
        });
    }

    async function withStore(mode, action) {
        const db = await openDb();
        try {
            return await new Promise((resolve, reject) => {
                const transaction = db.transaction(storeName, mode);
                const request = action(transaction.objectStore(storeName));
                transaction.oncomplete = () => resolve(request.result);
                transaction.onerror = () => reject(transaction.error);
                transaction.onabort = () => reject(transaction.error);
            });
        } finally {
            db.close();
        }
    }

    let lastActivity = Date.now();
    for (const type of ['pointerdown', 'keydown', 'wheel', 'touchstart', 'scroll']) {
        addEventListener(type, () => lastActivity = Date.now(), { passive: true, capture: true });
    }

    // A page restored from the back/forward cache would still hold the unlocked vault: start over instead.
    addEventListener('pageshow', event => {
        if (event.persisted) {
            location.reload();
        }
    });

    return {
        get: key => localStorage.getItem(prefix + key),
        set: (key, value) => localStorage.setItem(prefix + key, value),
        remove: key => localStorage.removeItem(prefix + key),
        sessionGet: key => sessionStorage.getItem(prefix + key),
        sessionSet: (key, value) => sessionStorage.setItem(prefix + key, value),
        sessionRemove: key => sessionStorage.removeItem(prefix + key),

        readFile: async key => (await withStore('readonly', store => store.get(key))) ?? null,
        writeFile: (key, bytes) => withStore('readwrite', store => store.put(bytes, key)),

        idleSeconds: () => (Date.now() - lastActivity) / 1000,
        isOnline: () => navigator.onLine,
        copy: async text => {
            try {
                await navigator.clipboard.writeText(text);
                return;
            } catch {
                // Not a secure context (http on a local network), no focus or no permission: the old way below.
            }
            const area = document.createElement('textarea');
            area.value = text;
            area.setAttribute('readonly', '');
            area.style.position = 'fixed';
            area.style.opacity = '0';
            document.body.appendChild(area);
            area.select();
            const copied = document.execCommand('copy');
            area.remove();
            if (!copied) {
                throw new Error('Copy failed');
            }
        },

        // Removes everything Erapkey Web keeps in this browser: the vault copy, the Yandex session,
        // settings and the offline copy of the application.
        forgetDevice: async () => {
            for (const key of Object.keys(localStorage)) {
                if (key.startsWith(prefix)) {
                    localStorage.removeItem(key);
                }
            }
            for (const key of Object.keys(sessionStorage)) {
                if (key.startsWith(prefix)) {
                    sessionStorage.removeItem(key);
                }
            }
            await new Promise(resolve => {
                const request = indexedDB.deleteDatabase(dbName);
                request.onsuccess = request.onerror = request.onblocked = () => resolve();
            });
            if ('caches' in window) {
                for (const key of await caches.keys()) {
                    if (key.startsWith(cachePrefix)) {
                        await caches.delete(key);
                    }
                }
            }
            if ('serviceWorker' in navigator) {
                for (const registration of await navigator.serviceWorker.getRegistrations()) {
                    if (registration.scope === document.baseURI) {
                        await registration.unregister();
                    }
                }
            }
        }
    };
})();
