using System.Windows.Threading;
using Windows.Devices.Radios;

namespace Harbor.App.Services;

/// <summary>
/// Reads and switches the Wi-Fi and Bluetooth radios through the WinRT Radio API (the same soft
/// switches Windows' Quick Settings uses). Works without elevation; reports unavailable when
/// access is denied or the device has no such radio.
/// </summary>
internal sealed class RadioService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly List<Radio> _radios = [];
    private Task<bool>? _initTask;
    private bool _disposed;

    public RadioService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    /// <summary>Raised on the UI thread whenever a radio's state changes.</summary>
    public event Action? Changed;

    public RadioState? WifiState { get; private set; }

    public RadioState? BluetoothState { get; private set; }

    public bool IsAvailable { get; private set; }

    public async Task<bool> EnsureReadyAsync()
    {
        if (_disposed)
        {
            return false;
        }

        if (_initTask is null)
        {
            _initTask = InitializeAsync();
        }

        try
        {
            return await _initTask;
        }
        catch (Exception ex)
        {
            Log.Warn("Radio access failed", ex);
            _initTask = null;
            return false;
        }
    }

    public async Task<bool> SetStateAsync(RadioKind kind, bool on)
    {
        if (!await EnsureReadyAsync())
        {
            return false;
        }

        var radio = Find(kind);
        if (radio is null)
        {
            return false;
        }

        try
        {
            var status = await radio.SetStateAsync(on ? RadioState.On : RadioState.Off);
            RefreshStates();
            return status == RadioAccessStatus.Allowed;
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not switch the {kind} radio", ex);
            RefreshStates();
            return false;
        }
    }

    /// <summary>Re-reads the cached states (cheap); raises <see cref="Changed"/> if anything moved.</summary>
    public void RefreshStates()
    {
        if (_disposed || _radios.Count == 0)
        {
            return;
        }

        var wifi = Find(RadioKind.WiFi)?.State;
        var bluetooth = Find(RadioKind.Bluetooth)?.State;
        if (wifi == WifiState && bluetooth == BluetoothState)
        {
            return;
        }

        WifiState = wifi;
        BluetoothState = bluetooth;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var radio in _radios)
        {
            try
            {
                radio.StateChanged -= OnStateChanged;
            }
            catch (Exception)
            {
            }
        }

        _radios.Clear();
    }

    private Radio? Find(RadioKind kind) => _radios.FirstOrDefault(r => r.Kind == kind);

    private async Task<bool> InitializeAsync()
    {
        var access = await Radio.RequestAccessAsync();
        if (access != RadioAccessStatus.Allowed)
        {
            return false;
        }

        var radios = await Radio.GetRadiosAsync();
        foreach (var radio in radios)
        {
            if (radio.Kind is not (RadioKind.WiFi or RadioKind.Bluetooth) || _radios.Any(r => r.Kind == radio.Kind))
            {
                continue;
            }

            radio.StateChanged += OnStateChanged;
            _radios.Add(radio);
        }

        IsAvailable = _radios.Count > 0;
        RefreshStates();
        return IsAvailable;
    }

    private void OnStateChanged(Radio sender, object args)
    {
        if (_disposed)
        {
            return;
        }

        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
            {
                RefreshStates();
            }
        });
    }
}
