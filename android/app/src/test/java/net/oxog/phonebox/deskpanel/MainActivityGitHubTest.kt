package net.oxog.phonebox.deskpanel

import android.content.Intent
import android.webkit.JavascriptInterface
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class MainActivityGitHubTest {
    @Test
    fun hostnameLengthExcludesTrailingDotAndPort() = withBridge { _, bridge, key ->
        val name = ("a".repeat(63) + ".").repeat(3) + "b".repeat(61)
        for (suffix in listOf("", ".", ":8443", ".:8443")) {
            assertTrue(open(bridge, key, "owner/repo", 7, name + suffix))
            assertFalse(open(bridge, key, "owner/repo", 7, name + "b" + suffix))
        }
    }

    @Test
    fun opensTheSelectedHostWithItsPort() = withBridge { activity, bridge, key ->
        assertTrue(open(bridge, key, "owner/repo", 7, "example.ghe.com:8443"))
        val intent = shadowOf(activity).nextStartedActivity
        assertEquals(Intent.ACTION_VIEW, intent.action)
        assertTrue(intent.hasCategory(Intent.CATEGORY_BROWSABLE))
        assertEquals("https://example.ghe.com:8443/owner/repo/pull/7", intent.dataString)
    }

    @Test
    fun rejectsMalformedLinksAndWrongBridgeKeys() = withBridge { activity, bridge, key ->
        for (host in listOf("", "https://example.ghe.com", "example.ghe.com/", "example.ghe.com\\",
            "example.ghe.com@github.com", "example.ghe.com ", "example.ghe.com\n", "EXAMPLE.ghe.com",
            "example.ghe.com:0", "example.ghe.com:65536", "example.ghe.com:", "example..ghe.com",
            "example.ghe.com.".repeat(17))) {
            assertFalse(host, open(bridge, key, "owner/repo", 7, host))
        }
        assertFalse(open(bridge, "wrong", "owner/repo", 7, "github.com"))
        assertFalse(open(bridge, key, "owner/..", 7, "github.com"))
        assertFalse(open(bridge, key, "owner/repo", 0, "github.com"))
        assertNull(shadowOf(activity).nextStartedActivity)
    }

    @Test
    fun youtubeAcceptsOnlyVideoIdsAndBuildsTheWatchUrl() = withBridge { activity, bridge, key ->
        val method = bridge.javaClass.getMethod("openYouTubeVideo", String::class.java, String::class.java)
        assertTrue(method.isAnnotationPresent(JavascriptInterface::class.java))
        val id = "aB3_-678901"
        assertFalse(bridge.openYouTubeVideo("wrong", id))
        for (invalid in listOf("", id.dropLast(1), id + "x", id + "\n", "https://youtu.be/$id", "aB3&-678901")) {
            assertFalse(bridge.openYouTubeVideo(key, invalid))
        }
        assertNull(shadowOf(activity).nextStartedActivity)
        assertTrue(bridge.openYouTubeVideo(key, id))
        val intent = shadowOf(activity).nextStartedActivity
        assertEquals(Intent.ACTION_VIEW, intent.action)
        assertTrue(intent.hasCategory(Intent.CATEGORY_BROWSABLE))
        assertEquals("https://www.youtube.com/watch?v=$id", intent.dataString)
    }

    private fun withBridge(check: (MainActivity, MainActivity.Bridge, String) -> Unit) {
        val controller = Robolectric.buildActivity(MainActivity::class.java).create()
        try {
            val activity = controller.get()
            val key = MainActivity::class.java.getDeclaredField("bridgeKey").apply { isAccessible = true }
                .get(activity) as String
            check(activity, activity.Bridge(), key)
        } finally {
            controller.destroy()
        }
    }

    private fun open(bridge: MainActivity.Bridge, key: String, repo: String, number: Int, host: String): Boolean {
        val method = bridge.javaClass.getMethod("openGitHubPullRequestHost",
            String::class.java, String::class.java, Int::class.javaPrimitiveType!!, String::class.java)
        assertTrue(method.isAnnotationPresent(JavascriptInterface::class.java))
        return method.invoke(bridge, key, repo, number, host) as Boolean
    }
}
