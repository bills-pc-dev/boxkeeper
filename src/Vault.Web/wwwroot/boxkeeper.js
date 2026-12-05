// Small browser helpers for Boxkeeper's web version: the vault kept in IndexedDB, and handing files back to the person.
window.bk = (() => {
    const open = () => new Promise((res, rej) => {
        const r = indexedDB.open("boxkeeper", 1);
        r.onupgradeneeded = () => r.result.createObjectStore("kv");
        r.onsuccess = () => res(r.result);
        r.onerror = () => rej(r.error);
    });
    async function get(key) {
        try {
            const db = await open();
            return await new Promise(res => {
                const q = db.transaction("kv").objectStore("kv").get(key);
                q.onsuccess = () => res(q.result ?? null);
                q.onerror = () => res(null);
            });
        } catch { return null; }
    }
    async function set(key, value) {
        try {
            const db = await open();
            await new Promise((res, rej) => {
                const t = db.transaction("kv", "readwrite");
                t.objectStore("kv").put(value, key);
                t.oncomplete = res;
                t.onerror = () => rej(t.error);
            });
            if (navigator.storage && navigator.storage.persist) navigator.storage.persist();
            return true;
        } catch { return false; }
    }
    function download(name, bytes) {
        const url = URL.createObjectURL(new Blob([bytes], { type: "application/octet-stream" }));
        const a = document.createElement("a");
        a.href = url; a.download = name;
        document.body.appendChild(a); a.click(); a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 60000);
    }
    // The share sheet (Save to Files, AirDrop, Messages) where there is one, else a download.
    async function share(name, bytes) {
        const file = new File([bytes], name, { type: "application/octet-stream" });
        if (navigator.canShare && navigator.canShare({ files: [file] })) {
            try { await navigator.share({ files: [file] }); return "shared"; }
            catch (e) { if (e && e.name === "AbortError") return "cancelled"; }
        }
        download(name, bytes);
        return "downloaded";
    }
    async function copy(text) {
        try { await navigator.clipboard.writeText(text); return true; } catch { return false; }
    }
    const pick = id => document.getElementById(id)?.click();
    const top = () => window.scrollTo({ top: 0, behavior: "smooth" });
    return { get, set, download, share, copy, pick, top };
})();
