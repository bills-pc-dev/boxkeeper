using System.Runtime.InteropServices;

namespace Vault.Handheld;

/// <summary>The few SDL2 calls the handheld needs: a window, one streaming texture, and buttons. SDL2 ships with Knulli.</summary>
internal static class Sdl
{
    private const string Lib = "libSDL2-2.0.so.0";

    public const uint InitVideo = 0x20, InitJoystick = 0x200, InitGameController = 0x2000;
    public const uint WindowFullscreenDesktop = 0x1001, WindowShown = 0x4;
    public const uint RendererAccelerated = 0x2, RendererSoftware = 0x1;
    public const uint PixelFormatArgb8888 = 0x16362004;
    public const int TextureAccessStreaming = 1;

    public const uint Quit = 0x100, KeyDown = 0x300, JoyButtonDown = 0x603, JoyHatMotion = 0x602,
        ControllerAxisMotion = 0x650, ControllerButtonDown = 0x651, ControllerDeviceAdded = 0x653;

    [DllImport(Lib)] public static extern int SDL_Init(uint flags);
    [DllImport(Lib)] public static extern void SDL_Quit();
    [DllImport(Lib)] public static extern IntPtr SDL_CreateWindow([MarshalAs(UnmanagedType.LPUTF8Str)] string title, int x, int y, int w, int h, uint flags);
    [DllImport(Lib)] public static extern IntPtr SDL_CreateRenderer(IntPtr window, int index, uint flags);
    [DllImport(Lib)] public static extern int SDL_RenderSetLogicalSize(IntPtr renderer, int w, int h);
    [DllImport(Lib)] public static extern IntPtr SDL_CreateTexture(IntPtr renderer, uint format, int access, int w, int h);
    [DllImport(Lib)] public static extern void SDL_DestroyTexture(IntPtr texture);
    [DllImport(Lib)] public static extern int SDL_UpdateTexture(IntPtr texture, IntPtr rect, IntPtr pixels, int pitch);
    [DllImport(Lib)] public static extern int SDL_RenderClear(IntPtr renderer);
    [DllImport(Lib)] public static extern int SDL_RenderCopy(IntPtr renderer, IntPtr texture, IntPtr src, IntPtr dst);
    [DllImport(Lib)] public static extern void SDL_RenderPresent(IntPtr renderer);
    [DllImport(Lib)] public static extern void SDL_GetWindowSize(IntPtr window, out int w, out int h);
    [DllImport(Lib)] public static extern int SDL_WaitEventTimeout(byte[] ev, int timeout);
    [DllImport(Lib)] public static extern int SDL_NumJoysticks();
    [DllImport(Lib)] public static extern bool SDL_IsGameController(int index);
    [DllImport(Lib)] public static extern IntPtr SDL_GameControllerOpen(int index);
    [DllImport(Lib)] public static extern IntPtr SDL_JoystickOpen(int index);
    [DllImport(Lib)] public static extern IntPtr SDL_GameControllerGetJoystick(IntPtr controller);
    [DllImport(Lib)] public static extern int SDL_JoystickInstanceID(IntPtr joystick);
    [DllImport(Lib)] public static extern IntPtr SDL_GameControllerName(IntPtr controller);
    [DllImport(Lib)] public static extern int SDL_ShowCursor(int toggle);
    [DllImport(Lib)] public static extern IntPtr SDL_GetError();
    [DllImport(Lib)] public static extern int SDL_GameControllerAddMappingsFromRW(IntPtr rw, int freerw);
    [DllImport(Lib)] public static extern IntPtr SDL_RWFromFile([MarshalAs(UnmanagedType.LPUTF8Str)] string file, [MarshalAs(UnmanagedType.LPUTF8Str)] string mode);

    public static string Error => Marshal.PtrToStringUTF8(SDL_GetError()) ?? "";
}
