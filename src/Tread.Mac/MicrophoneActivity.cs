using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Tread.Mac;

/// <summary>
/// Whether any process on this Mac is taking sound in from a microphone right now (a call, a recording, dictation),
/// asked of CoreAudio. It only reads the audio system's own bookkeeping: it never opens an input, needs no microphone
/// permission and does not light the microphone indicator.
/// <para>
/// First choice (macOS 14.2 and later): CoreAudio's list of audio processes, each with
/// <c>kAudioProcessPropertyIsRunningInput</c>, which counts input only: music playing through a headset that also
/// has a microphone is not a call. Otherwise: the default input device's
/// <c>kAudioDevicePropertyDeviceIsRunningSomewhere</c>, which on a device with both directions also counts output.
/// </para>
/// Any thread. Never throws: null when it cannot tell (no input device, CoreAudio refused).
/// </summary>
[SupportedOSPlatform("macos")]
public static unsafe partial class MicrophoneActivity
{
    private const string CoreAudio = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";
    private const uint SystemObject = 1;                       // kAudioObjectSystemObject
    private const uint ScopeGlobal = 0x676C6F62;               // 'glob'
    private const uint ElementMain = 0;                        // kAudioObjectPropertyElementMain
    private const uint DefaultInputDevice = 0x64496E20;        // 'dIn '  kAudioHardwarePropertyDefaultInputDevice
    private const uint IsRunningSomewhere = 0x676F6E65;        // 'gone'  kAudioDevicePropertyDeviceIsRunningSomewhere
    private const uint ProcessObjectList = 0x70727323;         // 'prs#'  kAudioHardwarePropertyProcessObjectList
    private const uint ProcessIsRunningInput = 0x70697269;     // 'piri'  kAudioProcessPropertyIsRunningInput

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyAddress(uint selector)
    {
        public uint Selector = selector;
        public uint Scope = ScopeGlobal;
        public uint Element = ElementMain;
    }

    [LibraryImport(CoreAudio)]
    private static partial int AudioObjectGetPropertyDataSize(uint objectId, PropertyAddress* address, uint qualifierSize, nint qualifier, uint* dataSize);

    [LibraryImport(CoreAudio)]
    private static partial int AudioObjectGetPropertyData(uint objectId, PropertyAddress* address, uint qualifierSize, nint qualifier, uint* dataSize, void* data);

    /// <summary>True while some process takes input, false when none does, null when it cannot be told.</summary>
    public static bool? IsInputInUse() => IsInputInUse(out _);

    /// <summary>As <see cref="IsInputInUse()"/>; <paramref name="how"/> names the way it was told, or why not.</summary>
    public static bool? IsInputInUse(out string how)
    {
        try
        {
            if (AnyProcessRunningInput() is { } any)
            {
                how = "audio processes";
                return any;
            }
            if (DefaultInputRunning(out how) is { } running)
            {
                how = "default input device";
                return running;
            }
            return null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            how = "CoreAudio is not available: " + e.Message;
            return null;
        }
    }

    // Null when the process list is not offered (before macOS 14.2) or cannot be read.
    private static bool? AnyProcessRunningInput()
    {
        var list = new PropertyAddress(ProcessObjectList);
        uint size = 0;
        if (AudioObjectGetPropertyDataSize(SystemObject, &list, 0, 0, &size) != 0) return null;
        if (size == 0) return false;
        var ids = new uint[size / sizeof(uint)];
        fixed (uint* p = ids)
            if (AudioObjectGetPropertyData(SystemObject, &list, 0, 0, &size, p) != 0) return null;
        var count = (int)(size / sizeof(uint));
        var read = 0;
        var input = new PropertyAddress(ProcessIsRunningInput);
        for (var i = 0; i < count && i < ids.Length; i++)
        {
            uint running = 0, length = sizeof(uint);
            if (AudioObjectGetPropertyData(ids[i], &input, 0, 0, &length, &running) != 0) continue;
            read++;
            if (running != 0) return true;
        }
        // Processes listed and none could be asked: not an answer.
        return count == 0 || read > 0 ? false : null;
    }

    private static bool? DefaultInputRunning(out string how)
    {
        var address = new PropertyAddress(DefaultInputDevice);
        uint device = 0, length = sizeof(uint);
        var status = AudioObjectGetPropertyData(SystemObject, &address, 0, 0, &length, &device);
        if (status != 0 || device == 0)
        {
            how = status != 0 ? $"CoreAudio answered {status} for the default input device" : "there is no input device";
            return null;
        }
        address = new PropertyAddress(IsRunningSomewhere);
        uint running = 0;
        length = sizeof(uint);
        status = AudioObjectGetPropertyData(device, &address, 0, 0, &length, &running);
        how = status != 0 ? $"CoreAudio answered {status} for the input device's state" : "default input device";
        return status != 0 ? null : running != 0;
    }
}
