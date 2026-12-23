package com.resekai.quest;

import android.app.Activity;
import android.os.SystemClock;
import android.view.InputDevice;
import android.view.MotionEvent;
import android.view.View;

/** A finger on the app's screen, moved by a controller that points at the panel in the room. */
public final class ReSekaiPanelTouch {
    private static long downTime;

    private ReSekaiPanelTouch() {
    }

    /** One MotionEvent; x and y run from 0 to 1, from the screen's top left corner. */
    public static void send(final Activity activity, final int action, final float x, final float y) {
        activity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                View view = activity.getWindow().getDecorView();
                long now = SystemClock.uptimeMillis();
                if (action == MotionEvent.ACTION_DOWN) downTime = now;
                MotionEvent event = MotionEvent.obtain(downTime, now, action, x * view.getWidth(), y * view.getHeight(), 0);
                event.setSource(InputDevice.SOURCE_TOUCHSCREEN);
                activity.dispatchTouchEvent(event);
                event.recycle();
            }
        });
    }
}
