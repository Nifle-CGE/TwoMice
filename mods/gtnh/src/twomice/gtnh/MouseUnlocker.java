package twomice.gtnh;

import java.nio.IntBuffer;

import org.lwjgl.sdl.SDLKeyboard;
import org.lwjgl.sdl.SDLMouse;
import org.lwjgl.system.JNI;
import org.lwjgl.system.MemoryUtil;
import org.lwjgl.system.SharedLibrary;
import org.lwjgl.system.windows.WindowsLibrary;

import me.eigenraven.lwjgl3ify.api.Lwjgl3Aware;

/** Safety net: the mouse sometimes stays locked in the game window although a menu is open. */
@Lwjgl3Aware // keep our org.lwjgl.sdl references as they are
public final class MouseUnlocker {

    private final long getClip, clip, metrics;
    private final IntBuffer rect = MemoryUtil.memAllocInt(4); // lives as long as the game

    public MouseUnlocker() {
        SharedLibrary user32 = new WindowsLibrary("user32");
        getClip = user32.getFunctionAddress("GetClipCursor");
        clip = user32.getFunctionAddress("ClipCursor");
        metrics = user32.getFunctionAddress("GetSystemMetrics");
        if (getClip == 0 || clip == 0 || metrics == 0) throw new IllegalStateException("user32 functions not found");
    }

    /** SDL still locks the mouse of the focused game window. */
    public static boolean lockedBySdl() {
        long window = SDLKeyboard.SDL_GetKeyboardFocus();
        return window != 0 && SDLMouse.SDL_GetWindowRelativeMouseMode(window);
    }

    /** Must run on SDL's main thread. */
    public static void unlockSdl() {
        long window = SDLKeyboard.SDL_GetKeyboardFocus();
        if (window != 0) SDLMouse.SDL_SetWindowRelativeMouseMode(window, false);
    }

    /** Lifts a leftover Windows limit on where the cursor can go; returns that limit, or null if there was none. */
    public synchronized String unclip() {
        if (SDLKeyboard.SDL_GetKeyboardFocus() == 0) return null; // not ours to lift
        if (JNI.callPI(MemoryUtil.memAddress(rect), getClip) == 0) return null;
        int width = rect.get(2) - rect.get(0), height = rect.get(3) - rect.get(1);
        if (width >= JNI.callI(78, metrics) && height >= JNI.callI(79, metrics)) return null; // the whole desktop
        JNI.callPI(0L, clip);
        return rect.get(0) + "," + rect.get(1) + " " + width + "x" + height;
    }
}
