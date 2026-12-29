package net.oxog.phonebox.deskpanel

import android.content.Context

/**
 * Google Play updates this build, so it has no updater of its own: nothing here does anything. The one that does is in
 * src/github. The panel asks the bridge's fromPlay and never offers the update here.
 */
@Suppress("UNUSED_PARAMETER")
class AppUpdate(context: Context, link: AgentLink) {
    fun start() {}
    fun close() {}

    companion object {
        var onState: ((String) -> Unit)? = null
        fun onPanelResumed() {}
    }
}
