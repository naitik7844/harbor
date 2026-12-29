using System.Runtime.InteropServices;
using Harbor.App.Interop;
using Harbor.Core;

namespace Harbor.App.Services;

/// <summary>Reads and changes the default playback device's master volume and mute state.</summary>
internal sealed class AudioService : IDisposable
{
    private const int ClsctxAll = 0x17;

    private readonly AudioCallbacks _callbacks;
    private IMMDeviceEnumerator? _enumerator;
    private IAudioEndpointVolume? _volume;
    private bool _deviceCallbackRegistered;
    private bool _volumeCallbackRegistered;
    private string _deviceId = "";

    public AudioService()
    {
        _callbacks = new AudioCallbacks(() => Changed?.Invoke());
    }

    /// <summary>
    /// Raised (on a Core Audio thread) when the endpoint volume/mute or the default output device
    /// changes. Callers that touch UI must marshal to their own thread.
    /// </summary>
    public event Action? Changed;

    public bool TryRead(out int percent, out bool muted)
    {
        percent = 0;
        muted = false;
        var volume = EnsureVolume();
        if (volume is null)
        {
            return false;
        }

        try
        {
            if (volume.GetMasterVolumeLevelScalar(out var level) != 0 || volume.GetMute(out muted) != 0)
            {
                return false;
            }

            percent = SystemStatus.ClampPercent((int)Math.Round(level * 100f));
            return true;
        }
        catch (Exception)
        {
            ResetVolume();
            return false;
        }
    }

    public bool ToggleMute()
    {
        var volume = EnsureVolume();
        if (volume is null)
        {
            return false;
        }

        try
        {
            if (volume.GetMute(out var muted) != 0)
            {
                return false;
            }

            var context = Guid.Empty;
            return volume.SetMute(!muted, ref context) == 0;
        }
        catch (Exception)
        {
            ResetVolume();
            return false;
        }
    }

    public bool SetVolume(int percent)
    {
        var volume = EnsureVolume();
        if (volume is null)
        {
            return false;
        }

        try
        {
            var level = SystemStatus.ClampPercent(percent) / 100f;
            var context = Guid.Empty;
            if (volume.SetMasterVolumeLevelScalar(level, ref context) != 0)
            {
                return false;
            }

            // Turning the volume up from the slider is an explicit request to hear sound again.
            if (percent > 0 && volume.GetMute(out var muted) == 0 && muted)
            {
                volume.SetMute(false, ref context);
            }

            return true;
        }
        catch (Exception)
        {
            ResetVolume();
            return false;
        }
    }

    public bool SetMuted(bool muted)
    {
        var volume = EnsureVolume();
        if (volume is null)
        {
            return false;
        }

        try
        {
            var context = Guid.Empty;
            return volume.SetMute(muted, ref context) == 0;
        }
        catch (Exception)
        {
            ResetVolume();
            return false;
        }
    }

    public bool Step(bool up)
    {
        var volume = EnsureVolume();
        if (volume is null)
        {
            return false;
        }

        try
        {
            var context = Guid.Empty;
            return (up ? volume.VolumeStepUp(ref context) : volume.VolumeStepDown(ref context)) == 0;
        }
        catch (Exception)
        {
            ResetVolume();
            return false;
        }
    }

    public void Dispose()
    {
        ResetVolume();
        if (_enumerator is not null)
        {
            try
            {
                if (_deviceCallbackRegistered)
                {
                    _enumerator.UnregisterEndpointNotificationCallback(_callbacks);
                    _deviceCallbackRegistered = false;
                }

                Marshal.FinalReleaseComObject(_enumerator);
            }
            catch (Exception)
            {
            }

            _enumerator = null;
        }
    }

    private IAudioEndpointVolume? EnsureVolume()
    {
        try
        {
            if (_enumerator is null)
            {
                _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                try
                {
                    _deviceCallbackRegistered = _enumerator.RegisterEndpointNotificationCallback(_callbacks) == 0;
                }
                catch (Exception)
                {
                    _deviceCallbackRegistered = false;
                }
            }

            if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out var device) != 0 || device is null)
            {
                ResetVolume();
                return null;
            }

            try
            {
                var id = device.GetId(out var deviceId) == 0 ? deviceId : "";
                if (_volume is not null && id.Length > 0 && id == _deviceId)
                {
                    return _volume;
                }

                // The default output device changed (or this is the first read): re-activate on it.
                ResetVolume();
                var iid = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref iid, ClsctxAll, nint.Zero, out var iface) != 0
                    || iface is not IAudioEndpointVolume volume)
                {
                    return null;
                }

                _volume = volume;
                _deviceId = id;
                try
                {
                    _volumeCallbackRegistered = volume.RegisterControlChangeNotify(_callbacks) == 0;
                }
                catch (Exception)
                {
                    _volumeCallbackRegistered = false;
                }

                return volume;
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        catch (Exception)
        {
            ResetVolume();
            return null;
        }
    }

    private void ResetVolume()
    {
        if (_volume is not null)
        {
            try
            {
                if (_volumeCallbackRegistered)
                {
                    _volume.UnregisterControlChangeNotify(_callbacks);
                }
            }
            catch (Exception)
            {
            }

            _volumeCallbackRegistered = false;
            try
            {
                Marshal.FinalReleaseComObject(_volume);
            }
            catch (Exception)
            {
            }

            _volume = null;
        }

        _deviceId = "";
    }

    /// <summary>
    /// COM-visible sink for Core Audio notifications. The interface signatures use blittable
    /// pointer arguments so no marshaling is needed on the audio threads; every notification just
    /// asks the owner to re-read the default device (cheap, and reconciles any state we missed).
    /// </summary>
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class AudioCallbacks : IAudioEndpointVolumeCallback, IMMNotificationClient
    {
        private readonly Action _onChanged;

        public AudioCallbacks(Action onChanged) => _onChanged = onChanged;

        int IAudioEndpointVolumeCallback.OnNotify(nint notifyData)
        {
            Raise();
            return 0;
        }

        int IMMNotificationClient.OnDeviceStateChanged(nint deviceId, int newState)
        {
            Raise();
            return 0;
        }

        int IMMNotificationClient.OnDeviceAdded(nint deviceId)
        {
            Raise();
            return 0;
        }

        int IMMNotificationClient.OnDeviceRemoved(nint deviceId)
        {
            Raise();
            return 0;
        }

        int IMMNotificationClient.OnDefaultDeviceChanged(EDataFlow flow, ERole role, nint defaultDeviceId)
        {
            // Only the console/multimedia render roles matter for the playback volume readout.
            if (flow == EDataFlow.eRender && role is ERole.eConsole or ERole.eMultimedia)
            {
                Raise();
            }

            return 0;
        }

        int IMMNotificationClient.OnPropertyValueChanged(nint deviceId, nint key)
        {
            Raise();
            return 0;
        }

        private void Raise()
        {
            try
            {
                _onChanged();
            }
            catch (Exception)
            {
            }
        }
    }
}
