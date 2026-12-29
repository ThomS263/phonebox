package net.oxog.phonebox.deskpanel

import android.Manifest
import android.content.ComponentName
import android.content.Context
import android.content.pm.PackageManager
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

/** The build for Google Play: the same app under the same name, without a way to install apps or read the contacts. */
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
    fun cannotInstallApps() {
        assertTrue(BuildConfig.FROM_PLAY)
        assertEquals("net.oxog.phonebox.deskpanel", context.packageName)
        assertTrue(Manifest.permission.INTERNET in permissions())
        assertFalse(Manifest.permission.REQUEST_INSTALL_PACKAGES in permissions())
        assertFalse(hasUpdateReceiver())
    }

    @Test
    fun cannotReadContacts() {
        assertFalse(Manifest.permission.READ_CONTACTS in permissions())
        assertFalse(ContactNames.allowed(context))
        assertNull(ContactNames.lookup(context, "6940931040"))
    }
}
