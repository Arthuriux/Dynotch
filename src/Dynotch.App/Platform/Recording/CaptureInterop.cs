using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Dynotch.App.Platform.Recording;

/// <summary>
/// Bridges Direct3D 11 (Vortice) and the WinRT capture/media APIs, using the documented interop entry points:
/// <c>CreateDirect3D11DeviceFromDXGIDevice</c>, <c>CreateDirect3D11SurfaceFromDXGISurface</c>,
/// <c>IDirect3DDxgiInterfaceAccess</c> and <c>IGraphicsCaptureItemInterop</c>.
/// </summary>
internal static unsafe class CaptureInterop
{
    private static readonly Guid IidGraphicsCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid IidGraphicsCaptureItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid IidDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    private static readonly Guid IidTexture2D = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11SurfaceFromDXGISurface(nint dxgiSurface, out nint graphicsSurface);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(nint activatableClassId, ref Guid iid, out nint factory);

    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out nint hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(nint hstring);

    /// <summary>A hardware D3D11 device (WARP as a fallback) usable by capture and Media Foundation.</summary>
    public static (ID3D11Device Device, ID3D11DeviceContext Context, IDirect3DDevice WinRtDevice) CreateDevice()
    {
        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0];
        const DeviceCreationFlags flags = DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport;

        var result = D3D11.D3D11CreateDevice(0, DriverType.Hardware, flags, levels, out var device, out var context);
        if (result.Failure)
        {
            result = D3D11.D3D11CreateDevice(0, DriverType.Warp, DeviceCreationFlags.BgraSupport, levels, out device, out context);
            result.CheckError();
        }

        // Capture callbacks, the frame ticker and the encoder all touch the device.
        using (var multithread = context!.QueryInterface<ID3D11Multithread>())
        {
            multithread.SetMultithreadProtected(true);
        }

        using var dxgi = device!.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out var raw));
        try
        {
            return (device, context, MarshalInterface<IDirect3DDevice>.FromAbi(raw));
        }
        finally
        {
            Marshal.Release(raw);
        }
    }

    /// <summary>The D3D11 texture behind a WinRT surface (the caller disposes it).</summary>
    public static ID3D11Texture2D TextureFrom(IDirect3DSurface surface)
    {
        var unknown = MarshalInterface<IDirect3DSurface>.FromManaged(surface);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in IidDxgiInterfaceAccess, out var access));
            try
            {
                // IDirect3DDxgiInterfaceAccess::GetInterface is the first method after IUnknown.
                var getInterface = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(nint**)access)[3];
                var iid = IidTexture2D;
                nint texture;
                Marshal.ThrowExceptionForHR(getInterface(access, &iid, &texture));
                return new ID3D11Texture2D(texture);
            }
            finally
            {
                Marshal.Release(access);
            }
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    /// <summary>Wraps a texture as a WinRT surface (for <c>MediaStreamSample.CreateFromDirect3D11Surface</c>).</summary>
    public static IDirect3DSurface SurfaceFrom(ID3D11Texture2D texture)
    {
        using var dxgiSurface = texture.QueryInterface<IDXGISurface>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(dxgiSurface.NativePointer, out var raw));
        try
        {
            return MarshalInterface<IDirect3DSurface>.FromAbi(raw);
        }
        finally
        {
            Marshal.Release(raw);
        }
    }

    public static GraphicsCaptureItem ItemForMonitor(nint hmonitor) => CreateItem(slot: 4, hmonitor);

    public static GraphicsCaptureItem ItemForWindow(nint hwnd) => CreateItem(slot: 3, hwnd);

    /// <summary>IGraphicsCaptureItemInterop: slot 3 = CreateForWindow, slot 4 = CreateForMonitor.</summary>
    private static GraphicsCaptureItem CreateItem(int slot, nint handle)
    {
        const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(className, className.Length, out var hstring));
        try
        {
            var iid = IidGraphicsCaptureItemInterop;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(hstring, ref iid, out var factory));
            try
            {
                var create = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(nint**)factory)[slot];
                var itemIid = IidGraphicsCaptureItem;
                nint raw;
                Marshal.ThrowExceptionForHR(create(factory, handle, &itemIid, &raw));
                try
                {
                    return GraphicsCaptureItem.FromAbi(raw);
                }
                finally
                {
                    Marshal.Release(raw);
                }
            }
            finally
            {
                Marshal.Release(factory);
            }
        }
        finally
        {
            WindowsDeleteString(hstring);
        }
    }
}
