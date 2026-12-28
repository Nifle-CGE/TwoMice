package twomice.gtnh;

import java.lang.reflect.Field;

import org.apache.logging.log4j.Logger;
import org.lwjglx.input.Mouse;

import cpw.mods.fml.common.FMLCommonHandler;
import cpw.mods.fml.common.Mod;
import cpw.mods.fml.common.event.FMLPreInitializationEvent;
import cpw.mods.fml.common.eventhandler.EventPriority;
import cpw.mods.fml.common.eventhandler.SubscribeEvent;
import cpw.mods.fml.common.gameevent.TickEvent;
import me.eigenraven.lwjgl3ify.api.Lwjgl3Aware;
import me.eigenraven.lwjgl3ify.client.MainThreadExec;

/** Client only: servers don't need it, and it does nothing unless TwoMice is active. */
@Mod(modid = "twomice", name = "TwoMice", version = "0.1.1", acceptableRemoteVersions = "*", dependencies = "required-after:lwjgl3ify")
@Lwjgl3Aware // otherwise lwjgl3ify renames our org.lwjgl.sdl references and the filter fails to load
public final class TwoMiceMod {

    private static final int LOCKED_TICKS = 5; // a menu normally unlocks the mouse at once

    private static MouseFilter filter; // must never be garbage collected
    private static MouseUnlocker unlocker;
    private static Object minecraft;
    private static Field currentScreen;
    private static Logger log;
    private static int menuTicks;

    @Mod.EventHandler
    public void preInit(FMLPreInitializationEvent event) {
        if (!event.getSide().isClient() || !System.getProperty("os.name").startsWith("Windows")) return;
        try {
            MouseFilter f = new MouseFilter();
            f.install();
            filter = f;
            FMLCommonHandler.instance().bus().register(this);
            event.getModLog().info("TwoMice mouse filter installed");
            log = event.getModLog();
        } catch (Throwable t) {
            // Never stop the game from starting because of a mouse helper.
            event.getModLog().error("TwoMice mouse filter could not be installed", t);
        }
    }

    // lwjgl3ify also reads held buttons straight from SDL, which merges all mice.
    private static void fixHeldButtons(TickEvent event) {
        if (event.phase == TickEvent.Phase.START && filter.isActive()) Mouse.sdlMouseButtonFlags = filter.buttons();
    }

    @SubscribeEvent(priority = EventPriority.HIGHEST)
    public void onClientTick(TickEvent.ClientTickEvent event) {
        fixHeldButtons(event);
        if (event.phase == TickEvent.Phase.END && log != null) unlockInMenus();
    }

    /** If the mouse is still locked a moment after a menu opened, unlock it and note what was holding it. */
    private static void unlockInMenus() {
        try {
            if (unlocker == null) {
                // By reflection, so that building this mod doesn't need Minecraft itself.
                Class<?> type = Class.forName("net.minecraft.client.Minecraft");
                minecraft = type.getMethod("func_71410_x").invoke(null); // getMinecraft
                currentScreen = type.getField("field_71462_r");
                unlocker = new MouseUnlocker();
            }
            if (currentScreen.get(minecraft) == null || !filter.isActive()) {
                menuTicks = 0;
                return;
            }
            if (++menuTicks < LOCKED_TICKS) return;
            String holder = null;
            if (Mouse.isGrabbed()) {
                Mouse.setGrabbed(false);
                holder = "the game";
            } else if (MouseUnlocker.lockedBySdl()) {
                MainThreadExec.runOnMainThread(MouseUnlocker::unlockSdl);
                holder = "SDL";
            } else {
                String area = unlocker.unclip();
                if (area != null) holder = "Windows, limited to " + area;
            }
            if (holder == null) return;
            menuTicks = 0;
            log.warn("Mouse was still locked in a menu ({}), held by {}: unlocked", currentScreen.get(minecraft).getClass().getName(), holder);
        } catch (Throwable t) {
            log.error("TwoMice menu unlock is off", t);
            log = null;
        }
    }

    @SubscribeEvent(priority = EventPriority.HIGHEST)
    public void onRenderTick(TickEvent.RenderTickEvent event) {
        fixHeldButtons(event);
    }
}
