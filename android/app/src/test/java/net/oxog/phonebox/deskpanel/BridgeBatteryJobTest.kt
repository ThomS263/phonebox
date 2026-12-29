package net.oxog.phonebox.deskpanel

import android.app.job.JobScheduler
import android.content.Context
import android.content.Intent
import android.os.BatteryManager
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class BridgeBatteryJobTest {
    @Test
    fun batteryReportsOnlyPercentageAndChargingState() {
        val reading = Intent(Intent.ACTION_BATTERY_CHANGED)
            .putExtra(BatteryManager.EXTRA_LEVEL, 3)
            .putExtra(BatteryManager.EXTRA_SCALE, 4)
            .putExtra(BatteryManager.EXTRA_TEMPERATURE, 330)
            .putExtra(BatteryManager.EXTRA_STATUS, BatteryManager.BATTERY_STATUS_CHARGING)
        assertEquals("""{"level":75,"charging":true}""", BridgeBatteryJob.report(reading))
        reading.putExtra(BatteryManager.EXTRA_STATUS, BatteryManager.BATTERY_STATUS_DISCHARGING)
        assertEquals("""{"level":75,"charging":false}""", BridgeBatteryJob.report(reading))
        assertNull(BridgeBatteryJob.report(reading.putExtra(BatteryManager.EXTRA_SCALE, 2)))
        assertNull(BridgeBatteryJob.report(reading.putExtra(BatteryManager.EXTRA_SCALE, 0)))
        assertNull(BridgeBatteryJob.report(null))
    }

    @Test
    fun optInSchedulesRefreshAndTurningOffLeavesOnlyAClear() {
        val app = RuntimeEnvironment.getApplication()
        val jobs = app.getSystemService(Context.JOB_SCHEDULER_SERVICE) as JobScheduler
        fun pending() = jobs.allPendingJobs.filter { it.service.className == BridgeBatteryJob::class.java.name }
        assertFalse(BridgePrefs.batteryEnabled(app))
        BridgeBatteryJob.restore(app)
        BridgeBatteryJob.refresh(app)
        assertTrue(pending().isEmpty())
        BridgeBatteryJob.setEnabled(app, true)
        assertTrue(BridgePrefs.batteryEnabled(app))
        assertTrue(pending().single { it.isPeriodic }.isPersisted)
        val update = pending().single { !it.isPeriodic }.id
        jobs.cancelAll()
        BridgeBatteryJob.restore(app)
        assertTrue(pending().single { it.isPeriodic }.isPersisted)
        jobs.cancel(update)
        BridgeBatteryJob.restore(app)
        assertTrue(pending().single().isPeriodic)
        val pairing = app.getSharedPreferences(AgentLink.PAIRING_PREFS, Context.MODE_PRIVATE)
        val pcs = org.json.JSONArray()
        for (id in listOf("one", "two"))
            pcs.put(AgentLink.Pc(id, id, listOf("localhost"), 8766, "token").json())
        pairing.edit().putString("pcs", pcs.toString()).putString("active", "one").apply()
        BridgeBatteryJob.setEnabled(app, false)
        assertFalse(BridgePrefs.batteryEnabled(app))
        assertNotEquals(update, pending().single().id)
        assertFalse(pending().single().isPeriodic)
        pairing.edit().putString("active", "two").apply()
        val destination = pending().single().extras.getString(BridgeBatteryJob.DESTINATION)!!
        val link = AgentLink(app)
        try {
            assertEquals("two", link.notificationTarget().identity)
            assertEquals("one", link.batteryTarget(destination)?.identity)
            assertNull(link.batteryTarget("forgotten"))
        } finally { link.close() }
    }

    @Test
    fun batterySequenceAlwaysAdvancesEvenWhenTheClockGoesBack() {
        val app = RuntimeEnvironment.getApplication()
        val future = System.currentTimeMillis() + 60_000
        app.getSharedPreferences("bridge", Context.MODE_PRIVATE).edit().putLong("batterySequence", future).apply()
        assertEquals(future + 1, BridgePrefs.nextBatterySequence(app))
        assertEquals(future + 2, BridgePrefs.nextBatterySequence(app))
    }
}
