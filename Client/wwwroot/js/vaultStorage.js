const databaseName = "coffre-vault";
const storeName = "encrypted-vault";
const vaultPrefix = "vault/";
const syncSettingsPrefix = "sync-settings/";
const biometricsPrefix = "biometrics/";
const lastUserKey = "last-user";
// Records of the versions that had a single vault, without user
const unnamedVaultKey = "primary";
const unnamedSyncSettingsKey = "sync-settings";

/**
 * Stable error codes, mapped to translated messages by the .NET layer (IndexedDbVaultStorage).
 */
export const errorCodes = Object.freeze({
    storageUnavailable: "VAULT_STORAGE_UNAVAILABLE",
    storageFailed: "VAULT_STORAGE_FAILED"
});

function fail(code) {
    const error = new Error(code);
    error.name = "VaultError";
    return error;
}

function openDatabase() {
    return new Promise((resolve, reject) => {
        if (!globalThis.indexedDB) {
            reject(fail(errorCodes.storageUnavailable));
            return;
        }
        let request;
        try {
            request = indexedDB.open(databaseName, 1);
        } catch {
            reject(fail(errorCodes.storageUnavailable));
            return;
        }
        request.onupgradeneeded = () => {
            if (!request.result.objectStoreNames.contains(storeName)) {
                request.result.createObjectStore(storeName);
            }
        };
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(fail(errorCodes.storageUnavailable));
    });
}

async function runTransaction(mode, action) {
    const database = await openDatabase();
    try {
        return await new Promise((resolve, reject) => {
            let transaction;
            let request;
            try {
                transaction = database.transaction(storeName, mode);
                request = action(transaction.objectStore(storeName));
            } catch {
                reject(fail(errorCodes.storageFailed));
                return;
            }
            transaction.oncomplete = () => resolve(request.result);
            request.onerror = () => reject(fail(errorCodes.storageFailed));
            transaction.onerror = () => reject(fail(errorCodes.storageFailed));
            transaction.onabort = () => reject(fail(errorCodes.storageFailed));
        });
    } finally {
        database.close();
    }
}

/**
 * List the users who have a vault on this device.
 * @returns {Promise<string[]>} Their simplified names.
 */
export async function listUsers() {
    const keys = await runTransaction("readonly", store => store.getAllKeys());
    return keys.filter(key => key.startsWith(vaultPrefix)).map(key => key.slice(vaultPrefix.length));
}

/**
 * Read the last name typed to open a vault.
 * @returns {Promise<string|undefined>} The name, if any.
 */
export function loadLastUser() {
    return runTransaction("readonly", store => store.get(lastUserKey));
}

/**
 * Keep the last name typed to open a vault.
 * @param {string} name The name.
 */
export async function saveLastUser(name) {
    await runTransaction("readwrite", store => store.put(name, lastUserKey));
}

/**
 * Read the stored vault of a user.
 * @param {string} userId The simplified name of the user.
 * @returns {Promise<string|undefined>} The encrypted vault, if any.
 */
export function load(userId) {
    return runTransaction("readonly", store => store.get(vaultPrefix + userId));
}

/**
 * Read the vault stored before the application had users.
 * @returns {Promise<string|undefined>} The encrypted vault, if any.
 */
export function loadUnnamed() {
    return runTransaction("readonly", store => store.get(unnamedVaultKey));
}

/**
 * Store a vault, whatever is already stored.
 * @param {string} userId The simplified name of the user.
 * @param {string} encryptedFileJson The encrypted vault.
 */
export async function save(userId, encryptedFileJson) {
    await runTransaction("readwrite", store => store.put(encryptedFileJson, vaultPrefix + userId));
}

/**
 * Check then write in one read-write transaction: IndexedDB runs such transactions on the same store one after the other,
 * across tabs too.
 * @param {string[]} keys The records to read.
 * @param {(values: any[], store: IDBObjectStore) => boolean} change Checks the records and writes; false when nothing is written.
 * @returns {Promise<boolean>} The answer of the change, once it is stored.
 */
async function runCheckedChange(keys, change) {
    const database = await openDatabase();
    try {
        return await new Promise((resolve, reject) => {
            let changed = false;
            try {
                const transaction = database.transaction(storeName, "readwrite");
                const store = transaction.objectStore(storeName);
                const reads = keys.map(key => store.get(key));
                // The requests of a transaction end in order: the last one has all the records
                reads.at(-1).onsuccess = () => {
                    changed = change(reads.map(read => read.result), store);
                };
                transaction.oncomplete = () => resolve(changed);
                transaction.onerror = () => reject(fail(errorCodes.storageFailed));
                transaction.onabort = () => reject(fail(errorCodes.storageFailed));
            } catch {
                reject(fail(errorCodes.storageFailed));
            }
        });
    } finally {
        database.close();
    }
}

/**
 * Store a vault only if the stored vault is still the expected one.
 * @param {string} userId The simplified name of the user.
 * @param {string|null} expectedFileJson The stored vault the caller last read or wrote (null: none stored).
 * @param {string} encryptedFileJson The new encrypted vault.
 * @returns {Promise<boolean>} false, and nothing written, when the stored vault was changed elsewhere.
 */
