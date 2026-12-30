using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Harbor.App.Interop;
using Harbor.Core;

namespace Harbor.App.Services;

/// <summary>
/// Live frosted-glass backdrop for the Dock pill. A hidden, fully transparent, click-through
/// magnifier control on a dedicated capture thread samples the screen behind the pill (with the
/// Dock window excluded from the sample), the snapshot is blurred and saturation-boosted in
/// software (<see cref="DockBlur"/>), and the result is written into a reused bitmap on the UI
/// thread whenever the pixels behind the Dock change. This renders real background blur even
/// where Windows' own acrylic/DWM backdrop is unavailable or draws flat, and never hides Harbor's
/// windows from screen capture. When the capture cannot start, the Dock falls back to its opaque
/// themed pill.
/// </summary>
internal sealed class DockBackdrop : IDisposable
{
    private const int ActivePollMs = 48;
    private const int IdlePollMs = 600;
    private const int ActiveHoldMs = 2000;
    private const double BlurRadiusDip = 12.0;
    private const double Saturation = 1.38;
    private const double Brightness = 1.06;
    private const int BlurPasses = 3;

    private readonly Dispatcher _dispatcher;
    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;

    // UI-thread state (never touched by the capture thread).
    private WriteableBitmap? _bitmap;
    private bool _hasFrame;
    private bool _active;
    private bool _disposed;
    private bool _unavailable;
    private int _generation;
    private int _uiPillLeft;
    private int _uiPillTop;
    private int _uiPillWidth;
    private int _uiPillHeight;
    private double _uiScale;
    private nint _uiExclude;
    private int _uiScreenX;
    private int _uiScreenY;
    private int _uiScreenWidth;
    private int _uiScreenHeight;

    // Shared between the UI thread and the capture thread, guarded by _gate.
    private CaptureConfig? _config;
    private bool _refresh;
    private bool _stop;
    private byte[]? _pendingFrame;
    private int _pendingWidth;
    private int _pendingHeight;
    private int _pendingGeneration;
    private bool _pendingQueued;
    private byte[]? _recycled;

    public DockBackdrop()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _thread = new Thread(CaptureThreadMain)
        {
            IsBackground = true,
            Name = "Harbor Dock Backdrop",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// <summary>The blurred pill bitmap, or null until a frame exists (or after a failure).</summary>
    public WriteableBitmap? Bitmap => _hasFrame ? _bitmap : null;

    /// <summary>A fresh backdrop frame was written into the bitmap.</summary>
    public event Action? Updated;

    /// <summary>The capture could not be configured or stopped working; fall back to opaque.</summary>
    public event Action? Failed;

    /// <summary>
    /// Samples the screen behind the given physical-pixel pill rectangle. <paramref name="excludeWindow"/>
    /// (the Dock window) is excluded from the sample. Safe to call every layout frame: unchanged
    /// geometry does nothing while active, and resumes a suspended capture otherwise.
    /// </summary>
    public bool Configure(int pillLeft, int pillTop, int pillWidth, int pillHeight, double scale, nint excludeWindow)
    {
        if (_disposed || _unavailable)
        {
            return false;
        }

        if (pillWidth <= 0 || pillHeight <= 0 || scale <= 0)
        {
            Suspend();
            return false;
        }

        var screenX = MagnifierNative.GetSystemMetrics(MagnifierNative.SmXVirtualScreen);
        var screenY = MagnifierNative.GetSystemMetrics(MagnifierNative.SmYVirtualScreen);
        var screenWidth = MagnifierNative.GetSystemMetrics(MagnifierNative.SmCxVirtualScreen);
        var screenHeight = MagnifierNative.GetSystemMetrics(MagnifierNative.SmCyVirtualScreen);
        if (screenWidth <= 0 || screenHeight <= 0)
        {
            Suspend();
            return false;
        }

        if (_active
            && pillLeft == _uiPillLeft
            && pillTop == _uiPillTop
            && pillWidth == _uiPillWidth
            && pillHeight == _uiPillHeight
            && Math.Abs(scale - _uiScale) < 0.0001
            && excludeWindow == _uiExclude
            && screenX == _uiScreenX
            && screenY == _uiScreenY
            && screenWidth == _uiScreenWidth
            && screenHeight == _uiScreenHeight)
        {
            return true;
        }

        // Geometry changed: keep showing the previous blurred frame stretched until a fresh one
        // for the new rectangle arrives, so resizing or pinning never flashes the opaque fallback.
        _active = true;
        _uiPillLeft = pillLeft;
        _uiPillTop = pillTop;
        _uiPillWidth = pillWidth;
        _uiPillHeight = pillHeight;
        _uiScale = scale;
        _uiExclude = excludeWindow;
        _uiScreenX = screenX;
        _uiScreenY = screenY;
        _uiScreenWidth = screenWidth;
        _uiScreenHeight = screenHeight;
        var generation = ++_generation;
        lock (_gate)
        {
            _config = new CaptureConfig(
                generation,
                pillLeft,
                pillTop,
                pillWidth,
                pillHeight,
                scale,
                excludeWindow,
                screenX,
                screenY,
                screenWidth,
                screenHeight);
            _refresh = true;
        }

        _wake.Set();
        return true;
    }

    public void Suspend()
    {
        if (_disposed || !_active)
        {
            return;
        }

        _active = false;
        lock (_gate)
        {
            _config = null;
            _refresh = false;
        }

        _wake.Set();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_gate)
        {
            _stop = true;
            _config = null;
            _pendingFrame = null;
            _recycled = null;
        }

        _wake.Set();
        if (_thread.Join(2000))
        {
            _wake.Dispose();
        }
        else
        {
            // The capture thread is blocked inside the magnifier API; it is a background thread, so
            // letting it finish on its own is safe. Its wake handle stays alive for the process.
        }

        _bitmap = null;
        _hasFrame = false;
        GC.SuppressFinalize(this);
    }

