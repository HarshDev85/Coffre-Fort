// Reports the activity of the user and the visibility of the page to the .NET layer (VaultActivityMonitor).
// Only the fact that something happened is reported, never the keys or the positions.

const activityEvents = ["pointerdown", "pointermove", "keydown", "wheel", "touchstart"];
const throttle = 1000;
let monitor = null;
let lastReport = 0;

function onActivity() {
    const now = Date.now();
    if (Math.abs(now - lastReport) >= throttle) {
        lastReport = now;
        monitor.invokeMethod("OnActivity");
    }
}

function onVisibilityChange() {
    // Synchronous call: an expired vault is locked before the page is painted again
    monitor.invokeMethod("OnVisibilityChanged", document.visibilityState === "visible");
}

/**
 * Start to report the activity.
 * @param {object} dotNetMonitor The .NET reference that receives the reports.
 */
export function watch(dotNetMonitor) {
    monitor = dotNetMonitor;
    for (const name of activityEvents) {
        // Capture: reported even when a component stops the event
        document.addEventListener(name, onActivity, { capture: true, passive: true });
    }
    document.addEventListener("visibilitychange", onVisibilityChange);
}

/**
 * Stop to report the activity.
 */
export function unwatch() {
    for (const name of activityEvents) {
        document.removeEventListener(name, onActivity, { capture: true });
    }
    document.removeEventListener("visibilitychange", onVisibilityChange);
    monitor = null;
}
