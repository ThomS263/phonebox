package net.oxog.phonebox.deskpanel

import android.annotation.SuppressLint
import android.content.Context

/**
 * The phone's own bridge switches ("Phone bridge" screen). Clipboard and notifications also need
 * their computer-side switches. Battery reporting is controlled on the sending phone.
 */
object BridgePrefs {
    private fun prefs(context: Context) = context.getSharedPreferences("bridge", Context.MODE_PRIVATE)

    fun batteryEnabled(context: Context): Boolean = prefs(context).getBoolean("battery", false)

    // Called only by the serial battery worker. Persist before sending: a timeout can mean a late delivery.
    @SuppressLint("ApplySharedPref")
    internal fun nextBatterySequence(context: Context): Long {
        val store = prefs(context)
        val next = maxOf(System.currentTimeMillis(), store.getLong("batterySequence", 0) + 1)
        check(store.edit().putLong("batterySequence", next).commit())
        return next
    }

    fun setBatteryEnabled(context: Context, on: Boolean) {
        prefs(context).edit().putBoolean("battery", on).apply()
    }

    fun clipboardEnabled(context: Context): Boolean = prefs(context).getBoolean("clipboard", false)

    fun setClipboardEnabled(context: Context, on: Boolean) {
        prefs(context).edit().putBoolean("clipboard", on).apply()
    }

    /** The bridge's pieces (Send to Mac entry points, boot start, notification listener) are switched on: set by a sync with a switch on, cleared by the clean-up. */
    fun live(context: Context): Boolean = prefs(context).getBoolean("live", false)

    fun setLive(context: Context, on: Boolean) {
        prefs(context).edit().putBoolean("live", on).apply()
    }

    fun notificationsEnabled(context: Context): Boolean = prefs(context).getBoolean("notifications", false)

    /** Turning it on for the first time also lists the default dialer and SMS app (and nothing else) as the apps to show. */
    fun setNotificationsEnabled(context: Context, on: Boolean) {
        val p = prefs(context)
        val edit = p.edit().putBoolean("notifications", on)
        if (on && !p.contains("apps")) edit.putStringSet("apps", defaultApps(context))
        edit.apply()
        if (on) PhoneNotificationListener.seedCalls() // a listener kept bound by the phone's music has not looked for calls in progress
        if (!on) {
            PhoneNotificationListener.clearPending() // what was waiting for the Mac must not be sent after the switch is off
            PhoneNotificationListener.forgetCalls()  // and no call is tracked while nothing is read
        }
    }

    /**
     * Show the song the phone itself plays in the panel's Now playing widget (and drive it from there) when the computer plays
     * nothing. Needs the notification listener, so it also keeps that listener enabled. Off until the owner turns it on.
     */
    fun phoneMediaEnabled(context: Context): Boolean = prefs(context).getBoolean("phoneMedia", false)

    fun setPhoneMediaEnabled(context: Context, on: Boolean) {
        prefs(context).edit().putBoolean("phoneMedia", on).apply()
        PhoneMediaMonitor.sync(context)
    }

    /**
     * Notification badges on the Apps (this device) widget (see [AppBadges]). Needs the notification listener, so it also keeps
     * that listener enabled. Off until the owner turns it on; the widget has its own option for how they look.
     */
    fun badgesEnabled(context: Context): Boolean = prefs(context).getBoolean("badges", false)

    fun setBadgesEnabled(context: Context, on: Boolean) {
        prefs(context).edit().putBoolean("badges", on).apply()
        if (on) PhoneNotificationListener.seedBadges() else AppBadges.clear()
    }

    /**
     * Open an app's call screen when it rings while the panel is in front ([CallScreen], #2112). Set by the panel from the
     * computer's Kiosk settings. Needs the notification listener, so it also keeps that listener enabled. Off by default.
     */
    fun callScreenEnabled(context: Context): Boolean = prefs(context).getBoolean("callScreen", false)

    fun setCallScreenEnabled(context: Context, on: Boolean) {
        if (callScreenEnabled(context) == on) return // the panel sends it at every config load
        prefs(context).edit().putBoolean("callScreen", on).apply()
        BridgeEntryPoints.update(context)
        if (on) PhoneNotificationListener.seedCallScreen() else CallScreen.clear()
    }

    /** The user-selected phone media player package (stays pinned until unpinned or another is picked), or "". */
    fun phoneMediaPlayer(context: Context): String = prefs(context).getString("phoneMediaPlayer", "").orEmpty()

    fun setPhoneMediaPlayer(context: Context, pkg: String) {
        prefs(context).edit().putString("phoneMediaPlayer", pkg).apply()
    }

    /** Optional user-defined player order (comma-separated package names); empty uses the default music-first sort. */
    fun phoneMediaPlayerOrder(context: Context): List<String> =
        prefs(context).getString("phoneMediaPlayerOrder", "").orEmpty()
            .split(',').map { it.trim() }.filter { it.isNotEmpty() }

    fun setPhoneMediaPlayerOrder(context: Context, pkgs: List<String>) {
        prefs(context).edit().putString("phoneMediaPlayerOrder", pkgs.joinToString(",")).apply()
    }

    /** Whether the phone has asked for Contacts already: it asks once, and the owner can still allow it in Android's settings. */
    fun askedContacts(context: Context): Boolean = prefs(context).getBoolean("askedContacts", false)

    fun setAskedContacts(context: Context) {
        prefs(context).edit().putBoolean("askedContacts", true).apply()
    }

    /** "All apps" on the Phone bridge screen: every app's notifications go to the Mac, whatever the list says. Off until the owner turns it on. */
    fun allApps(context: Context): Boolean = prefs(context).getBoolean("allApps", false)

    fun setAllApps(context: Context, on: Boolean) {
        prefs(context).edit().putBoolean("allApps", on).apply()
    }

    /** The apps whose notifications go to the Mac. */
    fun allowedApps(context: Context): Set<String> = prefs(context).getStringSet("apps", emptySet()) ?: emptySet()

    fun setAllowedApps(context: Context, apps: Set<String>) {
        prefs(context).edit().putStringSet("apps", HashSet(apps)).apply()
    }

    /** The phone's own dialer and default messaging app: calls and texts are what people want on the Mac first. */
    fun defaultApps(context: Context): Set<String> {
        val apps = HashSet<String>()
        try {
            if (android.os.Build.VERSION.SDK_INT >= 23)
                (context.getSystemService(Context.TELECOM_SERVICE) as? android.telecom.TelecomManager)?.defaultDialerPackage?.let { apps.add(it) }
        } catch (_: Exception) {}
        try { android.provider.Telephony.Sms.getDefaultSmsPackage(context)?.let { apps.add(it) } } catch (_: Exception) {}
        return apps
    }

    /** How the last notification went, for the screen. In memory only. */
    @Volatile var notificationOutcome: NotificationOutcome = NotificationOutcome.NONE
    @Volatile var clipboardState: ClipboardState = ClipboardState.STOPPED

    /** The last thing that went wrong starting the service (a class name, never clipboard text), shown on the screen. */
    @Volatile var lastError: String? = null
}
