package com.resekai.common;

import android.app.Activity;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageInstaller;
import android.os.Build;

import java.io.File;
import java.io.FileInputStream;
import java.io.InputStream;
import java.io.OutputStream;

/** Hands a downloaded APK of this app to the system's package installer, which asks the user. */
public final class ReSekaiInstaller {
    private static String failure;

    private ReSekaiInstaller() {
    }

    /** Why the install ended without installing, once; null while it goes on. */
    public static synchronized String takeFailure() {
        String f = failure;
        failure = null;
        return f;
    }

    private static synchronized void fail(String why) {
        failure = why;
    }

    public static void install(final Activity activity, final String path) {
        takeFailure();
        new Thread(new Runnable() {
            @Override
            public void run() {
                try {
                    commit(activity, new File(path));
                } catch (Exception e) {
                    fail("安装没成功：" + e.getMessage());
                }
            }
        }, "ReSekaiInstaller").start();
    }

    private static void commit(final Activity activity, File apk) throws Exception {
        final Context app = activity.getApplicationContext();
        PackageInstaller installer = app.getPackageManager().getPackageInstaller();
        PackageInstaller.SessionParams params = new PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL);
        params.setAppPackageName(app.getPackageName());
        params.setSize(apk.length());
        final int id = installer.createSession(params);
        PackageInstaller.Session session = installer.openSession(id);
        try {
            try (InputStream in = new FileInputStream(apk); OutputStream out = session.openWrite("base.apk", 0, apk.length())) {
                byte[] buffer = new byte[1 << 16];
                for (int n; (n = in.read(buffer)) > 0; ) {
                    out.write(buffer, 0, n);
                }
                session.fsync(out);
            }
            String action = app.getPackageName() + ".RESEKAI_INSTALL";
            BroadcastReceiver receiver = new BroadcastReceiver() {
                @Override
                public void onReceive(Context context, Intent intent) {
                    if (intent.getIntExtra(PackageInstaller.EXTRA_SESSION_ID, -1) != id) return;
                    int status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE);
                    if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
                        try {
                            Intent confirm = (Intent) intent.getParcelableExtra(Intent.EXTRA_INTENT);
                            confirm.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
                            activity.startActivity(confirm);
                        } catch (Exception e) {
                            fail("打不开系统的安装界面：" + e.getMessage());
                        }
                        return;
                    }
                    app.unregisterReceiver(this);
                    if (status == PackageInstaller.STATUS_SUCCESS) return;
                    String why = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE);
                    fail(status == PackageInstaller.STATUS_FAILURE_ABORTED ? "没有安装" : "安装没成功：" + (why != null ? why : status));
                }
            };
            IntentFilter filter = new IntentFilter(action);
            if (Build.VERSION.SDK_INT >= 33) {
                app.registerReceiver(receiver, filter, 4); // RECEIVER_NOT_EXPORTED
            } else {
                app.registerReceiver(receiver, filter);
            }
            int flags = PendingIntent.FLAG_UPDATE_CURRENT;
            if (Build.VERSION.SDK_INT >= 31) flags |= 1 << 25; // FLAG_MUTABLE: the system adds the status
            PendingIntent result = PendingIntent.getBroadcast(app, id, new Intent(action).setPackage(app.getPackageName()), flags);
            session.commit(result.getIntentSender());
        } catch (Exception e) {
            session.abandon();
            throw e;
        } finally {
            session.close();
        }
    }
}
