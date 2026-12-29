package net.oxog.phonebox.deskpanel

import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.BatteryManager
import android.os.PersistableBundle
import org.json.JSONObject
import java.util.concurrent.Executors

/** A periodic snapshot even with the panel closed. No clipboard service or notification access needed. */
class BridgeBatteryJob : JobService() {
    private val running = java.util.concurrent.ConcurrentHashMap<Int, JobParameters>()

    override fun onStartJob(params: JobParameters): Boolean {
        val app = applicationContext
        running[params.jobId] = params
        worker.execute {
            try {
                if (running[params.jobId] !== params) return@execute
                val enabled = BridgePrefs.batteryEnabled(app)
                if (!enabled && params.jobId != CLEAR) return@execute
                if (enabled && params.jobId == CLEAR) return@execute
                val body = if (enabled) {
                    val sticky = app.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
                    report(sticky) ?: return@execute
                } else """{"clear":true}"""
                val link = AgentLink(app)
                try {
                    val target = if (enabled) link.notificationTarget() else
                        link.batteryTarget(params.extras.getString(DESTINATION) ?: return@execute) ?: return@execute
                    if (target.identity == null) return@execute
                    val request = JSONObject(body).put("sequence", BridgePrefs.nextBatterySequence(app))
                    if (running[params.jobId] === params && enabled == BridgePrefs.batteryEnabled(app))
                        link.reportBattery(target, request.toString()).body.close()
                } finally { link.close() }
            } catch (_: Exception) {
                // No offline queue: the next job reads a fresh level. Old readings expire on the agent.
            } finally { if (running.remove(params.jobId, params)) jobFinished(params, false) }
        }
        return true
    }

    override fun onStopJob(params: JobParameters): Boolean {
        running.remove(params.jobId)
        return false
    }

    companion object {
        private const val PERIODIC = 19650
        private const val UPDATE = 19651
        private const val CLEAR = 19652
        internal const val DESTINATION = "destination"
        private val worker = Executors.newSingleThreadExecutor()

        internal fun report(intent: Intent?): String? {
            val level = intent?.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) ?: return null
            val scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, -1)
            if (scale <= 0 || level !in 0..scale) return null
            val status = intent.getIntExtra(BatteryManager.EXTRA_STATUS, BatteryManager.BATTERY_STATUS_UNKNOWN)
            val charging = status == BatteryManager.BATTERY_STATUS_CHARGING || status == BatteryManager.BATTERY_STATUS_FULL
            return """{"level":${level * 100L / scale},"charging":$charging}"""
        }

        // Android drops scheduled jobs after force-stop but keeps the user's preference.
        fun restore(context: Context) {
            if (!BridgePrefs.batteryEnabled(context)) return
            val jobs = context.getSystemService(Context.JOB_SCHEDULER_SERVICE) as JobScheduler
            if (jobs.allPendingJobs.none { it.id == PERIODIC }) setEnabled(context, true)
        }

        fun setEnabled(context: Context, enabled: Boolean) {
            val jobs = context.getSystemService(Context.JOB_SCHEDULER_SERVICE) as JobScheduler
            val service = ComponentName(context, BridgeBatteryJob::class.java)
            BridgePrefs.setBatteryEnabled(context, enabled)
            if (enabled) {
                jobs.cancel(CLEAR)
                // No network constraint: the paired computer may be reachable over USB alone.
                if (!schedule(jobs, JobInfo.Builder(PERIODIC, service).setPeriodic(15 * 60_000L).setPersisted(true))) {
                    BridgePrefs.setBatteryEnabled(context, false)
                    return
                }
                refresh(context)
            } else {
                jobs.cancel(PERIODIC)
                jobs.cancel(UPDATE)
                val link = AgentLink(context.applicationContext)
                val id = try { link.notificationTarget().identity } finally { link.close() }
                if (id == null) return
                val extras = PersistableBundle().apply { putString(DESTINATION, id) }
                schedule(jobs, JobInfo.Builder(CLEAR, service).setExtras(extras).setOverrideDeadline(0))
            }
        }

        fun refresh(context: Context) {
            if (!BridgePrefs.batteryEnabled(context)) return
            val jobs = context.getSystemService(Context.JOB_SCHEDULER_SERVICE) as JobScheduler
            schedule(jobs, JobInfo.Builder(UPDATE, ComponentName(context, BridgeBatteryJob::class.java))
                .setOverrideDeadline(0))
        }

        private fun schedule(jobs: JobScheduler, job: JobInfo.Builder): Boolean = try {
            jobs.schedule(job.build()) == JobScheduler.RESULT_SUCCESS
        } catch (_: IllegalStateException) { false }
    }
}
