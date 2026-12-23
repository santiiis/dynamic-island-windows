using System.Runtime.InteropServices;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace DynamicIsland.Services;

/// <summary>
/// Windows' own composition (the engine DWM draws the desktop with) for our windows: what is put in it is drawn and
/// moved on the graphics card by DWM, with nothing copied back to memory and nothing on WPF's one render thread.
/// One compositor for the app, on the UI thread (it needs a DispatcherQueue there, made once beside WPF's).
/// Null where it can't be had: the caller draws the old way then.
/// </summary>
internal static class Composition
{
    private static Compositor? _compositor;
    private static IntPtr _queue;   // kept for the app's life: the compositor needs it
    private static bool _failed;

    public static Compositor? Compositor
    {
        get
        {
            if (_compositor != null || _failed) return _compositor;
            try
            {
                if (Windows.System.DispatcherQueue.GetForCurrentThread() == null)
                {
                    var options = new Native.DispatcherQueueOptions { Size = Marshal.SizeOf<Native.DispatcherQueueOptions>(), ThreadType = 2 /* this thread */, ApartmentType = 0 };
                    int hr = Native.CreateDispatcherQueueController(options, out _queue);
                    if (hr != 0) throw new COMException("CreateDispatcherQueueController", hr);
                }
                _compositor = new Compositor();
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Write("composition: not available (" + e.GetType().Name + ": " + e.Message + "), drawn the old way");
            }
            return _compositor;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateDesktopWindowTarget(IntPtr self, IntPtr hwnd, int isTopmost, out IntPtr target);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateSurfaceForSwapChain(IntPtr self, IntPtr swapChain, out IntPtr surface);

    /// <summary>A picture DWM shows straight from a swap chain Atoll draws into (or null).</summary>
    public static ICompositionSurface? SurfaceFor(IntPtr swapChain)
    {
        var compositor = Compositor;
        if (compositor == null) return null;
        // ICompositorInterop: no projection either
        var iid = new Guid("25297D5C-3AD4-4C9C-B5CF-E36A38512330");
        IntPtr unknown = ((WinRT.IWinRTObject)compositor).NativeObject.ThisPtr;
        if (Marshal.QueryInterface(unknown, in iid, out var interop) != 0) return null;
        try
        {
            var create = Marshal.GetDelegateForFunctionPointer<CreateSurfaceForSwapChain>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(interop), 4 * IntPtr.Size));
            int hr = create(interop, swapChain, out var surface);
            if (hr != 0 || surface == IntPtr.Zero) { Log.Write($"composition: no picture for the swap chain (0x{hr:X8})"); return null; }
            try { return WinRT.MarshalInterface<ICompositionSurface>.FromAbi(surface); }
            finally { Marshal.Release(surface); }
        }
        finally { Marshal.Release(interop); }
    }

    /// <summary>A composition tree for this window (above its own content when topmost), or null.</summary>
    public static DesktopWindowTarget? TargetFor(IntPtr hwnd, bool topmost)
    {
        var compositor = Compositor;
        if (compositor == null) return null;
        // ICompositorDesktopInterop has no projection: its one method is called through the object's table
        var iid = new Guid("29E691FA-4567-4DCA-B319-D0F207EB6807");
        IntPtr unknown = ((WinRT.IWinRTObject)compositor).NativeObject.ThisPtr;
        if (Marshal.QueryInterface(unknown, in iid, out var interop) != 0) return null;
        try
        {
            var table = Marshal.ReadIntPtr(interop);
            var create = Marshal.GetDelegateForFunctionPointer<CreateDesktopWindowTarget>(Marshal.ReadIntPtr(table, 3 * IntPtr.Size));
            int hr = create(interop, hwnd, topmost ? 1 : 0, out var target);
            if (hr != 0 || target == IntPtr.Zero) { Log.Write($"composition: no target for the window (0x{hr:X8})"); return null; }
            try { return DesktopWindowTarget.FromAbi(target); }
            finally { Marshal.Release(target); }
        }
        finally { Marshal.Release(interop); }
    }
}
