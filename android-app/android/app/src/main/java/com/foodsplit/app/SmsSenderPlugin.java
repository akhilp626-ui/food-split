package com.foodsplit.app;

import android.Manifest;
import android.app.Activity;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.provider.ContactsContract;
import android.telephony.SmsManager;

import androidx.activity.result.ActivityResult;
import androidx.core.content.ContextCompat;

import com.getcapacitor.JSObject;
import com.getcapacitor.PermissionState;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.ActivityCallback;
import com.getcapacitor.annotation.CapacitorPlugin;
import com.getcapacitor.annotation.Permission;
import com.getcapacitor.annotation.PermissionCallback;

import java.util.ArrayList;

/**
 * Native features the web page can't do on its own:
 *  - send(to, message): sends an SMS straight from the phone's SIM (normal SMS plan, no extra service),
 *    and reports back once the phone says it was sent.
 *  - pickContact(): opens the phone's contact list and returns the chosen name + number.
 *    Uses the system picker, so the app never needs permission to read all contacts.
 */
@CapacitorPlugin(
    name = "SmsSender",
    permissions = { @Permission(alias = "sms", strings = { Manifest.permission.SEND_SMS }) }
)
public class SmsSenderPlugin extends Plugin {

    private static final long SEND_TIMEOUT_MS = 30_000;

    // ------------------------------------------------------------------ SMS

    @PluginMethod
    public void send(PluginCall call) {
        if (getPermissionState("sms") != PermissionState.GRANTED) {
            requestPermissionForAlias("sms", call, "smsPermissionResult");
            return;
        }
        sendNow(call);
    }

    @PermissionCallback
    private void smsPermissionResult(PluginCall call) {
        if (getPermissionState("sms") == PermissionState.GRANTED) sendNow(call);
        else call.reject("SMS permission was not allowed. Allow it in Settings › Apps › Food Split › Permissions.");
    }

    private void sendNow(final PluginCall call) {
        String to = call.getString("to");
        String message = call.getString("message");
        if (to == null || to.trim().isEmpty() || message == null || message.isEmpty()) {
            call.reject("Missing phone number or message");
            return;
        }

        final Context ctx = getContext();
        SmsManager sms = Build.VERSION.SDK_INT >= 31 ? ctx.getSystemService(SmsManager.class) : SmsManager.getDefault();
        if (sms == null) {
            call.reject("This phone can't send SMS");
            return;
        }

        final ArrayList<String> parts = sms.divideMessage(message);
        final String action = ctx.getPackageName() + ".SMS_SENT." + System.nanoTime();
        final int[] reported = { 0 };
        final boolean[] finished = { false };
        final Handler main = new Handler(Looper.getMainLooper());

        // The phone reports each SMS part as sent / failed through this receiver.
        final BroadcastReceiver receiver = new BroadcastReceiver() {
            @Override
            public void onReceive(Context c, Intent intent) {
                if (finished[0]) return;
                int code = getResultCode();
                if (code != Activity.RESULT_OK) {
                    finish(c, this);
                    call.reject(failureText(code));
                    return;
                }
                if (++reported[0] >= parts.size()) {
                    finish(c, this);
                    JSObject result = new JSObject();
                    result.put("sent", true);
                    result.put("parts", parts.size());
                    call.resolve(result);
                }
            }

            private void finish(Context c, BroadcastReceiver r) {
                finished[0] = true;
                try { c.unregisterReceiver(r); } catch (Exception ignored) { }
            }
        };
        ContextCompat.registerReceiver(ctx, receiver, new IntentFilter(action), ContextCompat.RECEIVER_NOT_EXPORTED);

        ArrayList<PendingIntent> sentIntents = new ArrayList<>();
        for (int i = 0; i < parts.size(); i++) {
            Intent intent = new Intent(action).setPackage(ctx.getPackageName());
            sentIntents.add(PendingIntent.getBroadcast(ctx, i, intent, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT));
        }

        try {
            if (parts.size() > 1) sms.sendMultipartTextMessage(to, null, parts, sentIntents, null);
            else sms.sendTextMessage(to, null, message, sentIntents.get(0), null);
        } catch (Exception e) {
            finished[0] = true;
            try { ctx.unregisterReceiver(receiver); } catch (Exception ignored) { }
            call.reject("Could not send SMS: " + e.getMessage());
            return;
        }

        // If the phone never reports back (rare), don't leave the button waiting forever.
        main.postDelayed(() -> {
            if (finished[0]) return;
            finished[0] = true;
            try { ctx.unregisterReceiver(receiver); } catch (Exception ignored) { }
            JSObject result = new JSObject();
            result.put("sent", true);
            result.put("unconfirmed", true);
            result.put("parts", parts.size());
            call.resolve(result);
        }, SEND_TIMEOUT_MS);
    }

    private static String failureText(int code) {
        switch (code) {
            case SmsManager.RESULT_ERROR_NO_SERVICE: return "SMS not sent: no mobile signal.";
            case SmsManager.RESULT_ERROR_RADIO_OFF: return "SMS not sent: airplane mode is on.";
            case SmsManager.RESULT_ERROR_NULL_PDU:
            case SmsManager.RESULT_ERROR_GENERIC_FAILURE:
            default: return "SMS not sent (error " + code + "). Check your SIM, balance or SMS pack.";
        }
    }

    // ------------------------------------------------------------------ contacts

    @PluginMethod
    public void pickContact(PluginCall call) {
        Intent pick = new Intent(Intent.ACTION_PICK, ContactsContract.CommonDataKinds.Phone.CONTENT_URI);
        startActivityForResult(call, pick, "contactPicked");
    }

    @ActivityCallback
    private void contactPicked(PluginCall call, ActivityResult result) {
        if (call == null) return;
        JSObject out = new JSObject();
        if (result.getResultCode() != Activity.RESULT_OK || result.getData() == null || result.getData().getData() == null) {
            call.resolve(out);                                   // cancelled: empty result
            return;
        }
        Uri uri = result.getData().getData();
        String[] cols = { ContactsContract.CommonDataKinds.Phone.DISPLAY_NAME, ContactsContract.CommonDataKinds.Phone.NUMBER };
        try (Cursor c = getContext().getContentResolver().query(uri, cols, null, null, null)) {
            if (c != null && c.moveToFirst()) {
                out.put("name", c.getString(0));
                out.put("phone", c.getString(1));
            }
            call.resolve(out);
        } catch (Exception e) {
            call.reject("Couldn't read that contact: " + e.getMessage());
        }
    }
}