    private void CaptureThreadMain()
    {
        CaptureState? state = null;
        long lastChangeTick = 0;
        try
        {
            while (true)
            {
                CaptureConfig? config;
                bool refresh;
                lock (_gate)
                {
                    if (_stop)
                    {
                        break;
                    }

                    config = _config;
                    refresh = _refresh;
                    _refresh = false;
                }

                if (config is null)
                {
                    state?.Dispose();
                    state = null;
                    _wake.WaitOne();
                    continue;
                }

                if (state is null || state.Generation != config.Generation)
                {
                    state?.Dispose();
                    state = CaptureState.TryCreate(config, this);
                    if (state is null)
                    {
                        ReportFailure();
                        break;
                    }

                    refresh = true;
                    lastChangeTick = 0;
                }

                if (!refresh)
                {
                    var now = Environment.TickCount64;
                    var active = lastChangeTick != 0 && now - lastChangeTick < ActiveHoldMs;
                    if (_wake.WaitOne(active ? ActivePollMs : IdlePollMs))
                    {
                        // A configuration change, refresh request, suspend or stop arrived; handle
                        // it at the top of the loop instead of polling stale state.
                        continue;
                    }
                }

                try
                {
                    if (state.Sample())
                    {
                        lastChangeTick = Environment.TickCount64;
                    }
                }
                catch (Exception)
                {
                    state.Dispose();
                    state = null;
                    ReportFailure();
                    break;
                }
            }
        }
        finally
        {
            state?.Dispose();
        }
    }

    private byte[] RentFrameBuffer(int length)
    {
        lock (_gate)
        {
            if (_recycled is { } buffer && buffer.Length == length)
            {
                _recycled = null;
                return buffer;
            }
        }

        return new byte[length];
    }

    private void ReturnFrameBuffer(byte[] buffer)
    {
        lock (_gate)
        {
            _recycled = buffer;
        }
    }

    private void PostFrame(byte[] frame, int width, int height, int generation)
    {
        var post = false;
        lock (_gate)
        {
            if (_stop || _config is null || _config.Generation != generation)
            {
                _recycled = frame;
                return;
            }

            // A newer frame supersedes a pending one that the UI thread has not picked up yet.
            _recycled = _pendingFrame ?? _recycled;
            _pendingFrame = frame;
            _pendingWidth = width;
            _pendingHeight = height;
            _pendingGeneration = generation;
            if (!_pendingQueued)
            {
                _pendingQueued = true;
                post = true;
            }
        }

        if (post)
        {
            try
            {
                _dispatcher.BeginInvoke(DeliverFrame, DispatcherPriority.Render);
            }
            catch (Exception)
            {
                // The UI thread is shutting down; there is nothing left to paint.
            }
        }
    }

