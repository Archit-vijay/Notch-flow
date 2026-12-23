using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using NotchFlow.App.Controls;
using NotchFlow.App.ViewModels;
using NotchFlow.Core.Enums;
using NotchFlow.Core.Pets;
using NotchFlow.Native.Hooks;
using NotchFlow.Native.Hotkeys;

namespace NotchFlow.App.Views;

public partial class NotchWindow : Window
{
    private readonly NotchViewModel _viewModel;
    private readonly DispatcherTimer _hoverExitTimer;
    private readonly DispatcherTimer _hoverEnterTimer;
    private readonly DispatcherTimer _catTimer;
    private readonly PixelCatEngine _catEngine;
    private DateTime _lastCatTickUtc;
    private GlobalHotkeyHook? _hotkeyHook;
    private Storyboard? _equalizerStoryboard;
    private CameraPreviewWindow? _cameraPreview;
    private bool _isScrubbing;

    public NotchWindow(NotchViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        _catEngine = new PixelCatEngine(minX: 18, maxX: 174, walkSpeedPxPerSec: 26);
        _lastCatTickUtc = DateTime.UtcNow;
        RenderCatSprite();

        // Low-overhead cat animation tick — runs ONLY while notch is collapsed/resting
        _catTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(50)
        };
        _catTimer.Tick += (s, e) =>
        {
            var now = DateTime.UtcNow;
            var dt = (now - _lastCatTickUtc).TotalSeconds;
            _lastCatTickUtc = now;

            _catEngine.Step(dt);
            RenderCatSprite();
        };

