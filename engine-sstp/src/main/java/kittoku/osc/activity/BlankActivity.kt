package kittoku.osc.activity

import android.app.Activity

internal const val EXTRA_KEY_TYPE = "TYPE"
internal const val EXTRA_KEY_CERT = "CERT"
internal const val EXTRA_KEY_FILENAME = "FILENAME"
internal const val BLANK_ACTIVITY_TYPE_SAVE_CERT = 1

/**
 * Placeholder class retained solely for API compatibility with upstream Open-SSTP-Client SSLTerminal.
 * Never declared or exported in AndroidManifest.xml.
 */
internal class BlankActivity : Activity()