export function replace(userId, expectedFileJson, encryptedFileJson) {
    const key = vaultPrefix + userId;
    return runCheckedChange([key], ([storedFile], store) => {
        if ((storedFile ?? null) !== (expectedFileJson ?? null)) {
            return false;
        }
        store.put(encryptedFileJson, key);
        return true;
    });
}

/**
 * Give the vault without user, and its synchronisation settings, to a user who has no vault.
 * @param {string} userId The simplified name of the user.
 * @param {string} expectedFileJson The vault without user, as last read.
 * @param {string} encryptedFileJson The vault to store for the user.
 * @returns {Promise<boolean>} false, and nothing written, when the vaults were changed elsewhere.
 */
export function assignUnnamed(userId, expectedFileJson, encryptedFileJson) {
    const key = vaultPrefix + userId;
    return runCheckedChange([key, unnamedVaultKey, unnamedSyncSettingsKey], ([userFile, unnamedFile, settings], store) => {
        if (userFile !== undefined || unnamedFile !== expectedFileJson) {
            return false;
        }
        store.put(encryptedFileJson, key);
        store.delete(unnamedVaultKey);
        if (settings !== undefined) {
            // The file of this device must leave the main folder of the router
            store.put({ ...settings, formerFolders: [""] }, syncSettingsPrefix + userId);
            store.delete(unnamedSyncSettingsKey);
        }
        return true;
    });
}

/**
 * Store a vault under the new name of its user, with its synchronisation settings and its key for biometrics; this name becomes the last one typed.
 * @param {string} userId The simplified name of the user.
 * @param {string} newUserId The simplified new name; the same one when only the way to write the name changes.
 * @param {string} newName The new name, as typed.
 * @param {string} expectedFileJson The stored vault the caller last read or wrote.
 * @param {string} encryptedFileJson The vault to store.
 * @returns {Promise<boolean>} false, and nothing written, when the vaults were changed elsewhere or the new name has one.
 */
export function rename(userId, newUserId, newName, expectedFileJson, encryptedFileJson) {
    const key = vaultPrefix + userId, newKey = vaultPrefix + newUserId;
    const settingsKey = syncSettingsPrefix + userId, biometricsKey = biometricsPrefix + userId;
    const isMoved = newUserId !== userId;
    return runCheckedChange([key, newKey, settingsKey, biometricsKey], ([storedFile, newUserFile, settings, biometrics], store) => {
        if (storedFile !== expectedFileJson || (isMoved && newUserFile !== undefined)) {
            return false;
        }
        if (isMoved) {
            store.delete(key);
            store.delete(settingsKey);
            store.delete(biometricsKey);
            if (biometrics !== undefined) {
                store.put(biometrics, biometricsPrefix + newUserId);
            }
            if (settings !== undefined) {
                // The other devices are still in the former folders; the folder of the new name is no longer one
                const formerFolders = (settings.formerFolders ?? []).filter(folder => folder !== newUserId && folder !== userId);
                store.put({ ...settings, formerFolders: [...formerFolders, userId] }, syncSettingsPrefix + newUserId);
            }
        }
        store.put(encryptedFileJson, newKey);
        store.put(newName, lastUserKey);
        return true;
    });
}

/**
 * Read the synchronisation settings of a user on this device; the password they hold is encrypted.
 * @param {string} userId The simplified name of the user.
 * @returns {Promise<object|undefined>} The settings, if any.
 */
export function loadSyncSettings(userId) {
    return runTransaction("readonly", store => store.get(syncSettingsPrefix + userId));
}

/**
 * Store the synchronisation settings of a user on this device.
 * @param {string} userId The simplified name of the user.
 * @param {object|null} settings The settings; null to delete them.
 */
export async function saveSyncSettings(userId, settings) {
    const key = syncSettingsPrefix + userId;
    await runTransaction("readwrite", store => settings === null ? store.delete(key) : store.put(settings, key));
}

/**
 * Read what opens the vault of a user with biometrics on this device; the key it holds is encrypted.
 * @param {string} userId The simplified name of the user.
 * @returns {Promise<object|undefined>} The record, if any.
 */
export function loadBiometrics(userId) {
    return runTransaction("readonly", store => store.get(biometricsPrefix + userId));
}

/**
 * Store what opens the vault of a user with biometrics on this device.
 * @param {string} userId The simplified name of the user.
 * @param {object|null} record The record; null to delete it.
 */
export async function saveBiometrics(userId, record) {
    const key = biometricsPrefix + userId;
    await runTransaction("readwrite", store => record === null ? store.delete(key) : store.put(record, key));
}

/**
 * Download an encrypted vault as a file.
 * @param {string} encryptedFileJson The encrypted vault.
 * @param {string} fileName The name of the file.
 */
export function download(encryptedFileJson, fileName) {
    const blob = new Blob([encryptedFileJson], { type: "application/json" });
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = fileName;
    anchor.click();
    URL.revokeObjectURL(url);
}