    private void DeliverFrame()
    {
        byte[]? frame;
        int width;
        int height;
        int generation;
        lock (_gate)
        {
            frame = _pendingFrame;
            width = _pendingWidth;
            height = _pendingHeight;
            generation = _pendingGeneration;
            _pendingFrame = null;
            _pendingQueued = false;
        }

        if (frame is null)
        {
            return;
        }

        if (_disposed || generation != _generation)
        {
            ReturnFrameBuffer(frame);
            return;
        }

        if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
        {
            _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, width, height), frame, width * DockBlur.BytesPerPixel, 0);
        _hasFrame = true;
        ReturnFrameBuffer(frame);
        Updated?.Invoke();
    }

    private void ReportFailure()
    {
        try
        {
            _dispatcher.BeginInvoke(new Action(() =>
            {
                if (_disposed)
                {
                    return;
                }

                _unavailable = true;
                _active = false;
                _hasFrame = false;
                Failed?.Invoke();
            }));
        }
        catch (Exception)
        {
            // The UI thread is shutting down.
        }
    }

    private sealed record CaptureConfig(
        int Generation,
        int PillLeft,
        int PillTop,
        int PillWidth,
        int PillHeight,
        double Scale,
        nint ExcludeWindow,
        int ScreenX,
        int ScreenY,
        int ScreenWidth,
        int ScreenHeight);

    /// <summary>
    /// Owns the hidden magnifier window and the capture/blur buffers. Created, used and disposed
    /// exclusively on the capture thread.
    /// </summary>
    private sealed class CaptureState : IDisposable
    {
        private readonly int _generation;
        private readonly int _pillWidth;
        private readonly int _pillHeight;
        private readonly int _sourceLeft;
        private readonly int _sourceTop;
        private readonly int _sourceWidth;
        private readonly int _sourceHeight;
        private readonly int _margin;
        private readonly int _blurRadius;
        private readonly int _expandOffsetX;
        private readonly int _expandOffsetY;
        private readonly byte[] _capture;
        private readonly byte[] _expanded;
        private readonly byte[] _scratch;
        private readonly RECT _sourceRect;
        private readonly DockBackdrop _owner;
        private MagnifierNative.MagImageScalingCallback? _callback;

        private nint _hwnd;
        private bool _magnifierInitialized;
        private ulong _lastHash;
        private bool _changed;
        private bool _disposed;
        private byte[]? _output;

        private CaptureState(
            CaptureConfig config,
            nint hwnd,
            int sourceLeft,
            int sourceTop,
            int sourceWidth,
            int sourceHeight,
            int margin,
            int blurRadius,
            int expandOffsetX,
            int expandOffsetY,
            byte[] capture,
            byte[] expanded,
            byte[] scratch,
            DockBackdrop owner)
        {
            _generation = config.Generation;
            _pillWidth = config.PillWidth;
            _pillHeight = config.PillHeight;
            _sourceLeft = sourceLeft;
            _sourceTop = sourceTop;
            _sourceWidth = sourceWidth;
            _sourceHeight = sourceHeight;
            _margin = margin;
            _blurRadius = blurRadius;
            _expandOffsetX = expandOffsetX;
            _expandOffsetY = expandOffsetY;
            _capture = capture;
            _expanded = expanded;
            _scratch = scratch;
            _sourceRect = new RECT
            {
                Left = sourceLeft,
                Top = sourceTop,
                Right = sourceLeft + sourceWidth,
                Bottom = sourceTop + sourceHeight,
            };
            _owner = owner;
            _hwnd = hwnd;
            _magnifierInitialized = true;
        }

        public int Generation => _generation;

        public static CaptureState? TryCreate(CaptureConfig config, DockBackdrop owner)
        {
            var blurRadius = Math.Clamp((int)Math.Round(BlurRadiusDip * config.Scale), 4, 40);
            var margin = blurRadius * BlurPasses;
            var desiredLeft = config.PillLeft - margin;
            var desiredTop = config.PillTop - margin;
            var captureLeft = Math.Max(desiredLeft, config.ScreenX);
            var captureTop = Math.Max(desiredTop, config.ScreenY);
            var captureRight = Math.Min(config.PillLeft + config.PillWidth + margin, config.ScreenX + config.ScreenWidth);
            var captureBottom = Math.Min(config.PillTop + config.PillHeight + margin, config.ScreenY + config.ScreenHeight);
            if (captureRight <= captureLeft || captureBottom <= captureTop)
            {
                Log.Warn("Dock backdrop: empty capture rectangle");
                return null;
            }

            var sourceWidth = captureRight - captureLeft;
            var sourceHeight = captureBottom - captureTop;
            nint hwnd = nint.Zero;
            var magnifierInitialized = false;
            MagnifierNative.MagImageScalingCallback? callback = null;
            try
            {
                if (!MagnifierNative.MagInitialize())
                {
                    Log.Warn("Dock backdrop: MagInitialize failed");
                    return null;
                }

                magnifierInitialized = true;
                var exStyle = (uint)(NativeMethods.WS_EX_TOOLWINDOW
                    | NativeMethods.WS_EX_NOACTIVATE
                    | NativeMethods.WS_EX_TRANSPARENT
                    | NativeMethods.WS_EX_LAYERED)
                    | MagnifierNative.WsExTopmost;
                hwnd = MagnifierNative.CreateWindowEx(
                    exStyle,
                    "Magnifier",
                    "",
                    MagnifierNative.WsPopup | MagnifierNative.WsVisible,
                    0,
                    0,
                    sourceWidth,
                    sourceHeight,
                    nint.Zero,
                    nint.Zero,
                    nint.Zero,
                    nint.Zero);
                if (hwnd == nint.Zero)
                {
                    Log.Warn("Dock backdrop: CreateWindowEx(Magnifier) failed");
                    MagnifierNative.MagUninitialize();
                    return null;
                }

                // Invisible and click-through: the hidden control only exists to be composited so
                // the magnifier engine keeps delivering the pixels under its source rectangle.
                MagnifierNative.SetLayeredWindowAttributes(hwnd, 0, 0, MagnifierNative.LwaAlpha);

                var state = new CaptureState(
                    config,
                    hwnd,
                    captureLeft,
                    captureTop,
                    sourceWidth,
                    sourceHeight,
                    margin,
                    blurRadius,
                    captureLeft - desiredLeft,
                    captureTop - desiredTop,
                    new byte[sourceWidth * sourceHeight * DockBlur.BytesPerPixel],
                    new byte[(config.PillWidth + 2 * margin) * (config.PillHeight + 2 * margin) * DockBlur.BytesPerPixel],
                    new byte[(config.PillWidth + 2 * margin) * (config.PillHeight + 2 * margin) * DockBlur.BytesPerPixel],
                    owner);
                callback = state.OnImageScaling;
                state._callback = callback;
                if (!MagnifierNative.MagSetImageScalingCallback(hwnd, callback))
                {
                    Log.Warn("Dock backdrop: MagSetImageScalingCallback failed");
                    state.Dispose();
                    return null;
                }

                var transform = MagnifierNative.MAGTRANSFORM.Identity;
                if (!MagnifierNative.MagSetWindowTransform(hwnd, ref transform))
                {
                    Log.Warn("Dock backdrop: MagSetWindowTransform failed");
                    state.Dispose();
                    return null;
                }

                if (config.ExcludeWindow != nint.Zero)
                {
                    var filters = new[] { config.ExcludeWindow };
                    if (!MagnifierNative.MagSetWindowFilterList(hwnd, MagnifierNative.MwFilterModeExclude, filters.Length, filters))
                    {
                        Log.Warn("Dock backdrop: MagSetWindowFilterList failed");
                        state.Dispose();
                        return null;
                    }
                }

                if (!MagnifierNative.MagSetWindowSource(hwnd, state._sourceRect))
                {
                    Log.Warn("Dock backdrop: MagSetWindowSource failed");
                    state.Dispose();
                    return null;
                }

                PumpMessages();
                return state;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                Log.Warn("Dock backdrop: magnifier API missing", ex);
                if (hwnd != nint.Zero)
                {
                    try
                    {
                        MagnifierNative.DestroyWindow(hwnd);
                    }
                    catch (Exception)
                    {
                    }
                }

                if (magnifierInitialized)
                {
                    try
                    {
                        MagnifierNative.MagUninitialize();
                    }
                    catch (Exception)
                    {
                    }
                }

                return null;
            }
        }

        /// <summary>Samples the current screen and delivers a blurred frame when the pixels changed.</summary>
        public bool Sample()
        {
            PumpMessages();
            _changed = false;
            if (!MagnifierNative.MagSetWindowSource(_hwnd, _sourceRect))
            {
                throw new InvalidOperationException("The Dock backdrop sample failed.");
            }

            PumpMessages();
            if (!_changed)
            {
                return false;
            }

            var desiredWidth = _pillWidth + 2 * _margin;
            var desiredHeight = _pillHeight + 2 * _margin;
            DockBlur.Expand(
                _capture,
                _sourceWidth,
                _sourceHeight,
                _expandOffsetX,
                _expandOffsetY,
                _expanded,
                desiredWidth,
                desiredHeight);
            DockBlur.Blur(_expanded, _scratch, desiredWidth, desiredHeight, _blurRadius, BlurPasses);
            DockBlur.Saturate(_expanded, desiredWidth, desiredHeight, Saturation);
            DockBlur.Brighten(_expanded, desiredWidth, desiredHeight, Brightness);
            var output = _output ??= _owner.RentFrameBuffer(_pillWidth * _pillHeight * DockBlur.BytesPerPixel);
            DockBlur.Crop(_expanded, desiredWidth, _margin, _margin, output, _pillWidth, _pillHeight);
            _output = null;
            _owner.PostFrame(output, _pillWidth, _pillHeight, _generation);
            return true;
        }

        /// <summary>
        /// Drains window messages queued for the hidden magnifier window so the capture thread,
        /// which has no dispatcher loop, does not accumulate messages over a long session.
        /// </summary>
        private static void PumpMessages()
        {
            while (MagnifierNative.PeekMessage(
                out var message,
                nint.Zero,
                0,
                0,
                MagnifierNative.PmRemove))
            {
                MagnifierNative.TranslateMessage(ref message);
                MagnifierNative.DispatchMessage(ref message);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_hwnd != nint.Zero)
            {
                try
                {
                    MagnifierNative.DestroyWindow(_hwnd);
                }
                catch (Exception)
                {
                }

                _hwnd = nint.Zero;
            }

            if (_magnifierInitialized)
            {
                try
                {
                    MagnifierNative.MagUninitialize();
                }
                catch (Exception)
                {
                }

                _magnifierInitialized = false;
            }

            _callback = null;
            _output = null;
        }

        private bool OnImageScaling(
            nint hwnd,
            nint srcdata,
            MagnifierNative.MAGIMAGEHEADER srcheader,
            nint destdata,
            MagnifierNative.MAGIMAGEHEADER destheader,
            RECT unclipped,
            RECT clipped,
            nint dirty)
        {
            if (srcheader.Width != (uint)_sourceWidth || srcheader.Height != (uint)_sourceHeight)
            {
                return true;
            }

            var rowBytes = (int)srcheader.Width * DockBlur.BytesPerPixel;
            var stride = (int)srcheader.Stride;
            var height = (int)srcheader.Height;
            if (stride < rowBytes || height <= 0)
            {
                return true;
            }

            try
            {
                if (stride == rowBytes)
                {
                    Marshal.Copy(srcdata, _capture, 0, rowBytes * height);
                }
                else
                {
                    for (var y = 0; y < height; y++)
                    {
                        Marshal.Copy(srcdata + y * stride, _capture, y * rowBytes, rowBytes);
                    }
                }
            }
            catch (Exception)
            {
                return true;
            }

            var hash = Fnv1a64(_capture);
            if (hash != _lastHash)
            {
                _lastHash = hash;
                _changed = true;
            }

            return true;
        }

        private static ulong Fnv1a64(byte[] data)
        {
            var hash = 1469598103934665603UL;
            var words = MemoryMarshal.Cast<byte, uint>(data.AsSpan());
            for (var i = 0; i < words.Length; i++)
            {
                hash = (hash ^ words[i]) * 1099511628211UL;
            }

            return hash;
        }
    }
}
