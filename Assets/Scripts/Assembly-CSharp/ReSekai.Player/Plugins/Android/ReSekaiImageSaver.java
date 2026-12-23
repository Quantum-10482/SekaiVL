package com.resekai.player;

import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Context;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.provider.MediaStore;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;

/** Publishes an encoded image without marshalling the pixel buffer through JNI. */
public final class ReSekaiImageSaver {
    private ReSekaiImageSaver() {}

    public static String saveFile(Context context, String folder, String fileName, String mimeType,
                                  String sourcePath) throws IOException {
        if (Build.VERSION.SDK_INT < 29) {
            File dir = context.getExternalFilesDir(Environment.DIRECTORY_PICTURES);
            if (dir == null) dir = context.getFilesDir();
            if (!dir.isDirectory() && !dir.mkdirs()) throw new IOException("无法创建截屏目录");
            File outFile = new File(dir, fileName);
            int dot = fileName.lastIndexOf('.');
            String stem = dot > 0 ? fileName.substring(0, dot) : fileName;
            String ext = dot > 0 ? fileName.substring(dot) : "";
            for (int i = 2; !outFile.createNewFile(); i++) {
                outFile = new File(dir, stem + "_" + i + ext);
            }
            try (FileInputStream in = new FileInputStream(sourcePath);
                 OutputStream out = new FileOutputStream(outFile)) {
                copy(in, out);
            } catch (IOException ex) {
                outFile.delete();
                throw ex;
            }
            return outFile.getAbsolutePath();
        }

        ContentResolver resolver = context.getContentResolver();
        Uri uri = null;
        try {
            ContentValues values = new ContentValues();
            values.put(MediaStore.Images.Media.DISPLAY_NAME, fileName);
            values.put(MediaStore.Images.Media.MIME_TYPE, mimeType);
            values.put(MediaStore.Images.Media.RELATIVE_PATH, folder);
            values.put(MediaStore.Images.Media.IS_PENDING, 1);
            uri = resolver.insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, values);
            if (uri == null) throw new IOException("无法在相册中新建截屏");
            try (FileInputStream in = new FileInputStream(sourcePath);
                 OutputStream out = resolver.openOutputStream(uri)) {
                if (out == null) throw new IOException("无法写入相册");
                copy(in, out);
            }
            values.clear();
            values.put(MediaStore.Images.Media.IS_PENDING, 0);
            if (resolver.update(uri, values, null, null) != 1) throw new IOException("无法发布截屏");
            return folder + "/" + fileName;
        } catch (Exception ex) {
            if (uri != null) {
                try {
                    resolver.delete(uri, null, null);
                } catch (RuntimeException cleanup) {
                    ex.addSuppressed(cleanup);
                }
            }
            throw new IOException("保存到相册失败：" + ex.getMessage(), ex);
        }
    }

    private static void copy(FileInputStream in, OutputStream out) throws IOException {
        byte[] buffer = new byte[64 * 1024];
        int count;
        while ((count = in.read(buffer)) != -1) out.write(buffer, 0, count);
        out.flush();
    }
}
