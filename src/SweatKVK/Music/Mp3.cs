using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;

namespace SweatKVK.Music;

/// <summary>Unpacks an mp3 with what Windows has for it, in memory.</summary>
static class Mp3
{
    /// <summary>Blocks, so not for the thread of the window.</summary>
    /// <param name="most">Samples that are too many, of both channels together.</param>
    /// <exception cref="InvalidDataException">Says what is wrong.</exception>
    public static float[] Read(byte[] mp3, string called, long most)
    {
        try
        {
            using var from = new InMemoryRandomAccessStream();
            from.WriteAsync(mp3.AsBuffer()).AsTask().GetAwaiter().GetResult();
            from.Seek(0);
            using var to = new InMemoryRandomAccessStream();
            var wav = MediaEncodingProfile.CreateWav(AudioEncodingQuality.High);
            wav.Audio = AudioEncodingProperties.CreatePcm((uint)SongPlayer.Rate, 2, 16);
            var job = new MediaTranscoder { AlwaysReencode = true }.PrepareStreamTranscodeAsync(from, to, wav).AsTask().GetAwaiter().GetResult();
            if (!job.CanTranscode) throw new InvalidDataException($"Windows can't read {called}");
            using var stop = new CancellationTokenSource();
            job.TranscodeAsync().AsTask(stop.Token, new Limit(() => { if ((long)to.Size > most * 2 + 1000) stop.Cancel(); })).GetAwaiter().GetResult();
            to.Seek(0);
            return SongPlayer.ReadWav(to.AsStreamForRead(), called, most);
        }
        catch (OperationCanceledException e) { throw new InvalidDataException($"{called} is too long", e); }
        // Whatever a broken file makes Windows say.
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException or NotSupportedException) { throw new InvalidDataException($"Windows can't read {called}", e); }
    }

    /// <summary>Unlike Progress, it checks right away.</summary>
    sealed class Limit(Action check) : IProgress<double>
    {
        public void Report(double value) => check();
    }
}
