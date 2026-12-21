const databaseName = "coffre-vault";
const storeName = "encrypted-vault";
const recordKey = "primary";

function openDatabase() {
    return new Promise((resolve, reject) => {
        const request = indexedDB.open(databaseName, 1);
        request.onupgradeneeded = () => {
            if (!request.result.objectStoreNames.contains(storeName)) {
                request.result.createObjectStore(storeName);
            }
        };
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(new Error("IndexedDB is unavailable."));
    });
}

async function runTransaction(mode, action) {
    const database = await openDatabase();
    try {
        return await new Promise((resolve, reject) => {
            const transaction = database.transaction(storeName, mode);
            const request = action(transaction.objectStore(storeName));
            transaction.oncomplete = () => resolve(request.result);
            request.onerror = () => reject(new Error("Local vault storage failed."));
            transaction.onerror = () => reject(new Error("Local vault storage failed."));
            transaction.onabort = () => reject(new Error("Local vault storage failed."));
        });
    } finally {
        database.close();
    }
}

export function load() {
    return runTransaction("readonly", store => store.get(recordKey));
}

export function save(encryptedFileJson) {
    return runTransaction("readwrite", store => store.put(encryptedFileJson, recordKey));
}

export function clear() {
    return runTransaction("readwrite", store => store.delete(recordKey));
}

export function download(encryptedFileJson, fileName) {
    const blob = new Blob([encryptedFileJson], { type: "application/json" });
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = fileName;
    anchor.click();
    URL.revokeObjectURL(url);
}