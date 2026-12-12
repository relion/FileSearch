using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace FileSearch
{
    /// <summary>
    /// Loads Windows shell thumbnails (the same ones Explorer shows: pictures, videos, PDF, Office…)
    /// on a background STA thread. The most recently requested item is loaded first,
    /// so items that just scrolled into view appear quickly.
    /// </summary>
    public sealed class ThumbnailLoader
    {
        readonly int size;
        readonly object gate = new object();
        readonly List<(string Path, int Gen)> pending = new List<(string, int)>();
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        int generation;

        /// <summary>Raised on the worker thread: (path, generation, bitmap or null on failure).</summary>
        public event Action<string, int, Bitmap> Loaded;

        public ThumbnailLoader(int size)
        {
            this.size = size;
            var t = new Thread(Worker) { IsBackground = true, Name = "Thumbnails" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public int Generation { get { lock (gate) return generation; } }

        /// <summary>Drops all pending work (call on a new search).</summary>
        public void Reset()
        {
            lock (gate) { pending.Clear(); generation++; }
        }

        public void Request(string path)
        {
            lock (gate) pending.Add((path, generation));
            signal.Set();
        }

        void Worker()
        {
            while (true)
            {
                (string Path, int Gen) job;
                lock (gate)
                {
                    if (pending.Count == 0) job = (null, 0);
                    else { job = pending[pending.Count - 1]; pending.RemoveAt(pending.Count - 1); }
                }
                if (job.Path == null) { signal.WaitOne(); continue; }
                if (job.Gen != Generation) continue;

                Bitmap bmp = null;
                try { bmp = Load(job.Path); } catch { }
                Loaded?.Invoke(job.Path, job.Gen, bmp);
            }
        }

        Bitmap Load(string path)
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
            try
            {
                if (factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF_RESIZETOFIT, out IntPtr hbm) != 0 || hbm == IntPtr.Zero)
                    return null;
                try { return Fit(ToBitmap(hbm)); }
                finally { DeleteObject(hbm); }
            }
            finally { Marshal.ReleaseComObject(factory); }
        }

        /// <summary>HBITMAP → Bitmap keeping the alpha channel (Image.FromHbitmap drops it).</summary>
        static Bitmap ToBitmap(IntPtr hbm)
        {
            using var src = Image.FromHbitmap(hbm);
            if (Image.GetPixelFormatSize(src.PixelFormat) < 32) return new Bitmap(src);

            var rect = new Rectangle(0, 0, src.Width, src.Height);
            var data = src.LockBits(rect, ImageLockMode.ReadOnly, src.PixelFormat);
            try
            {
                // Photos often come back with alpha = 0 everywhere: treat those as opaque.
                bool hasAlpha = false;
                for (int y = 0; y < data.Height && !hasAlpha; y++)
                    for (int x = 0; x < data.Width; x++)
                        if (Marshal.ReadByte(data.Scan0, y * data.Stride + x * 4 + 3) != 0) { hasAlpha = true; break; }
                if (!hasAlpha) return new Bitmap(src);

                using var argb = new Bitmap(data.Width, data.Height, data.Stride, PixelFormat.Format32bppArgb, data.Scan0);
                return new Bitmap(argb);
            }
            finally { src.UnlockBits(data); }
        }

        /// <summary>Centers the image on a square transparent canvas so the ImageList does not stretch it.</summary>
        Bitmap Fit(Bitmap img)
        {
            using (img)
            {
                var canvas = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                using var g = Graphics.FromImage(canvas);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                float scale = Math.Min(1f, Math.Min((float)size / img.Width, (float)size / img.Height));
                int w = (int)(img.Width * scale), h = (int)(img.Height * scale);
                g.DrawImage(img, (size - w) / 2, (size - h) / 2, w, h);
                return canvas;
            }
        }

        const int SIIGBF_RESIZETOFIT = 0x0;

        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int cx, cy; }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItemImageFactory ppv);

        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr hObject);
    }
}
