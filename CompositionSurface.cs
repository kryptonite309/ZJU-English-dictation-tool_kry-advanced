using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace EnglishDictationTool
{
    // A transparent DirectComposition layer on the existing question HWND. No
    // child windows, hit testing, extra install or duplicate copy of the prompt.
    // Only the rendering thread owns these COM references. Slots include IUnknown
    // and all base interfaces, as defined in the Windows SDK (dxgi1_3.h, dcomp.h,
    // d2d1.h). Bind delegates once per surface, never per drawing operation.
    internal sealed class CompositionSurface : IDisposable
    {
        internal static T Bind<T>(IntPtr instance, int slot) where T : class
        {
            if (instance == IntPtr.Zero) throw new InvalidOperationException("Missing graphics interface");
            IntPtr method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(method, typeof(T));
        }

        internal static void Check(int hr)
        {
            if (hr < 0) Marshal.ThrowExceptionForHR(hr, new IntPtr(-1));
        }

        internal static void Release(ref IntPtr value)
        {
            if (value == IntPtr.Zero) return;
            Marshal.Release(value);
            value = IntPtr.Zero;
        }

        [DllImport("d3d11.dll", ExactSpelling = true)]
        private static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, int flags,
            IntPtr levels, int levelsCount, int sdk, out IntPtr device, IntPtr level, IntPtr context);
        [DllImport("dcomp.dll", ExactSpelling = true)]
        private static extern int DCompositionCreateDevice(IntPtr device, ref Guid iid, out IntPtr result);
        [DllImport("d2d1.dll", ExactSpelling = true)]
        private static extern int D2D1CreateFactory(int type, ref Guid iid, IntPtr options, out IntPtr result);

        [StructLayout(LayoutKind.Sequential)]
        private struct SwapDescription
        {
            internal int Width, Height, Format, Stereo, Samples, Quality, Usage, Buffers,
                Scaling, Effect, Alpha, Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TargetProperties
        {
            internal int Type, Format, Alpha;
            internal float DpiX, DpiY;
            internal int Usage, Level;
        }

        // D3D11/DXGI, DirectComposition and Direct2D all use the Winapi convention.
        internal delegate int Create(IntPtr self, out IntPtr result);
        internal delegate int Finish(IntPtr self);
        private delegate int Parent(IntPtr self, ref Guid type, out IntPtr result);
        private delegate int SwapForComposition(IntPtr self, IntPtr device, ref SwapDescription desc,
            IntPtr output, out IntPtr swap);
        private delegate int Buffer(IntPtr self, int index, ref Guid type, out IntPtr result);
        private delegate int CreateTarget(IntPtr self, IntPtr hwnd, int above, out IntPtr result);
        private delegate int SetObject(IntPtr self, IntPtr value);
        private delegate int SetLatency(IntPtr self, int frames);
        private delegate IntPtr GetEvent(IntPtr self);
        private delegate int CreateRenderTarget(IntPtr self, IntPtr surface, ref TargetProperties properties,
            out IntPtr target);
        private delegate int PresentFrame(IntPtr self, int interval, int flags);

        private sealed class FrameEvent : WaitHandle
        {
            internal FrameEvent(IntPtr handle)
            {
                if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                    throw new NotSupportedException("No swap-chain timing event");
                SafeWaitHandle = new SafeWaitHandle(handle, true);
            }
        }

        private IntPtr device, factory, composition, target, visual, swapChain, drawing;
        private PresentFrame present;
        private FrameEvent frameEvent;
        internal IntPtr Factory { get { return factory; } }
        internal IntPtr Drawing { get { return drawing; } }
        internal WaitHandle Ready { get { return frameEvent; } }
        internal Size Size { get; private set; }

        internal CompositionSurface(IntPtr window)
        {
            IntPtr dxgi = IntPtr.Zero;
            try
            {
                // Hardware D3D11, BGRA support. No WARP or software driver in the fast path.
                Check(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7,
                    out device, IntPtr.Zero, IntPtr.Zero));
                var deviceId = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
                Check(Marshal.QueryInterface(device, ref deviceId, out dxgi));
                var compId = new Guid("c37ea93a-e7aa-450d-b16f-9746cb0407f3");
                Check(DCompositionCreateDevice(dxgi, ref compId, out composition));
                Check(Bind<CreateTarget>(composition, 6)(composition, window, 1, out target));
                Check(Bind<Create>(composition, 7)(composition, out visual));
                Check(Bind<SetObject>(target, 3)(target, visual));
                var factoryId = new Guid("06152247-6f50-465a-9245-118bfd3b6007");
                Check(D2D1CreateFactory(0, ref factoryId, IntPtr.Zero, out factory));
            }
            catch { Dispose(); throw; }
            finally { Release(ref dxgi); }
        }

        internal void Allocate(Size size)
        {
            if (Size == size && drawing != IntPtr.Zero) return;
            FreeBuffers();
            IntPtr dxgi = IntPtr.Zero, adapter = IntPtr.Zero, creator = IntPtr.Zero;
            IntPtr chain = IntPtr.Zero, buffer = IntPtr.Zero;
            try
            {
                var deviceId = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
                Check(Marshal.QueryInterface(device, ref deviceId, out dxgi));
                Check(Bind<Create>(dxgi, 7)(dxgi, out adapter));
                var creatorId = new Guid("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
                Check(Bind<Parent>(adapter, 6)(adapter, ref creatorId, out creator));
                // BGRA8, premultiplied, flip sequential. The waitable object limits
                // the queue to one frame and follows the monitor's refresh rate.
                var desc = new SwapDescription {
                    Width = size.Width, Height = size.Height, Format = 87, Samples = 1,
                    Usage = 0x20, Buffers = 2, Effect = 3, Alpha = 1, Flags = 64
                };
                Check(Bind<SwapForComposition>(creator, 24)(creator, device, ref desc, IntPtr.Zero, out chain));
                var chainId = new Guid("a8be2ac4-199f-4946-b331-79599fb98de7");
                Check(Marshal.QueryInterface(chain, ref chainId, out swapChain));
                Check(Bind<SetLatency>(swapChain, 31)(swapChain, 1));
                frameEvent = new FrameEvent(Bind<GetEvent>(swapChain, 33)(swapChain));
                present = Bind<PresentFrame>(swapChain, 8);
                var surfaceId = new Guid("cafcb56c-6ac3-4889-bf47-9e23bbd260ec");
                Check(Bind<Buffer>(swapChain, 9)(swapChain, 0, ref surfaceId, out buffer));
                var properties = new TargetProperties {
                    Type = 2, Format = desc.Format, Alpha = 1, DpiX = 96, DpiY = 96
                };
                Check(Bind<CreateRenderTarget>(factory, 15)(factory, buffer, ref properties, out drawing));
                Size = size;
            }
            finally
            {
                Release(ref buffer); Release(ref chain); Release(ref creator);
                Release(ref adapter); Release(ref dxgi);
            }
        }

        internal void Present()
        {
            Check(present(swapChain, 1, 0));
        }

        // Attach only after a transparent frame has been submitted.
        internal void Attach()
        {
            Check(Bind<SetObject>(visual, 15)(visual, swapChain));
            Check(Bind<Finish>(composition, 3)(composition));
        }

        internal void FreeBuffers()
        {
            if (swapChain != IntPtr.Zero)
            {
                Bind<SetObject>(visual, 15)(visual, IntPtr.Zero);
                Bind<Finish>(composition, 3)(composition);
            }
            if (frameEvent != null) { frameEvent.Dispose(); frameEvent = null; }
            Release(ref drawing);
            Release(ref swapChain);
            Size = Size.Empty;
        }

        public void Dispose()
        {
            FreeBuffers();
            Release(ref visual); Release(ref target); Release(ref composition);
            Release(ref factory); Release(ref device);
        }
    }
}