package com.resekai.quest;

import android.app.Activity;
import android.os.SystemClock;
import android.view.InputDevice;
import android.view.MotionEvent;
import android.view.View;

/** A finger and a mouse wheel on the app's screen, moved by a controller that points at the panel in the room. */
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

    /** The mouse wheel turned at x, y (as above) by so many lines, up is positive; parts of a line count. */
    public static void scroll(final Activity activity, final float x, final float y, final float lines) {
        activity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                View view = activity.getWindow().getDecorView();
                MotionEvent.PointerProperties[] mouse = {new MotionEvent.PointerProperties()};
                mouse[0].toolType = MotionEvent.TOOL_TYPE_MOUSE;
                MotionEvent.PointerCoords[] at = {new MotionEvent.PointerCoords()};
                at[0].x = x * view.getWidth();
                at[0].y = y * view.getHeight();
                // The pointer has to be there first: what is under it scrolls.
                mouse(activity, MotionEvent.ACTION_HOVER_MOVE, mouse, at);
                at[0].setAxisValue(MotionEvent.AXIS_VSCROLL, lines);
                mouse(activity, MotionEvent.ACTION_SCROLL, mouse, at);
            }
        });
    }

    private static void mouse(Activity activity, int action, MotionEvent.PointerProperties[] mouse, MotionEvent.PointerCoords[] at) {
        long now = SystemClock.uptimeMillis();
        MotionEvent event = MotionEvent.obtain(now, now, action, 1, mouse, at, 0, 0, 1f, 1f, 0, 0, InputDevice.SOURCE_MOUSE, 0);
        activity.dispatchGenericMotionEvent(event);
        event.recycle();
    }
}
