package twomice.gtnh;

import org.lwjglx.input.Mouse;

import cpw.mods.fml.common.FMLCommonHandler;
import cpw.mods.fml.common.Mod;
import cpw.mods.fml.common.event.FMLPreInitializationEvent;
import cpw.mods.fml.common.eventhandler.EventPriority;
import cpw.mods.fml.common.eventhandler.SubscribeEvent;
import cpw.mods.fml.common.gameevent.TickEvent;
import me.eigenraven.lwjgl3ify.api.Lwjgl3Aware;

/** Client only: servers don't need it, and it does nothing unless TwoMice is active. */
@Mod(modid = "twomice", name = "TwoMice", version = "0.1.0", acceptableRemoteVersions = "*", dependencies = "required-after:lwjgl3ify")
@Lwjgl3Aware // otherwise lwjgl3ify renames our org.lwjgl.sdl references and the filter fails to load
public final class TwoMiceMod {

    private static MouseFilter filter; // must never be garbage collected

    @Mod.EventHandler
    public void preInit(FMLPreInitializationEvent event) {
        if (!event.getSide().isClient() || !System.getProperty("os.name").startsWith("Windows")) return;
        try {
            MouseFilter f = new MouseFilter();
            f.install();
            filter = f;
            FMLCommonHandler.instance().bus().register(this);
            event.getModLog().info("TwoMice mouse filter installed");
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
    }

    @SubscribeEvent(priority = EventPriority.HIGHEST)
    public void onRenderTick(TickEvent.RenderTickEvent event) {
        fixHeldButtons(event);
    }
}
