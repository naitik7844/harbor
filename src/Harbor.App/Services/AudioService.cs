using System.Runtime.InteropServices;
using Harbor.App.Interop;
using Harbor.Core;

namespace Harbor.App.Services;

/// <summary>Reads and changes the default playback device's master volume and mute state.</summary>
internal sealed class AudioService : IDisposable
{
    private const int ClsctxAll = 0x17;

    private IMMDeviceEnumerator? _enumerator;
    private IAudioEndpointVolume? _volume;
    private string _deviceId = "";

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
            _enumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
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
                Marshal.FinalReleaseComObject(_volume);
            }
            catch (Exception)
            {
            }

            _volume = null;
        }

        _deviceId = "";
    }
}
