using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SweatKVK.Music;

/// <summary>Plays what it is given, block after block, on Windows' default device.</summary>
sealed class Speakers : IDisposable
{
    const int Blocks = 6, Frames = SongPlayer.Rate / 50; // 0.12 s in all

    [StructLayout(LayoutKind.Sequential)]
    struct Format { public short Tag, Channels; public int Rate, BytesPerSecond; public short Align, Bits, Extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct Header { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }

    [DllImport("winmm")] static extern int waveOutOpen(out IntPtr device, int id, ref Format format, IntPtr callback, IntPtr instance, int flags);
    [DllImport("winmm")] static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm")] static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm")] static extern int waveOutWrite(IntPtr device, IntPtr header, int size);
    [DllImport("winmm")] static extern int waveOutReset(IntPtr device);
    [DllImport("winmm")] static extern int waveOutClose(IntPtr device);

    const int Mapper = -1, CallsEvent = 0x50000, Done = 1;

    readonly Action<float[]> _fill;
    readonly IntPtr _device;
    readonly IntPtr[] _headers = new IntPtr[Blocks];
    readonly AutoResetEvent _free = new(true);
    readonly Thread _thread;
    volatile bool _over;

    /// <param name="fill">Fills a block with both channels in turn. Called on another thread.</param>
    /// <param name="failed">Called there too, when that goes wrong. It is silent from then on.</param>
    public Speakers(Action<float[]> fill, Action<Exception> failed)
    {
        _fill = fill;
        var format = new Format { Tag = 1, Channels = 2, Rate = SongPlayer.Rate, BytesPerSecond = SongPlayer.Rate * 4, Align = 4, Bits = 16 };
        if (waveOutOpen(out _device, Mapper, ref format, _free.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallsEvent) != 0) throw new IOException("Windows has no sound device to play on");
        int size = Marshal.SizeOf<Header>();
        for (int i = 0; i < Blocks; i++)
        {
            _headers[i] = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(new Header { Data = Marshal.AllocHGlobal(Frames * 4), Length = Frames * 4 }, _headers[i], false);
            waveOutPrepareHeader(_device, _headers[i], size);
        }
        _thread = new Thread(() => { try { Play(); } catch (Exception e) { failed(e); } }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Speakers" };
        _thread.Start();
    }

    void Play()
    {
        var sound = new float[Frames * 2];
        var samples = new short[Frames * 2];
        int size = Marshal.SizeOf<Header>();
        var given = new bool[Blocks];
        for (int i = 0; !_over; i = (i + 1) % Blocks)
        {
            while (given[i] && (Marshal.PtrToStructure<Header>(_headers[i]).Flags & Done) == 0)
            {
                _free.WaitOne(100);
                if (_over) return;
            }
            _fill(sound);
            for (int j = 0; j < sound.Length; j++) samples[j] = (short)(sound[j] * 32767);
            Marshal.Copy(samples, 0, Marshal.PtrToStructure<Header>(_headers[i]).Data, samples.Length);
            if (waveOutWrite(_device, _headers[i], size) is var error and not 0) throw new Win32Exception($"The sound device stopped working ({error})");
            given[i] = true;
        }
    }

    public void Dispose()
    {
        _over = true;
        _free.Set();
        _thread.Join(1000);
        waveOutReset(_device);
        foreach (var header in _headers)
        {
            waveOutUnprepareHeader(_device, header, Marshal.SizeOf<Header>());
            Marshal.FreeHGlobal(Marshal.PtrToStructure<Header>(header).Data);
            Marshal.FreeHGlobal(header);
        }
        waveOutClose(_device);
    }
}