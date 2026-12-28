package twomice.gtnh;

import java.nio.ByteBuffer;
import java.util.HashMap;
import java.util.Map;

import org.lwjgl.sdl.SDLEvents;
import org.lwjgl.sdl.SDLKeyboard;
import org.lwjgl.sdl.SDLMouse;
import org.lwjgl.sdl.SDL_EventFilterI;
import org.lwjgl.system.JNI;
import org.lwjgl.system.MemoryUtil;
import org.lwjgl.system.SharedLibrary;
import org.lwjgl.system.windows.WindowsLibrary;

import me.eigenraven.lwjgl3ify.api.Lwjgl3Aware;

/**
 * SDL labels each event with the mouse it came from; events re-sent by TwoMice, and all events in menus, have id 0.
 * While TwoMice is active and the game holds the cursor, we listen to the main mouse directly, at its full rate, and
 * ignore both the second mouse and the copies TwoMice re-sends. In menus, only id 0 follows the main cursor.
 */
@Lwjgl3Aware // keep our org.lwjgl.sdl references as they are
public final class MouseFilter implements SDL_EventFilterI {

    private static final int MOTION = 0x400, DOWN = 0x401, UP = 0x402, WHEEL = 0x403;
    private static final int TOUCH_ID = -1, PEN_ID = -2;
    private static final int SYNCHRONIZE = 0x100000;
    private static final long CHECK_EVERY_NANOS = 100_000_000L;

    // Created by TwoMice while the mice are split; Windows removes them if TwoMice closes or crashes.
    private static final ByteBuffer ACTIVE = MemoryUtil.memUTF16("Local\\TwoMice.Active");
    private static final String SECOND = "Local\\TwoMice.Second.";

    private final long openEvent, closeHandle;
    private final Map<Integer, Integer> held = new HashMap<Integer, Integer>(); // button the game sees held -> its mouse
    private final Map<Integer, Boolean> second = new HashMap<Integer, Boolean>(); // mouse -> is it the second one?
    private long nextCheck = System.nanoTime();
    private boolean active;
    private boolean mainSeen; // the main mouse does reach us directly
    private volatile int buttons;

    public MouseFilter() {
        SharedLibrary kernel32 = new WindowsLibrary("kernel32");
        openEvent = kernel32.getFunctionAddress("OpenEventW");
        closeHandle = kernel32.getFunctionAddress("CloseHandle");
        if (openEvent == 0 || closeHandle == 0) throw new IllegalStateException("kernel32 functions not found");
    }

    /** SDL keeps a pointer to this object: the caller must hold a reference to it for good. */
    public void install() {
        SDLEvents.SDL_SetEventFilter(this, 0);
    }

    public synchronized boolean isActive() {
        long now = System.nanoTime();
        if (now - nextCheck >= 0) {
            nextCheck = now + CHECK_EVERY_NANOS;
            active = exists(ACTIVE);
            second.clear();
            if (!active) mainSeen = false;
        }
        return active;
    }

    private boolean exists(ByteBuffer signal) {
        long handle = JNI.callPP(SYNCHRONIZE, 0, MemoryUtil.memAddress(signal), openEvent);
        if (handle != 0) JNI.callPI(handle, closeHandle);
        return handle != 0;
    }

    private boolean isSecond(int device) {
        if (device == 0) return false;
        Boolean known = second.get(device);
        if (known == null) {
            ByteBuffer name = MemoryUtil.memUTF16(SECOND + Integer.toHexString(device));
            try {
                known = exists(name);
            } finally {
                MemoryUtil.memFree(name);
            }
            second.put(device, known);
        }
        return known;
    }

    private static boolean cursorHeldByGame() {
        long window = SDLKeyboard.SDL_GetKeyboardFocus();
        return window != 0 && SDLMouse.SDL_GetWindowRelativeMouseMode(window);
    }

    /** Buttons held according to the events the game received, as SDL button flags. */
    public int buttons() {
        return buttons;
    }

    /** Returns false to drop the event. */
    @Override
    public synchronized boolean invoke(long userdata, long event) {
        int type = MemoryUtil.memGetInt(event);
        if (type < MOTION || type > WHEEL) return true;
        int device = MemoryUtil.memGetInt(event + 20);

        boolean split = isActive() && device != TOUCH_ID && device != PEN_ID;
        boolean drop = false;
        if (split) {
            if (isSecond(device)) drop = true;
            else if (cursorHeldByGame()) {
                if (device != 0 && type == MOTION) mainSeen = true;
                drop = device == 0 && mainSeen;
            } else drop = device != 0;
        }
        if (type == WHEEL) return !split || device == 0; // some SDL versions never say which mouse scrolled, but id 0 is always sorted by TwoMice
        if (type == MOTION) return !drop;

        int button = MemoryUtil.memGetByte(event + 24) & 0xFF;
        Integer holder = held.get(button);
        if (type == DOWN) {
            if (drop || split && holder != null) return false; // the copy of a press we already have
            held.put(button, device);
        } else {
            if (holder == null) {
                if (split) return false; // the copy of a release we already had
            } else if (drop && holder != device) return false; // someone else's release
            held.remove(button);
        }
        int flags = 0;
        for (int b : held.keySet()) flags |= 1 << (b - 1);
        buttons = flags;
        return true;
    }
}
