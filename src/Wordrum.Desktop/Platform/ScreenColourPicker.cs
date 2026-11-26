using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Wordrum.App.Controls;

namespace Wordrum.Desktop.Platform;

/// <summary>
/// The eyedropper on Windows: takes a snapshot of every screen, shows it in a borderless window over them, and returns
/// the colour of the pixel the user clicks. A loupe beside the pointer shows the pixels under it, magnified, and the hex.
/// Escape or right-click cancels.
/// </summary>
public sealed class ScreenColourPicker : IScreenColourPicker
{
    private const int LoupePixels = 11;   // an odd number, so one pixel is in the middle
    private const int LoupeZoom = 10;

    public Task<Color?> PickAsync(TopLevel owner)
    {
        if (!OperatingSystem.IsWindows() || Capture() is not { } shot)
            return Task.FromResult<Color?>(null);

        var done = new TaskCompletionSource<Color?>();
        var bitmap = shot.ToBitmap();
        var loupeImage = new WriteableBitmap(new PixelSize(LoupePixels, LoupePixels), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        var loupe = new Image { Source = loupeImage, Width = LoupePixels * LoupeZoom, Height = LoupePixels * LoupeZoom, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapInterpolationMode(loupe, BitmapInterpolationMode.None);
        var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(4), BorderBrush = Brushes.White, BorderThickness = new Thickness(1) };
        var label = new TextBlock { Foreground = Brushes.White, FontSize = 13, FontFamily = new FontFamily("Consolas, monospace"), VerticalAlignment = VerticalAlignment.Center };
        double middle = (LoupePixels / 2) * LoupeZoom;
        var panel = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#E0141414")),
            BorderBrush = new SolidColorBrush(Color.Parse("#555555")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            IsHitTestVisible = false,
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new Panel
                    {
                        Children =
                        {
                            loupe,
                            new Rectangle
                            {
                                Width = LoupeZoom + 2, Height = LoupeZoom + 2, Stroke = Brushes.White, StrokeThickness = 1.5,
                                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                                Margin = new Thickness(middle - 1, middle - 1, 0, 0)
                            }
                        }
                    },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { swatch, label } },
                    new TextBlock { Text = "Click to pick · Esc to cancel", Foreground = Brushes.Gray, FontSize = 11 }
                }
            }
        };
        var canvas = new Canvas { Background = Brushes.Transparent };
        canvas.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Fill, Width = double.NaN });
        canvas.Children.Add(panel);

        var window = new Window
        {
            SystemDecorations = SystemDecorations.None,
            Topmost = true,
            ShowInTaskbar = false,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new PixelPoint(shot.Left, shot.Top),
            Cursor = new Cursor(StandardCursorType.Cross),
            Content = canvas,
            Background = Brushes.Black
        };
        void Fit()
        {
            // Window sizes are in device-independent units; the snapshot is in pixels.
            double scale = window.DesktopScaling;
            window.Width = shot.Width / scale;
            window.Height = shot.Height / scale;
            if (canvas.Children[0] is Image image)
            {
                image.Width = window.Width;
                image.Height = window.Height;
            }
        }
        window.Opened += (_, _) =>
        {
            Fit();
            window.Activate();
            window.Focus();
        };
        window.ScalingChanged += (_, _) => Fit();

        void Finish(Color? result)
        {
            if (done.TrySetResult(result))
                window.Close();
        }

        window.PointerMoved += (_, e) =>
        {
            if (Native.CursorPixel() is not { } p)
                return;
            int x = p.X - shot.Left, y = p.Y - shot.Top;
            Color colour = shot.At(x, y);
            swatch.Background = new SolidColorBrush(colour);
            label.Text = ColourField.ToHex(colour);
            shot.CopyAround(x, y, LoupePixels, loupeImage);
            loupe.InvalidateVisual();

            // The loupe sits beside the pointer, flipping to the other side near the screen's edges.
            Point at = e.GetPosition(canvas);
            Size size = panel.DesiredSize;
            double left = at.X + 24, top = at.Y + 24;
            if (left + size.Width > canvas.Bounds.Width)
                left = at.X - 24 - size.Width;
            if (top + size.Height > canvas.Bounds.Height)
                top = at.Y - 24 - size.Height;
            Canvas.SetLeft(panel, left);
            Canvas.SetTop(panel, top);
        };
        window.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(window).Properties.IsRightButtonPressed)
            {
                Finish(null);
                return;
            }
            Finish(Native.CursorPixel() is { } p ? shot.At(p.X - shot.Left, p.Y - shot.Top) : null);
        };
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Finish(null);
        };
        window.Closed += (_, _) => done.TrySetResult(null);
        window.Deactivated += (_, _) => Finish(null);

        Canvas.SetLeft(panel, -1000);
        window.Show();
        return done.Task;
    }

    private static Snapshot? Capture() => OperatingSystem.IsWindows() ? Native.CaptureVirtualScreen() : null;

    /// <summary>The whole virtual screen (every monitor), in pixels, top-down BGRA.</summary>
    private sealed class Snapshot(int left, int top, int width, int height, byte[] pixels)
    {
        public int Left => left;
        public int Top => top;
        public int Width => width;
        public int Height => height;

        public Color At(int x, int y)
        {
            x = Math.Clamp(x, 0, width - 1);
            y = Math.Clamp(y, 0, height - 1);
            int i = (y * width + x) * 4;
            return Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]);
        }

        public WriteableBitmap ToBitmap()
        {
            var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using ILockedFramebuffer buffer = bitmap.Lock();
            for (int row = 0; row < height; row++)
                Marshal.Copy(pixels, row * width * 4, buffer.Address + row * buffer.RowBytes, width * 4);
            return bitmap;
        }

        /// <summary>Copies the <paramref name="size"/>×<paramref name="size"/> pixels around (x, y) into the loupe.</summary>
        public void CopyAround(int x, int y, int size, WriteableBitmap target)
        {
            using ILockedFramebuffer buffer = target.Lock();
            var row = new byte[size * 4];
            for (int dy = 0; dy < size; dy++)
            {
                for (int dx = 0; dx < size; dx++)
                {
                    Color c = At(x + dx - size / 2, y + dy - size / 2);
                    row[dx * 4] = c.B;
                    row[dx * 4 + 1] = c.G;
                    row[dx * 4 + 2] = c.R;
                    row[dx * 4 + 3] = 255;
                }
                Marshal.Copy(row, 0, buffer.Address + dy * buffer.RowBytes, row.Length);
            }
        }
    }

    private static class Native
    {
        private const int SmXVirtualScreen = 76, SmYVirtualScreen = 77, SmCxVirtualScreen = 78, SmCyVirtualScreen = 79;
        private const int SrcCopy = 0x00CC0020, CaptureBlt = 0x40000000;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr source, int sx, int sy, int rop);
        [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);

        public static PixelPoint? CursorPixel() => GetCursorPos(out POINT p) ? new PixelPoint(p.X, p.Y) : null;

        public static Snapshot? CaptureVirtualScreen()
        {
            int left = GetSystemMetrics(SmXVirtualScreen), top = GetSystemMetrics(SmYVirtualScreen);
            int width = GetSystemMetrics(SmCxVirtualScreen), height = GetSystemMetrics(SmCyVirtualScreen);
            if (width <= 0 || height <= 0)
                return null;

            IntPtr screen = GetDC(IntPtr.Zero);
            IntPtr memory = CreateCompatibleDC(screen);
            IntPtr bitmap = CreateCompatibleBitmap(screen, width, height);
            IntPtr old = SelectObject(memory, bitmap);
            try
            {
                if (!BitBlt(memory, 0, 0, width, height, screen, left, top, SrcCopy | CaptureBlt))
                    return null;
                SelectObject(memory, old);
                var info = new BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // top-down
                    biPlanes = 1,
                    biBitCount = 32
                };
                var pixels = new byte[width * height * 4];
                if (GetDIBits(memory, bitmap, 0, (uint)height, pixels, ref info, 0) == 0)
                    return null;
                return new Snapshot(left, top, width, height, pixels);
            }
            finally
            {
                SelectObject(memory, old);
                DeleteObject(bitmap);
                DeleteDC(memory);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }
    }
}
