package net.oxog.phonebox.deskpanel

import android.Manifest
import android.annotation.SuppressLint
import android.app.Activity
import android.content.Context
import android.content.pm.PackageManager
import android.location.Location
import android.location.LocationListener
import android.location.LocationManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import org.json.JSONObject
import kotlin.math.round

/** One foreground network fix per forecast refresh. Never write a position to disk. */
internal class WeatherLocation(private val activity: Activity, private val label: () -> String, private val changed: () -> Unit) {
    private val prefs = activity.getSharedPreferences("panel-ui", Context.MODE_PRIVATE)
    private val manager = activity.getSystemService(Context.LOCATION_SERVICE) as LocationManager
    private val handler = Handler(Looper.getMainLooper())
    private var pending: LocationListener? = null
    private val timeout = Runnable { stop(); publish("") }
    private var next = 0L
    @Volatile private var fix = ""
    private fun granted() = Build.VERSION.SDK_INT < 23 ||
        activity.checkSelfPermission(Manifest.permission.ACCESS_COARSE_LOCATION) == PackageManager.PERMISSION_GRANTED
    val enabled get() = prefs.getBoolean("localWeather", false) && granted()

    fun enable(on: Boolean) {
        if (on && Build.VERSION.SDK_INT >= 23 && !granted()) {
            activity.requestPermissions(arrayOf(Manifest.permission.ACCESS_COARSE_LOCATION), REQUEST)
            return
        }
        prefs.edit().putBoolean("localWeather", on).apply()
        pause()
        fix = ""
        changed()
    }

    fun current() = if (enabled) fix else ""

    private fun publish(value: String) {
        if (value == fix) return
        fix = value
        changed()
    }

    @SuppressLint("MissingPermission") // lint overlooks the permission in src/main when a flavour has a manifest of its own
    private fun stop() {
        handler.removeCallbacks(timeout)
        pending?.let { runCatching { manager.removeUpdates(it) } }
        pending = null
    }

    /** The last place stays in memory, so the panel comes back with its forecast; [refresh] replaces or clears it. */
    fun pause() {
        stop()
        next = 0
    }

    @SuppressLint("MissingPermission") // enabled checks coarse permission before registering
    fun refresh() {
        val now = SystemClock.elapsedRealtime()
        if (!enabled || pending != null || now < next) return
        next = now + 60_000
        val provider = LocationManager.NETWORK_PROVIDER
        val listener = object : LocationListener {
            override fun onLocationChanged(location: Location) {
                if (pending !== this || !enabled) return
                if (SystemClock.elapsedRealtimeNanos() - location.elapsedRealtimeNanos > 300_000_000_000L) return
                stop()
                publish(JSONObject().put("lat", round(location.latitude * 10) / 10)
                    .put("lon", round(location.longitude * 10) / 10)
                    .put("city", label()).toString())
            }
            override fun onProviderDisabled(provider: String) {
                if (pending === this) timeout.run()
            }
            override fun onProviderEnabled(provider: String) = Unit
            @Deprecated("Required before API 30")
            override fun onStatusChanged(provider: String?, status: Int, extras: Bundle?) = Unit
        }
        runCatching {
            if (!manager.isProviderEnabled(provider)) return publish("")
            pending = listener
            handler.postDelayed(timeout, 15_000)
            manager.requestLocationUpdates(provider, 0L, 0f, listener, Looper.getMainLooper())
        }.onFailure { timeout.run() }
    }

    companion object { const val REQUEST = 4782 }
}