        // Animate resting beat bars + subtle resting pill transitions cleanly
        _equalizerStoryboard = TryFindResource("EqualizerAnim") as Storyboard;
        _viewModel.Media.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(MediaViewModel.IsPlaying))
                UpdateEqualizerAnimation();
            else if (e.PropertyName == nameof(MediaViewModel.ShowMediaPill))
                Dispatcher.Invoke(() => ApplyRestingPillMode(_viewModel.Media.ShowMediaPill, animate: true));
        };

        // Enable temporary focus activation ONLY when clicking inside a TextBox
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(OnTextBoxPreviewMouseDown));
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnTextBoxLostFocus));

        _hoverExitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _hoverExitTimer.Tick += (s, e) =>
        {
            _hoverExitTimer.Stop();
            // Do not collapse while user is typing inside the notch
            if (!NotchContainer.IsMouseOver && _viewModel.IsExpanded && Keyboard.FocusedElement is not TextBox)
                AnimateCollapse();
        };

        _hoverEnterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _hoverEnterTimer.Tick += (s, e) =>
        {
            _hoverEnterTimer.Stop();
            if (NotchContainer.IsMouseOver && !_viewModel.IsExpanded)
                AnimateExpand();
        };

        Loaded  += NotchWindow_Loaded;
        Closing += NotchWindow_Closing;
        KeyDown += NotchWindow_KeyDown;
    }

    private void NotchWindow_Loaded(object sender, RoutedEventArgs e)
    {
        NonActivatingWindowHook.Apply(this);

        // Register global Ctrl + Alt + M hotkey for instant microphone mute from anywhere
        _hotkeyHook = new GlobalHotkeyHook(this);
        _hotkeyHook.Register(GlobalHotkeyHook.MOD_CONTROL | GlobalHotkeyHook.MOD_ALT, 0x4D, () =>
        {
            Dispatcher.Invoke(() => _viewModel.ToggleMicMute());
        });

        var screenWidth = SystemParameters.PrimaryScreenWidth;
        Left = Math.Round((screenWidth - Width) / 2.0);
        Top = 0;

        UpdateEqualizerAnimation();
        ApplyRestingPillMode(_viewModel.Media.ShowMediaPill, animate: false);
    }

    private void ApplyRestingPillMode(bool showMedia, bool animate)
    {
        var dur = TimeSpan.FromMilliseconds(animate ? (showMedia ? 320 : 400) : 0);
        var ease = new CubicEase { EasingMode = showMedia ? EasingMode.EaseOut : EasingMode.EaseInOut };

        if (showMedia)
        {
            _catTimer.Stop();

            if (animate)
            {
                PixelCatCanvas.BeginAnimation(OpacityProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
                CatLayerSlide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(4, dur) { EasingFunction = ease });
                CatLayerScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, dur) { EasingFunction = ease });
                CatLayerScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, dur) { EasingFunction = ease });

                MediaLayerSlide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(-4, 0, dur) { EasingFunction = ease });
                NowPlayingPillGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur) { EasingFunction = ease });

                if (!_viewModel.IsExpanded)
                {
                    _viewModel.Width = 248;
                    NotchContainer.BeginAnimation(WidthProperty, new DoubleAnimation(248, dur) { EasingFunction = ease });
                }
            }
            else
            {
                PixelCatCanvas.Opacity = 0;
                NowPlayingPillGrid.Opacity = 1;
                MediaLayerSlide.Y = 0;
                if (!_viewModel.IsExpanded) _viewModel.Width = 248;
            }
        }
        else
        {
            if (!_viewModel.IsExpanded)
            {
                _lastCatTickUtc = DateTime.UtcNow;
                _catTimer.Start();
            }

            if (animate)
            {
                NowPlayingPillGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
                MediaLayerSlide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(4, dur) { EasingFunction = ease });

                CatLayerSlide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(-4, 0, dur) { EasingFunction = ease });
                CatLayerScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
                CatLayerScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
                PixelCatCanvas.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur) { EasingFunction = ease });

                if (!_viewModel.IsExpanded)
                {
                    _viewModel.Width = 216;
                    NotchContainer.BeginAnimation(WidthProperty, new DoubleAnimation(216, dur) { EasingFunction = ease });
                }
            }
            else
            {
                NowPlayingPillGrid.Opacity = 0;
                PixelCatCanvas.Opacity = 1;
                CatLayerSlide.Y = 0;
                if (!_viewModel.IsExpanded) _viewModel.Width = 216;
            }
        }
    }

    private void NotchWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _catTimer.Stop();
        _hotkeyHook?.Dispose();
        try { _cameraPreview?.Close(); } catch { }
    }

    private void RenderCatSprite()
    {
        PixelCatImage.Source = PixelCatSprites.GetFrame(_catEngine.Activity, _catEngine.WalkFrame);
        Canvas.SetLeft(PixelCatImage, Math.Round(_catEngine.X));
        CatFlipTransform.ScaleX = _catEngine.Facing == CatDirection.Right ? 1 : -1;
    }

    private void UpdateEqualizerAnimation()
    {
        Dispatcher.Invoke(() =>
        {
            if (_equalizerStoryboard is null) return;
            if (_viewModel.Media.IsPlaying)
                _equalizerStoryboard.Begin(this, true);
            else
                _equalizerStoryboard.Stop(this);
        });
    }

    private void NotchContainer_MouseEnter(object sender, MouseEventArgs e)
    {
        _hoverExitTimer.Stop();
        if (!_viewModel.IsExpanded)
            _hoverEnterTimer.Start();
    }

    private void NotchContainer_MouseLeave(object sender, MouseEventArgs e)
    {
        _hoverEnterTimer.Stop();
        _hoverExitTimer.Stop();
        _hoverExitTimer.Start();

        SpotlightOverlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)));
    }

    private void NotchContainer_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_viewModel.IsExpanded || SpotlightOverlay.ActualWidth <= 0 || SpotlightOverlay.ActualHeight <= 0)
            return;

        var pt = e.GetPosition(SpotlightOverlay);
        var relX = Math.Clamp(pt.X / SpotlightOverlay.ActualWidth, 0, 1);
        var relY = Math.Clamp(pt.Y / SpotlightOverlay.ActualHeight, 0, 1);

        SpotlightBrush.Center = new Point(relX, relY);
        SpotlightBrush.GradientOrigin = new Point(relX, relY);
        if (SpotlightOverlay.Opacity < 0.9)
            SpotlightOverlay.Opacity = 1;
    }

    private void AnimateExpand()
    {
        _catTimer.Stop();
        _viewModel.Expand();

        var duration = TimeSpan.FromMilliseconds(240);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        NotchContainer.BeginAnimation(WidthProperty, new DoubleAnimation(540, duration) { EasingFunction = ease });
        NotchContainer.BeginAnimation(HeightProperty, new DoubleAnimation(244, duration) { EasingFunction = ease });
    }

    private void AnimateCollapse()
    {
        NonActivatingWindowHook.SetTextInputMode(this, false);
        Keyboard.ClearFocus();

        _viewModel.Collapse();
        double targetWidth = _viewModel.Media.ShowMediaPill ? 248 : 216;
        _viewModel.Width = targetWidth;

        if (!_viewModel.Media.ShowMediaPill)
        {
            _lastCatTickUtc = DateTime.UtcNow;
            _catTimer.Start();
        }

        var duration = TimeSpan.FromMilliseconds(220);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        NotchContainer.BeginAnimation(WidthProperty, new DoubleAnimation(targetWidth, duration) { EasingFunction = ease });
        NotchContainer.BeginAnimation(HeightProperty, new DoubleAnimation(34, duration) { EasingFunction = ease });
    }

    private void NotchContainer_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            if (!_viewModel.IsExpanded)
                AnimateExpand();
            _viewModel.SelectTab(WidgetTab.Converter);
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void NotchContainer_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0 && File.Exists(files[0]))
        {
            _viewModel.SelectTab(WidgetTab.Converter);
            _viewModel.StageConverterFile(files[0]);
        }
        e.Handled = true;
    }

    private void BrowseConverterFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choose a file to convert",
            Filter = "All Supported|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tiff;*.md;*.json;*.txt;*.mp3;*.wav;*.mp4;*.webm;*.mov|All Files|*.*"
        };

        if (dlg.ShowDialog() == true)
            _viewModel.StageConverterFile(dlg.FileName);
    }

    private void OnTextBoxPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBox textBox)
        {
            NonActivatingWindowHook.SetTextInputMode(this, true);
            textBox.Focus();
            Keyboard.Focus(textBox);
        }
    }

    private void OnTextBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        NonActivatingWindowHook.SetTextInputMode(this, false);
    }

    private void AiPromptBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _viewModel.AskAiCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void NotchWindow_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _viewModel.IsExpanded)
        {
            AnimateCollapse();
            e.Handled = true;
        }
    }

    private void MenuToggleExpand_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsExpanded)
            AnimateCollapse();
        else
            AnimateExpand();
    }

    private void MenuSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsDialog();

    private void OpenSettingsDialog()
    {
        Dispatcher.Invoke(() =>
        {
            var win = new SettingsWindow(_viewModel.AiService);
            win.ShowDialog();
        });
    }

    private void SpeakerSelectorButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        _viewModel.CallCheck.RefreshDevices();
        OpenAudioDeviceMenu(
            btn,
            _viewModel.CallCheck.OutputDevices,
            _viewModel.CallCheck.SelectedOutputName,
            item => _viewModel.CallCheck.SelectOutputDevice(item));
    }

    private void MicSelectorButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        _viewModel.CallCheck.RefreshDevices();
        OpenAudioDeviceMenu(
            btn,
            _viewModel.CallCheck.InputDevices,
            _viewModel.CallCheck.SelectedInputName,
            item => _viewModel.CallCheck.SelectInputDevice(item));
    }

    private static void OpenAudioDeviceMenu(
        Button anchor,
        IEnumerable<Core.Models.AudioDeviceItem> devices,
        string selectedName,
        Action<Core.Models.AudioDeviceItem> onSelected)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            Background = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#14141B")),
            Foreground = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F4F4F8")),
            BorderBrush = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#26FFFFFF"))
        };

        bool any = false;
        foreach (var dev in devices)
        {
            any = true;
            var captured = dev;
            var item = new MenuItem
            {
                Header = dev.Name,
                IsChecked = string.Equals(dev.Name, selectedName, StringComparison.OrdinalIgnoreCase),
                Foreground = menu.Foreground
            };
            item.Click += (_, _) => onSelected(captured);
            menu.Items.Add(item);
        }

        if (!any)
        {
            menu.Items.Add(new MenuItem { Header = "No active devices found", IsEnabled = false });
        }

        menu.IsOpen = true;
    }

    private void CheckCamera_Click(object sender, RoutedEventArgs e)
    {
        if (_cameraPreview is { IsLoaded: true })
        {
            _cameraPreview.Close();
            _cameraPreview = null;
            return;
        }

        _cameraPreview = new CameraPreviewWindow();
        _cameraPreview.Closed += (_, _) => _cameraPreview = null;
        _cameraPreview.Show();
    }

    private void Scrubber_MouseEnter(object sender, MouseEventArgs e)
    {
        ScrubberRail.BeginAnimation(HeightProperty, new DoubleAnimation(6.0, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void Scrubber_MouseLeave(object sender, MouseEventArgs e)
    {
        _isScrubbing = false;
        ScrubberRail.BeginAnimation(HeightProperty, new DoubleAnimation(3.5, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void Scrubber_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isScrubbing = true;
        ScrubberTrackGrid.CaptureMouse();
        SeekFromMouseEvent(e);
    }

    private void Scrubber_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isScrubbing && e.LeftButton == MouseButtonState.Pressed)
            SeekFromMouseEvent(e);
    }

    private void Scrubber_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isScrubbing)
        {
            _isScrubbing = false;
            ScrubberTrackGrid.ReleaseMouseCapture();
            SeekFromMouseEvent(e);
        }
    }

    private void SeekFromMouseEvent(MouseEventArgs e)
    {
        if (ScrubberTrackGrid.ActualWidth <= 0) return;
        var relX = Math.Clamp(e.GetPosition(ScrubberTrackGrid).X / ScrubberTrackGrid.ActualWidth, 0.0, 1.0);
        _ = _viewModel.Media.SeekToFractionAsync(relX);
    }

    private void MenuExit_Click(object sender, RoutedEventArgs e)
    {
        Application.Current.Shutdown();
    }
}
