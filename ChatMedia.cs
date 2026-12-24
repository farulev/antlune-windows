using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace TerhonNative
{
    // Use WinRT directly. Both the recording and photo remain in memory.
    internal sealed class ChatMedia : IDisposable
    {
        private MediaCapture capture;
        private InMemoryRandomAccessStream buffer;
        private bool disposed;

        // The system WinMetadata files are separate assemblies on this Windows
        // installation. Await IAsyncInfo without requiring SDK Windows.winmd.
        private static async Task Wait(IAsyncInfo op)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(35);
            while (op.Status == AsyncStatus.Started)
            {
                if (DateTime.UtcNow > deadline)
                {
                    op.Cancel();
                    throw new TimeoutException();
                }
                await Task.Delay(20);
            }
            if (op.Status != AsyncStatus.Completed) throw op.ErrorCode ?? new IOException();
        }

        private static async Task Finish(IAsyncAction operation)
        {
            try { await Wait(operation); operation.GetResults(); }
            finally { if (operation.Status != AsyncStatus.Started) operation.Close(); }
        }

        private async Task Open(StreamingCaptureMode mode)
        {
            capture = new MediaCapture();
            await Finish(capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                StreamingCaptureMode = mode
            }));
            if (disposed) throw new ObjectDisposedException("ChatMedia");
            buffer = new InMemoryRandomAccessStream();
        }

        private async Task<byte[]> Read()
        {
            if (buffer.Size == 0 || buffer.Size > 20 * 1024 * 1024) throw new InvalidDataException();
            byte[] data = new byte[buffer.Size];
            using (var reader = new DataReader(buffer.GetInputStreamAt(0)))
            {
                var load = reader.LoadAsync((uint)data.Length);
                await Wait(load);
                if (load.GetResults() != (uint)data.Length) throw new EndOfStreamException();
                reader.ReadBytes(data);
            }
            return data;
        }

        internal static async Task<byte[]> Photo()
        {
            using (var media = new ChatMedia())
            {
                await media.Open(StreamingCaptureMode.Video);
                await Finish(media.capture.CapturePhotoToStreamAsync(ImageEncodingProperties.CreateJpeg(), media.buffer));
                return await media.Read();
            }
        }

        internal async Task Start()
        {
            await Open(StreamingCaptureMode.Audio);
            var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.Low);
            profile.Audio = AudioEncodingProperties.CreatePcm(16000, 1, 16);
            await Finish(capture.StartRecordToStreamAsync(profile, buffer));
            if (disposed) throw new ObjectDisposedException("ChatMedia");
        }

        internal async Task<byte[]> Stop()
        {
            await Finish(capture.StopRecordAsync());
            return await Read();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (capture != null) capture.Dispose();
            if (buffer != null) buffer.Dispose();
        }
    }
}
