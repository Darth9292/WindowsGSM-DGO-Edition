using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowsGSM.Functions.Workshop
{
    public static class WorkshopThumbnails
    {
        private const int MaxBytes = 2 * 1024 * 1024;
        private const int DecodeWidth = 192;
        private const int MaxParallel = 4;
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, List<Action<ImageSource>>> Waiters = new Dictionary<string, List<Action<ImageSource>>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Queue<string> Queue = new Queue<string>();
        private static int _running;

        static WorkshopThumbnails()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        public static void Request(string url, Action<ImageSource> apply)
        {
            if (apply == null || !IsWebUrl(url))
            {
                return;
            }

            lock (Gate)
            {
                ImageSource cached;
                if (Cache.TryGetValue(url, out cached))
                {
                    Deliver(apply, cached);
                    return;
                }

                List<Action<ImageSource>> waiting;
                if (Waiters.TryGetValue(url, out waiting))
                {
                    waiting.Add(apply);
                    return;
                }

                Waiters[url] = new List<Action<ImageSource>> { apply };
                Queue.Enqueue(url);
            }

            Pump();
        }

        private static void Pump()
        {
            string url = null;
            lock (Gate)
            {
                if (_running >= MaxParallel || Queue.Count == 0)
                {
                    return;
                }

                url = Queue.Dequeue();
                _running++;
            }

            Task.Run(() =>
            {
                byte[] bytes = null;
                try
                {
                    bytes = Download(url);
                }
                catch
                {
                }

                ImageSource image = null;
                if (bytes != null)
                {
                    try
                    {
                        System.Windows.Application app = System.Windows.Application.Current;
                        if (app != null)
                        {
                            byte[] copy = bytes;
                            app.Dispatcher.Invoke(new Action(() => image = Decode(copy)));
                        }
                    }
                    catch
                    {
                    }
                }

                List<Action<ImageSource>> waiting = null;
                lock (Gate)
                {
                    _running--;
                    Waiters.TryGetValue(url, out waiting);
                    Waiters.Remove(url);
                    if (image != null)
                    {
                        Cache[url] = image;
                    }
                }

                if (image != null && waiting != null)
                {
                    foreach (Action<ImageSource> apply in waiting)
                    {
                        Deliver(apply, image);
                    }
                }

                Pump();
            });
        }

        private static byte[] Download(string url)
        {
            using (var client = new WebClient())
            {
                client.Headers[HttpRequestHeader.UserAgent] = "WindowsGSM-DGO-ModManager/1.0";
                byte[] bytes = client.DownloadData(url);
                if (bytes == null || bytes.Length == 0 || bytes.Length > MaxBytes)
                {
                    return null;
                }

                return bytes;
            }
        }

        private static ImageSource Decode(byte[] bytes)
        {
            using (var stream = new MemoryStream(bytes))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.DecodePixelWidth = DecodeWidth;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        private static void Deliver(Action<ImageSource> apply, ImageSource image)
        {
            System.Windows.Application app = System.Windows.Application.Current;
            if (app == null)
            {
                return;
            }

            if (app.Dispatcher.CheckAccess())
            {
                apply(image);
                return;
            }

            app.Dispatcher.BeginInvoke(new Action(() => apply(image)));
        }

        private static bool IsWebUrl(string url)
        {
            Uri uri;
            return Uri.TryCreate(url, UriKind.Absolute, out uri) && (uri.Scheme == "https" || uri.Scheme == "http");
        }
    }
}
