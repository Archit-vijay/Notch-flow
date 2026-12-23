using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using WinBuffer = Windows.Storage.Streams.Buffer;

namespace NotchFlow.App.Views;

public partial class CameraPreviewWindow : Window
{
    private MediaCapture? _mediaCapture;
    private MediaFrameReader? _frameReader;
    private WriteableBitmap? _bitmap;
    private int _renderingFrame;
    private bool _closing;

    public CameraPreviewWindow()
    {
        InitializeComponent();
        Loaded += CameraPreviewWindow_Loaded;
        Closing += CameraPreviewWindow_Closing;
    }

    private async void CameraPreviewWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Left = Math.Round((SystemParameters.PrimaryScreenWidth - Width) / 2.0);
        Top = 250;

        await StartCameraAsync();
    }

    private async Task StartCameraAsync()
    {
        try
        {
            var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            if (devices.Count == 0)
            {
                ShowFallback("No camera detected on this PC.");
                return;
            }

            CameraNameText.Text = devices[0].Name;

            var settings = new MediaCaptureInitializationSettings
            {
                VideoDeviceId = devices[0].Id,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                SharingMode = MediaCaptureSharingMode.SharedReadOnly
            };

            _mediaCapture = new MediaCapture();
            await _mediaCapture.InitializeAsync(settings);

            var source = _mediaCapture.FrameSources.Values
                .FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color);

            if (source is null)
            {
                ShowFallback("Could not open camera color stream.");
                return;
            }

            _frameReader = await _mediaCapture.CreateFrameReaderAsync(source);
            _frameReader.FrameArrived += FrameReader_FrameArrived;

            var status = await _frameReader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success)
            {
                ShowFallback("Camera is busy or access is blocked.");
                return;
            }

            if (!_closing)
            {
                StatusPanel.Visibility = Visibility.Collapsed;
                LiveDot.Opacity = 1.0;
            }
        }
        catch (UnauthorizedAccessException)
        {
            ShowFallback("Camera access is blocked in Windows Privacy settings.");
        }
        catch
        {
            ShowFallback("Camera is in use by another app or unavailable.");
        }
    }

    private void FrameReader_FrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        if (_closing) return;
        if (Interlocked.CompareExchange(ref _renderingFrame, 1, 0) != 0)
            return;

        try
        {
            using var frame = sender.TryAcquireLatestFrame();
            var rawBitmap = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (rawBitmap is null)
            {
                Interlocked.Exchange(ref _renderingFrame, 0);
                return;
            }

            SoftwareBitmap? converted = null;
            var src = rawBitmap;
            if (rawBitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8 ||
                rawBitmap.BitmapAlphaMode != BitmapAlphaMode.Premultiplied)
            {
                converted = SoftwareBitmap.Convert(rawBitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                src = converted;
            }

            int width = src.PixelWidth;
            int height = src.PixelHeight;
            var buffer = new WinBuffer((uint)(width * height * 4));
            src.CopyToBuffer(buffer);
            var pixels = buffer.ToArray();

            converted?.Dispose();

            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (_closing) return;

                    if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
                    {
                        _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
                        PreviewImage.Source = _bitmap;
                    }

                    _bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _renderingFrame, 0);
                }
            });
        }
        catch
        {
            Interlocked.Exchange(ref _renderingFrame, 0);
        }
    }

    private void ShowFallback(string message)
    {
        if (_closing) return;
        Dispatcher.Invoke(() =>
        {
            StatusPanel.Visibility = Visibility.Visible;
            StatusText.Text = message;
            OpenSystemCameraBtn.Visibility = Visibility.Visible;
            LiveDot.Opacity = 0.25;
        });
    }

    private void OpenSystemCamera_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("microsoft.windows.camera:") { UseShellExecute = true });
            Close();
        }
        catch { }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Close();
    }

    private async void CameraPreviewWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        var reader = _frameReader;
        var capture = _mediaCapture;
        _frameReader = null;
        _mediaCapture = null;

        if (reader is not null)
        {
            try
            {
                reader.FrameArrived -= FrameReader_FrameArrived;
                await reader.StopAsync();
                reader.Dispose();
            }
            catch { }
        }

        if (capture is not null)
        {
            try { capture.Dispose(); } catch { }
        }
    }
}
