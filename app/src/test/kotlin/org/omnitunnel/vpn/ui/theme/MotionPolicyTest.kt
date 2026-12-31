package org.omnitunnel.vpn.ui.theme

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class MotionPolicyTest {
    @Test fun animationsEnabledOnlyWhenAllPreferencesAllow() {
        for (reduce in listOf(false, true)) for (matte in listOf(false, true)) for (system in listOf(false, true)) {
            assertEquals(!reduce && !matte && system, MotionPolicy.enabled(reduce, matte, system))
        }
    }
    @Test fun disabledMotionHasNoTransitionDuration() {
        assertEquals(0, MotionPolicy.duration(false, 220))
        assertEquals(220, MotionPolicy.duration(true, 220))
        assertFalse(MotionPolicy.enabled(true, false, true))
        assertTrue(MotionPolicy.enabled(false, false, true))
    }
}
