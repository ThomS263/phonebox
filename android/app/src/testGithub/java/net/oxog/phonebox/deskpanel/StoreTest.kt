package net.oxog.phonebox.deskpanel

import android.Manifest
import android.content.ComponentName
import android.content.Context
import android.content.pm.PackageManager
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

/** The APK of the GitHub releases keeps its own update (#1274) and can look up a caller's name. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class StoreTest {
    private val context: Context = RuntimeEnvironment.getApplication()

    private fun permissions() =
        context.packageManager.getPackageInfo(context.packageName, PackageManager.GET_PERMISSIONS).requestedPermissions!!.toList()

    private fun hasUpdateReceiver() = try {
        context.packageManager.getReceiverInfo(ComponentName(context, "net.oxog.phonebox.deskpanel.AppUpdate\$Receiver"), 0)
        true
    } catch (_: PackageManager.NameNotFoundException) { false }

    @Test
    fun canUpdateItself() {
        assertFalse(BuildConfig.FROM_PLAY)
        assertEquals("net.oxog.phonebox.deskpanel", context.packageName)
        assertTrue(Manifest.permission.REQUEST_INSTALL_PACKAGES in permissions())
        assertTrue(hasUpdateReceiver())
    }

    @Test
    fun canAskForContacts() {
        assertTrue(Manifest.permission.READ_CONTACTS in permissions())
    }
}
