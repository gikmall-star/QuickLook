// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLook program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <http://www.gnu.org/licenses/>.

using Microsoft.Win32;
using QuickLook.Common.Annotations;
using QuickLook.Common.ExtensionMethods;
using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.ImageViewer.Helpers;
using QuickLook.Plugin.ImageViewer.NativeMethods;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuickLook.Plugin.ImageViewer;

public partial class ImagePanel : UserControl, INotifyPropertyChanged, IDisposable
{
    private Visibility _backgroundVisibility = Visibility.Visible;
    private ContextObject _contextObject;
    private Point? _dragInitPos;
    private Point _panStart;
    private bool _panMoved;
    private bool _zoomTool;
    private Uri _imageSource;
    private bool _isZoomFactorFirstSet = true;
    private DateTime _lastZoomTime = DateTime.MinValue;
    // Manual zoom ceiling. QuickLook shipped 3d (300%), which stops pixel peeping dead; the
    // settings key lets it be changed without a rebuild.
    private double _maxZoomFactor = 32d;
    private MetaProvider _meta;
    private double _minZoomFactor = 0.1d;
    private BitmapScalingMode _renderMode = BitmapScalingMode.Linear;
    private bool _showZoomLevelInfo = true;
    private BitmapSource _source;
    private double _zoomFactor = 1d;

    private static bool _handToolEnabled;
    private static bool _zoomToolEnabled;
    // Remembered across sessions, so "open pictures with the strip already there" survives a
    // restart. The settings panel writes the same key.
    private static bool _thumbnailsEnabled =
        SettingHelper.Get("ShowFilmstrip", false, "QuickLook.Plugin.ImageViewer");
    private static DateTime _lastThumbToggleUtc = DateTime.MinValue;

    private readonly ObservableCollection<ThumbnailItem> _thumbnailItems = new ObservableCollection<ThumbnailItem>();
    private bool _handTool;
    private bool _thumbnails;
    private bool _suppressThumbnailSelection;
    private CancellationTokenSource _thumbnailCts;
    private bool _wasFullscreen;
    private bool _zoomToFit = true;

    private bool _refitPending;
    private double _zoomToFitFactor;
    private bool _zoomWithControlKey;
    // Real pixel size of the file being shown. The animated image first paints a small
    // placeholder thumbnail, and fitting *that* magnifies it by a huge factor, which made
    // the picture look like it "zoomed in and vanished" right after a page turn.
    private Size _targetSize = Size.Empty;
    // Set while a page turn is still decoding: the first frame that arrives must be fitted.
    // Bumped on every page turn; a decode that finishes for an older token is dropped.
    private int _navigationToken;

    private const long PrefetchPixelLimit = 24_000_000;
    private const int PrefetchCacheLimit = 3;
    private const long PrefetchByteBudget = 320L * 1024 * 1024;

    private sealed class PrefetchEntry
    {
        public DateTime Stamp;
        public long Length;
        public BitmapSource Frame;
        public long Bytes;
    }

    private static readonly object PrefetchLock = new();
    private static readonly Dictionary<string, PrefetchEntry> PrefetchCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> PrefetchOrder = new();

    private CancellationTokenSource _prefetchCts;
    private string _siblingFolder;
    private List<string> _siblingPaths;
    private bool _fitOnNextLoad;
    private bool _suppressZoomOsd;
    private DispatcherTimer _zoomOsdReleaseTimer;

    private Visibility _copyIconVisibility = Visibility.Visible;
    private Visibility _saveAsVisibility = Visibility.Collapsed;
    private Visibility _reverseColorVisibility = Visibility.Collapsed;
    private Visibility _metaIconVisibility = Visibility.Visible;

    public ImagePanel()
    {
        InitializeComponent();

        // 3200% by default; "MaxZoomFactor" in QuickLook.Plugin.ImageViewer.config can raise or
        // lower it, 1 = 100%.
        MaxZoomFactor = Math.Max(1d, SettingHelper.Get("MaxZoomFactor", 32d, "QuickLook.Plugin.ImageViewer"));

        Resources.MergedDictionaries.Clear();

        buttonCopy.Click += OnCopyOnClick;

        buttonSaveAs.Click += OnSaveAsOnClick;

        buttonReverseColor.Click += OnReverseColorOnClick;

        buttonMeta.Click += (sender, e) =>
            textMeta.Visibility = textMeta.Visibility == Visibility.Collapsed
                ? Visibility.Visible
                : Visibility.Collapsed;

        buttonBackgroundColour.Click += OnBackgroundColourOnClick;

        thumbList.ItemsSource = _thumbnailItems;

        overlayButtonsHost.MouseEnter += (_, _) => UpdateOverlayButtons();
        overlayButtonsHost.MouseLeave += (_, _) => UpdateOverlayButtons();
        Loaded += ImagePanel_Loaded;
        SizeChanged += ImagePanel_SizeChanged;
        viewPanelImage.DoZoomToFit += (sender, e) => DoZoomToFit();
        viewPanelImage.ImageLoaded += (sender, e) =>
        {
            // The very first frame after a page turn gets fitted once; later frames of an
            // animation must not reset the zoom the user picked.
            if (_fitOnNextLoad)
            {
                _fitOnNextLoad = false;
                DoZoomToFit();
            }

            ContextObject.IsBusy = false;

            // The next page turn should not wait for a decode
            SchedulePrefetch(FilePath);
        };
        viewPanelImage.AnimationFailed += (sender, e) =>
        {
            ContextObject.ViewerContent = new TextBlock
            {
                Text = e?.ToString() ?? "Failed to load image.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(24),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            ContextObject.IsBusy = false;
        };

        viewPanel.PreviewMouseWheel += ViewPanel_PreviewMouseWheel;
        viewPanel.MouseLeftButtonDown += ViewPanel_MouseLeftButtonDown;
        viewPanel.MouseMove += ViewPanel_MouseMove;
        viewPanel.MouseDoubleClick += ViewPanel_MouseDoubleClick;
        viewPanel.MouseLeftButtonUp += ViewPanel_MouseLeftButtonUp;
        viewPanel.PreviewMouseDown += ViewPanel_PreviewMouseDown;

        viewPanel.SizeChanged += ViewPanel_SizeChanged;
        viewPanel.ManipulationInertiaStarting += ViewPanel_ManipulationInertiaStarting;
        viewPanel.ManipulationStarting += ViewPanel_ManipulationStarting;
        viewPanel.ManipulationDelta += ViewPanel_ManipulationDelta;
    }

    internal ImagePanel(ContextObject context, MetaProvider meta) : this()
    {
        ContextObject = context;
        Meta = meta;

        _ = meta.GetSize();

        ShowMeta();
        Theme = ContextObject.Theme;
        CanvasTheme = LoadCanvasTheme();
    }

    public bool ZoomWithControlKey
    {
        get => _zoomWithControlKey;
        set
        {
            _zoomWithControlKey = value;
            OnPropertyChanged();
        }
    }

    public bool ShowZoomLevelInfo
    {
        get => _showZoomLevelInfo;
        set
        {
            if (value == _showZoomLevelInfo) return;
            _showZoomLevelInfo = value;
            OnPropertyChanged();
        }
    }

    public Themes Theme
    {
        get => ContextObject?.Theme ?? Themes.Dark;
        set
        {
            ContextObject.Theme = value;
            OnPropertyChanged();
        }
    }

    private Themes _canvasTheme = Themes.Dark;
    public Themes CanvasTheme
    {
        get => _canvasTheme;
        set
        {
            _canvasTheme = value;
            OnPropertyChanged();
        }
    }

    public BitmapScalingMode RenderMode
    {
        get => _renderMode;
        set
        {
            _renderMode = value;
            OnPropertyChanged();
        }
    }

    public bool ZoomToFit
    {
        get => _zoomToFit;
        set
        {
            _zoomToFit = value;
            OnPropertyChanged();
        }
    }

    public Visibility CopyIconVisibility
    {
        get => _copyIconVisibility;
        set
        {
            _copyIconVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility SaveAsVisibility
    {
        get => _saveAsVisibility;
        set
        {
            _saveAsVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility ReverseColorVisibility
    {
        get => _reverseColorVisibility;
        set
        {
            _reverseColorVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility MetaIconVisibility
    {
        get => _metaIconVisibility;
        set
        {
            _metaIconVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility BackgroundVisibility
    {
        get => _backgroundVisibility;
        set
        {
            _backgroundVisibility = value;
            OnPropertyChanged();
        }
    }

    public double MinZoomFactor
    {
        get => _minZoomFactor;
        set
        {
            _minZoomFactor = value;
            OnPropertyChanged();
        }
    }

    public double MaxZoomFactor
    {
        get => _maxZoomFactor;
        set
        {
            _maxZoomFactor = value;
            OnPropertyChanged();
        }
    }

    public double ZoomToFitFactor
    {
        get => _zoomToFitFactor;
        private set
        {
            _zoomToFitFactor = value;
            OnPropertyChanged();
        }
    }

    public double ZoomFactor
    {
        get => _zoomFactor;
        private set
        {
            _zoomFactor = value;
            OnPropertyChanged();

            if (_isZoomFactorFirstSet)
            {
                _isZoomFactorFirstSet = false;
                return;
            }

            if (ShowZoomLevelInfo && !_suppressZoomOsd)
                ((Storyboard)zoomLevelInfo.FindResource("StoryboardShowZoomLevelInfo")).Begin();
        }
    }

    public Uri ImageUriSource
    {
        get => _imageSource;
        set
        {
            _imageSource = value;

            // Read the header only (no pixel decoding), so the fit factor can be based on
            // the real size even while a low resolution thumbnail is still on screen.
            _targetSize = TryReadDipSize(value);

            ApplyNaturalSize();

            OnPropertyChanged();
        }
    }

    public BitmapSource Source
    {
        get => _source;
        set
        {
            _source = value;
            OnPropertyChanged();

            if (ImageUriSource == null)
                viewPanelImage.Source = _source;
        }
    }

    public ContextObject ContextObject
    {
        get => _contextObject;
        set
        {
            if (_contextObject != null)
            {
                _contextObject.PropertyChanged -= ContextObject_PropertyChanged;
                _contextObject.CommandRequested -= ContextObject_CommandRequested;
            }

            _contextObject = value;

            if (_contextObject != null)
            {
                _contextObject.PropertyChanged += ContextObject_PropertyChanged;
                _contextObject.CommandRequested += ContextObject_CommandRequested;
            }

            OnPropertyChanged();
        }
    }

    public MetaProvider Meta
    {
        get => _meta;
        set
        {
            if (Equals(value, _meta)) return;
            _meta = value;
            OnPropertyChanged();
        }
    }

    public void Dispose()
    {
        _thumbnailCts?.Cancel();
        _thumbnailCts?.Dispose();
        _thumbnailCts = null;

        if (_contextObject != null)
        {
            _contextObject.PropertyChanged -= ContextObject_PropertyChanged;
            _contextObject.CommandRequested -= ContextObject_CommandRequested;
        }

        viewPanelImage?.Dispose();
        viewPanelImage = null;
    }

    public event PropertyChangedEventHandler PropertyChanged;

    private void OnCopyOnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_source is not null)
            {
                ClipboardEx.SetClipboardImage(_source);
                return;
            }

            if (viewPanelImage.Source is BitmapSource bitmapSource)
            {
                ClipboardEx.SetClipboardImage(bitmapSource);
                return;
            }
        }
        catch
        {
            ///
        }
    }

    private void OnSaveAsOnClick(object sender, RoutedEventArgs e)
    {
        if (_source == null)
        {
            return;
        }

        var dialog = new SaveFileDialog()
        {
            Filter = "PNG Image|*.png",
            DefaultExt = ".png",
            FileName = Path.GetFileNameWithoutExtension(ContextObject.Title)
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                if (File.Exists(dialog.FileName))
                {
                    File.Delete(dialog.FileName);
                }

                PngBitmapEncoder encoder = new();
                encoder.Frames.Add(BitmapFrame.Create(_source));
                using FileStream stream = new(dialog.FileName, FileMode.Create, FileAccess.Write);
                encoder.Save(stream);
            }
            catch
            {
                ///
            }
        }
    }

    private void OnReverseColorOnClick(object sender, RoutedEventArgs e)
    {
        if (_source == null)
        {
            return;
        }

        Source = _source.InvertColors();
    }

    private void OnBackgroundColourOnClick(object sender, RoutedEventArgs e)
    {
        CanvasTheme = CanvasTheme == Themes.Dark ? Themes.Light : Themes.Dark;

        SettingHelper.Set(SettingHelper.KeyLastCanvasTheme, (int)CanvasTheme, "QuickLook.Plugin.ImageViewer");
    }

    private static Themes LoadCanvasTheme()
    {
        const string domain = "QuickLook.Plugin.ImageViewer";
        var stored = SettingHelper.Get(SettingHelper.KeyLastCanvasTheme, -1, domain);
        if (stored == (int)Themes.Dark || stored == (int)Themes.Light)
            return (Themes)stored;

        var legacy = SettingHelper.Get("LastTheme", (int)Themes.Dark, domain);
        var canvas = legacy == (int)Themes.Light ? Themes.Light : Themes.Dark;
        SettingHelper.Set(SettingHelper.KeyLastCanvasTheme, (int)canvas, domain);
        return canvas;
    }

    private void ShowMeta()
    {
        textMeta.Inlines.Clear();
        Meta.GetExif().Values.ForEach(m =>
        {
            if (string.IsNullOrWhiteSpace(m.Item1) || string.IsNullOrWhiteSpace(m.Item2))
                return;

            textMeta.Inlines.Add(new Run(m.Item1) { FontWeight = FontWeights.SemiBold });
            textMeta.Inlines.Add(": ");
            textMeta.Inlines.Add(m.Item2);
            textMeta.Inlines.Add("\r\n");
        });
        textMeta.Inlines.Remove(textMeta.Inlines.LastInline);
        if (!textMeta.Inlines.Any())
            MetaIconVisibility = Visibility.Collapsed;
    }

    public event EventHandler<int> ImageScrolled;

    public event EventHandler ZoomChanged;

    private void ImagePanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateOverlayButtons();
        UpdateScrollBarVisibility();

        UpdateZoomToFitFactor();

        if (ContextObject?.IsFullscreen == true)
        {
            FitInsideFullscreen();
            return;
        }

        if (ZoomToFit)
            DoZoomToFit();

        UpdateCursor();
    }

    private void ContextObject_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QuickLook.Common.Plugin.ContextObject.IsFullscreen))
            ApplyFullscreenChange();
    }

    private void ApplyFullscreenChange()
    {
        var isFullscreen = ContextObject?.IsFullscreen == true;

        if (isFullscreen == _wasFullscreen)
            return;

        _wasFullscreen = isFullscreen;
        UpdateOverlayButtons();
        UpdateScrollBarVisibility();

        // Leaving or entering fullscreen always ends in a fitted picture, small ones included.
        if (isFullscreen)
        {
            FitInsideFullscreen(true);
        }
        else
        {
            ZoomToFit = true;
            DoZoomToFit();
        }
    }

    private void FitInsideFullscreen(bool forceFit = false)
    {
        if (viewPanelImage?.Source == null)
            return;

        if (forceFit)
            ZoomToFit = true;

        // Leave a manually zoomed image alone until the fit is asked for again
        if (!ZoomToFit)
            return;

        UpdateZoomToFitFactor();

        // ACDSee style fit-to-window: fill the screen, small pictures included
        var factor = ZoomToFitFactor;
        if (Math.Abs(factor - ZoomFactor) < 0.001)
            return;

        ZoomFactor = Math.Max(MinZoomFactor, factor);
        viewPanelImage.LayoutTransform = new ScaleTransform(ZoomFactor, ZoomFactor);
        viewPanel.InvalidateMeasure();
        viewPanel.ScrollToHorizontalOffset(0);
        viewPanel.ScrollToVerticalOffset(0);

        UpdateCursor();
    }

    private void ViewPanel_ManipulationInertiaStarting(object sender, ManipulationInertiaStartingEventArgs e)
    {
        e.TranslationBehavior = new InertiaTranslationBehavior
        {
            InitialVelocity = e.InitialVelocities.LinearVelocity,
            DesiredDeceleration = 10d * 96d / (1000d * 1000d)
        };
    }

    private void ViewPanel_ManipulationStarting(object sender, ManipulationStartingEventArgs e)
    {
        e.ManipulationContainer = viewPanel;
        e.Mode = ManipulationModes.Scale | ManipulationModes.Translate;
    }

    private void ViewPanel_ManipulationDelta(object sender, ManipulationDeltaEventArgs e)
    {
        var delta = e.DeltaManipulation;

        var newZoom = ZoomFactor + ZoomFactor * (delta.Scale.X - 1);

        Zoom(newZoom);

        viewPanel.ScrollToHorizontalOffset(viewPanel.HorizontalOffset - delta.Translation.X);
        viewPanel.ScrollToVerticalOffset(viewPanel.VerticalOffset - delta.Translation.Y);

        e.Handled = true;
    }

    private void ViewPanel_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
            return;

        // The preview owns the middle button: fullscreen, or back to fit when the picture is panned
        e.Handled = true;

        if ((_zoomTool || _handTool) && CanPan)
        {
            FitToWindow();
            return;
        }

        ContextObject?.RequestToggleFullscreen();
    }

    private void ViewPanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // The second half of a double click is handled by ViewPanel_MouseDoubleClick
        if (e.ClickCount >= 2)
            return;

        // Magnifier: a click shows the picture at 100%, a click on a panned picture fits it again
        if (_zoomTool)
        {
            e.Handled = true;

            if (CanPan && !IsAtFit)
            {
                BeginPan(e);
                return;
            }

            if (IsAtFit)
                ZoomToActualSize(e.GetPosition(viewPanelImage), e.GetPosition(viewPanel));
            else
                FitToWindow();

            return;
        }

        // Panning is only meaningful with the hand tool, or when the image overflows the viewport
        if (!_handTool && !CanPan)
            return;

        BeginPan(e);
    }

    private void BeginPan(MouseButtonEventArgs e)
    {
        e.MouseDevice.Capture(viewPanel);

        _dragInitPos = e.GetPosition(viewPanel);
        var temp = _dragInitPos.Value; // Point is a type value
        temp.Offset(viewPanel.HorizontalOffset, viewPanel.VerticalOffset);
        _dragInitPos = temp;

        _panStart = e.GetPosition(viewPanel);
        _panMoved = false;
    }

    private void ViewPanel_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // The magnifier already toggles both states with a single click
        if (_zoomTool)
            return;

        // Double click: the picture at 100% (the clicked spot ends up in the middle of the
        // view), double click again back to fit. Deciding on "am I at 100%" instead of "am I
        // fitted" makes the toggle identical for pictures bigger than the window and for small
        // ones that were blown up to fit.
        if (Math.Abs(ZoomFactor - 1d) < 0.001d)
            FitToWindow();
        else
            ZoomToActualSize(e.GetPosition(viewPanelImage), null);
    }

    private void ViewPanel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragInitPos.HasValue)
            return;

        var wasClick = !_panMoved;

        _dragInitPos = null;
        _panMoved = false;
        e.MouseDevice.Capture(null);

        // In the magnifier a click without dragging inside the hand state fits the picture again
        if (_zoomTool && wasClick)
            FitToWindow();
    }

    private void ViewPanel_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragInitPos.HasValue)
            return;

        if (e.LeftButton == MouseButtonState.Released)
        {
            var wasClick = !_panMoved;

            e.MouseDevice.Capture(null);

            _dragInitPos = null;
            _panMoved = false;

            if (_zoomTool && wasClick)
                FitToWindow();

            return;
        }

        var current = e.GetPosition(viewPanel);

        if (!_panMoved &&
            (Math.Abs(current.X - _panStart.X) > 3d || Math.Abs(current.Y - _panStart.Y) > 3d))
            _panMoved = true;

        e.Handled = true;

        var delta = _dragInitPos.Value - current;

        viewPanel.ScrollToHorizontalOffset(delta.X);
        viewPanel.ScrollToVerticalOffset(delta.Y);
    }

    /// <summary>
    /// True when the picture is currently shown at its fit-to-window scale.
    /// </summary>
    private bool IsAtFit =>
        viewPanelImage?.Source != null &&
        (ZoomToFit || Math.Abs(ZoomFactor - ZoomToFitFactor) < 0.001d);

    private void FitToWindow()
    {
        if (viewPanelImage?.Source == null)
            return;

        if (ContextObject?.IsFullscreen == true)
        {
            FitInsideFullscreen(true);
        }
        else
        {
            ZoomToFit = true;
            DoZoomToFit();
        }

        if (viewPanel != null)
        {
            viewPanel.UpdateLayout();
            viewPanel.ScrollToHorizontalOffset(0);
            viewPanel.ScrollToVerticalOffset(0);
        }

        UpdateCursor();
    }

    /// <summary>
    /// ACDSee style 100% view. The clicked spot stays under the pointer when a viewport
    /// anchor is given; otherwise it ends up in the middle of the view.
    /// </summary>
    private void ZoomToActualSize(Point imagePoint, Point? viewportAnchor)
    {
        if (viewPanelImage?.Source == null)
            return;

        ZoomToFit = false;
        ZoomFactor = 1d;

        viewPanelImage.LayoutTransform = new ScaleTransform(1d, 1d);
        viewPanel.InvalidateMeasure();
        viewPanel.UpdateLayout();

        var anchor = viewportAnchor ??
                     new Point(viewPanel.ViewportWidth / 2d, viewPanel.ViewportHeight / 2d);

        viewPanel.ScrollToHorizontalOffset(imagePoint.X - anchor.X);
        viewPanel.ScrollToVerticalOffset(imagePoint.Y - anchor.Y);

        FireZoomChangedEvent();
        UpdateCursor();
    }

    private void ViewPanel_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;

        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

        // normal scroll when Control is not pressed, useful for PdfViewer
        if (ZoomWithControlKey && !control)
        {
            viewPanel.ScrollToVerticalOffset(viewPanel.VerticalOffset - e.Delta);
            ImageScrolled?.Invoke(this, e.Delta);
            return;
        }

        // ACDSee style: the wheel travels through the folder, Ctrl + wheel zooms
        if (!control)
        {
            ContextObject?.RequestCommand(e.Delta < 0 ? "next" : "prev");
            return;
        }

        // One zoom per rendered frame. Every zoom re-measures and re-arranges the scaled
        // picture, and a fast wheel used to queue those full layout passes faster than the
        // renderer could draw them, which is what made the wheel feel sticky.
        var step = e.Delta / 120d * 0.1;
        var from = _queuedZoomFactor ?? ZoomFactor;

        QueueZoom(from + from * step);
    }

    private double? _queuedZoomFactor;
    private bool _zoomUpdateQueued;

    /// <summary>
    /// Coalesces a burst of wheel notches into a single zoom per frame, so several notches
    /// arriving between two frames cost one layout pass instead of one each.
    /// </summary>
    private void QueueZoom(double factor)
    {
        _queuedZoomFactor = factor;

        if (_zoomUpdateQueued)
            return;

        _zoomUpdateQueued = true;

        Dispatcher.BeginInvoke(new Action(() =>
        {
            _zoomUpdateQueued = false;

            if (_queuedZoomFactor is not { } target)
                return;

            _queuedZoomFactor = null;
            Zoom(target);
        }), DispatcherPriority.Render);
    }

    public Size GetScrollSize()
    {
        return new Size(viewPanel.ScrollableWidth, viewPanel.ScrollableHeight);
    }

    public Point GetScrollPosition()
    {
        return new Point(viewPanel.HorizontalOffset, viewPanel.VerticalOffset);
    }

    public void SetScrollPosition(Point point)
    {
        viewPanel.ScrollToHorizontalOffset(point.X);
        viewPanel.ScrollToVerticalOffset(point.Y);
    }

    /// <summary>
    /// Keyboard zoom used by the + / - shortcuts: steps the zoom factor while keeping the
    /// picture readable instead of jumping straight to fit or 100%.
    /// </summary>
    private void ZoomStep(double factor)
    {
        if (!IsVisible || viewPanelImage?.Source == null)
            return;

        // Anchor on the pointer when it hovers the picture, otherwise keep the center steady.
        var pointerInside = viewPanel != null && viewPanel.IsMouseOver;

        Zoom(ZoomFactor * factor);

        if (!pointerInside && viewPanel != null)
        {
            var size = GetScrollSize();
            SetScrollPosition(new Point(size.Width / 2d, size.Height / 2d));
        }
    }

    public void DoZoomToFit()
    {
        UpdateZoomToFitFactor();


        Zoom(ZoomToFitFactor, false, true);
    }

    private void UpdateZoomToFitFactor()
    {
        if (viewPanelImage?.Source == null)
        {
            ZoomToFitFactor = 1d;
            return;
        }

        // Fit against the file's own size in DIPs. The bitmap that happens to be on screen
        // (a placeholder thumbnail, a resampled frame) can carry a different DPI, so its
        // Width must not decide the scale.
        var width = _targetSize.Width;
        var height = _targetSize.Height;

        if (width <= 0 || height <= 0)
        {
            width = viewPanelImage.Source.Width;
            height = viewPanelImage.Source.Height;
        }

        var factor = Math.Min(viewPanel.ActualWidth / width,
            viewPanel.ActualHeight / height);

        ZoomToFitFactor = factor;
    }

    /// <summary>
    ///     Reads the pixel size of an image file from its header only.
    /// </summary>
    private static Size TryReadDipSize(Uri uri)
    {
        if (uri == null || !uri.IsFile)
            return Size.Empty;

        try
        {
            var decoder = BitmapDecoder.Create(uri, BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None);

            if (decoder.Frames.Count == 0)
                return Size.Empty;

            var frame = decoder.Frames[0];
            // DIP size, not raw pixels: a 300 dpi scan must not be treated as a huge picture.
            return new Size(frame.Width, frame.Height);
        }
        catch
        {
            // Formats handled outside WIC (psd, svg, ...) simply keep the previous behaviour.
            return Size.Empty;
        }
    }

    public void ResetZoom()
    {
        ZoomToFitFactor = 1;
        Zoom(1d, true, ZoomToFit);
    }

    public void Zoom(double factor, bool suppressEvent = false, bool isToFit = false)
    {
        if (viewPanelImage?.Source == null)
            return;

        // pause when fit width
        if (ZoomFactor < ZoomToFitFactor && factor > ZoomToFitFactor
            || ZoomFactor > ZoomToFitFactor && factor < ZoomToFitFactor)
        {
            factor = ZoomToFitFactor;
            ZoomToFit = true;
        }
        // pause when 100%
        else if (ZoomFactor < 1 && factor > 1 || ZoomFactor > 1 && factor < 1)
        {
            factor = 1;
            ZoomToFit = false;
        }
        else
        {
            if (!isToFit)
                ZoomToFit = false;
        }

        factor = Math.Max(factor, MinZoomFactor);
        // Fitting may need to blow a small picture up far more than the manual zoom limit.
        factor = Math.Min(factor, isToFit ? Math.Max(16d, MaxZoomFactor) : MaxZoomFactor);

        ZoomFactor = factor;

        var position = ZoomToFit
            ? new Point(viewPanelImage.Source.Width / 2, viewPanelImage.Source.Height / 2)
            : Mouse.GetPosition(viewPanelImage);

        viewPanelImage.LayoutTransform = new ScaleTransform(factor, factor);

        viewPanel.InvalidateMeasure();

        // critical for calculating offset
        viewPanel.ScrollToHorizontalOffset(0);
        viewPanel.ScrollToVerticalOffset(0);
        UpdateLayout();

        var offset = viewPanelImage.TranslatePoint(position, viewPanel) - Mouse.GetPosition(viewPanel);
        viewPanel.ScrollToHorizontalOffset(offset.X);
        viewPanel.ScrollToVerticalOffset(offset.Y);

        if (!suppressEvent)
            FireZoomChangedEvent();

        UpdateCursor();
    }

    /// <summary>
    /// Full path of the image being shown; used by the thumbnail strip.
    /// </summary>
    /// <summary>
    /// ACDSee style in-place browsing: swaps the image without rebuilding the panel, so the
    /// window, the zoom state and the thumbnail strip never flash while paging.
    /// </summary>
    public void NavigateTo(string path, MetaProvider meta)
    {
        // The very first frame is loaded by the normal open path; a navigation that arrives
        // before the panel is on screen would fight with it.
        if (viewPanelImage == null || viewPanel == null || !IsLoaded)
            return;

        if (string.IsNullOrEmpty(path))
            return;

        FilePath = path;

        if (meta != null)
            Meta = meta;

        // Freeze the strip selection while the new image is being decoded.
        _suppressThumbnailSelection = true;
        thumbList.SelectedItem = null;
        _suppressThumbnailSelection = false;

        _wasFullscreen = ContextObject?.IsFullscreen == true;

        // A page turn must look like a clean swap, so no zoom badge in the middle of it.
        SuppressZoomOsdForAWhile();

        // Invalidate whatever the previous picture still had running, but leave the picture
        // itself on screen: clearing it first shows a black frame for as long as the next
        // file needs to decode, and that gap reads as flicker. ACDSee swaps without a gap,
        // and so do we - the new frame replaces the old one inside a single layout pass.
        _navigationToken++;
        viewPanelImage.CancelPendingLoads();

        if (NeedsAnimationPipeline(path))
        {
            // GIF / WebP and friends keep their own frame pipeline.
            _fitOnNextLoad = true;
            viewPanelImage.Source = null;
            ImageUriSource = ImageHelper.FilePathToFileUrl(path);
        }
        else
        {
            ShowNextFrame(path);
        }

        // Keep the strip alive: the folder did not change, only the current item moved.
        if (_thumbnails)
            SelectCurrentThumbnail();

        UpdateCursor();
        ShowMeta();
    }

    /// <summary>
    ///     Decodes the next file off the UI thread, then replaces picture and zoom transform
    ///     in one go. The previous picture stays visible until the new one is ready.
    /// </summary>
    private async void ShowNextFrame(string path)
    {
        var token = _navigationToken;

        // A neighbour that was decoded in the background makes the page turn instant: nothing
        // to wait for, the frame is already in memory.
        if (TryTakePrefetchedFrame(path) is { } ready)
        {
            PresentFrame(ready);
            SchedulePrefetch(path);
            return;
        }

        BitmapSource frame = null;

        try
        {
            frame = await Task.Run(() => DecodeFrame(path));
        }
        catch (Exception e)
        {
            ProcessHelper.WriteLog(e.ToString());
        }

        // A newer page turn already took over, or the file could not be decoded.
        if (token != _navigationToken || frame == null)
            return;

        PresentFrame(frame);
        SchedulePrefetch(path);
    }

    /// <summary>
    /// The fast path for "next / previous": both neighbours of the current picture are decoded
    /// ahead of time, so a page turn is a memory copy instead of a decode.
    /// </summary>
    private void SchedulePrefetch(string currentPath)
    {
        if (string.IsNullOrEmpty(currentPath))
            return;

        _prefetchCts?.Cancel();
        _prefetchCts = new CancellationTokenSource();

        var token = _prefetchCts.Token;

        Dispatcher.BeginInvoke(new Action(async () =>
        {
            try
            {
                // Let the picture that just appeared settle before adding disk work
                await Task.Delay(180, token);
                await Task.Run(() => PrefetchNeighbours(currentPath, token), token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                ProcessHelper.WriteLog(e.ToString());
            }
        }), DispatcherPriority.Background);
    }

    private void PrefetchNeighbours(string currentPath, CancellationToken token)
    {
        var folder = Path.GetDirectoryName(currentPath);

        if (folder == null || !File.Exists(currentPath))
            return;

        if (!string.Equals(folder, _siblingFolder, StringComparison.OrdinalIgnoreCase)
            || _siblingPaths == null
            || _siblingPaths.Count == 0)
        {
            _siblingPaths = ImageFolderHelper.GetSiblingImages(currentPath);
            _siblingFolder = folder;

            lock (PrefetchLock)
            {
                // Another folder means the old pages are useless
                PrefetchCache.Clear();
                PrefetchOrder.Clear();
            }
        }

        var list = _siblingPaths;

        if (list == null || list.Count == 0)
            return;

        var index = list.FindIndex(p => string.Equals(p, currentPath, StringComparison.OrdinalIgnoreCase));

        if (index < 0)
            return;

        // Next first: paging forward is what the wheel does most of the time
        foreach (var offset in new[] { 1, 2, -1 })
        {
            if (token.IsCancellationRequested)
                return;

            var target = index + offset;

            if (target < 0 || target >= list.Count)
                continue;

            var path = list[target];

            if (string.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase))
                continue;

            if (HasPrefetchedFrame(path))
                continue;

            // Animations keep their own pipeline, they do not benefit from this
            if (NeedsAnimationPipeline(path) || !File.Exists(path))
                continue;

            // Huge pictures would only eat memory
            var pixels = TryReadPixelCount(path);

            if (pixels <= 0 || pixels > PrefetchPixelLimit)
                continue;

            try
            {
                StorePrefetchedFrame(path, DecodeFrame(path));
            }
            catch (Exception e)
            {
                ProcessHelper.WriteLog(e.ToString());
            }
        }
    }

    private static long TryReadPixelCount(string path)
    {
        try
        {
            var decoder = BitmapDecoder.Create(new Uri(path, UriKind.Absolute),
                BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);

            if (decoder.Frames.Count == 0)
                return 0;

            var frame = decoder.Frames[0];

            return (long)frame.PixelWidth * frame.PixelHeight;
        }
        catch
        {
            return 0;
        }
    }

    private static BitmapSource TryTakePrefetchedFrame(string path)
    {
        if (string.IsNullOrEmpty(path))
            return null;

        PrefetchEntry entry;

        lock (PrefetchLock)
        {
            if (!PrefetchCache.TryGetValue(path, out entry))
                return null;

            PrefetchCache.Remove(path);
        }

        // The file may have been edited behind our back
        try
        {
            var info = new FileInfo(path);

            if (!info.Exists || info.LastWriteTimeUtc != entry.Stamp || info.Length != entry.Length)
                return null;
        }
        catch
        {
            return null;
        }

        return entry.Frame;
    }

    private static bool HasPrefetchedFrame(string path)
    {
        lock (PrefetchLock)
            return PrefetchCache.ContainsKey(path);
    }

    private static void StorePrefetchedFrame(string path, BitmapSource frame)
    {
        if (frame == null)
            return;

        if (!frame.IsFrozen)
            frame.Freeze();

        try
        {
            var info = new FileInfo(path);

            if (!info.Exists)
                return;

            var bytes = (long)frame.PixelWidth * frame.PixelHeight * 4;

            lock (PrefetchLock)
            {
                PrefetchCache[path] = new PrefetchEntry
                {
                    Stamp = info.LastWriteTimeUtc,
                    Length = info.Length,
                    Frame = frame,
                    Bytes = bytes,
                };

                PrefetchOrder.Enqueue(path);

                // Keep both the count and the memory footprint inside the budget
                while (PrefetchOrder.Count > 0)
                {
                    long total = 0;
                    var count = 0;

                    foreach (var value in PrefetchCache.Values)
                    {
                        total += value.Bytes;
                        count++;
                    }

                    if (count <= PrefetchCacheLimit && total <= PrefetchByteBudget)
                        break;

                    var oldest = PrefetchOrder.Dequeue();
                    PrefetchCache.Remove(oldest);
                }
            }
        }
        catch (Exception e)
        {
            ProcessHelper.WriteLog(e.ToString());
        }
    }

    /// <summary>
    ///     Puts a decoded frame on screen and fits it in the same UI operation, so the renderer
    ///     never sees the new bitmap with the old scale, and never an empty frame.
    /// </summary>
    private void PresentFrame(BitmapSource frame)
    {
        if (viewPanelImage == null || viewPanel == null)
            return;

        var factor = FitFactorFor(frame);

        _targetSize = new Size(frame.Width, frame.Height);
        ApplyNaturalSize();
        ZoomToFitFactor = factor;
        ZoomFactor = factor;
        _zoomToFit = true;

        viewPanelImage.LayoutTransform = new ScaleTransform(factor, factor);
        viewPanelImage.Source = frame;

        // A fitted picture is fully visible, so it sits at the top left of the viewport.
        viewPanel.ScrollToHorizontalOffset(0d);
        viewPanel.ScrollToVerticalOffset(0d);

        if (ContextObject != null)
            ContextObject.IsBusy = false;
    }

    /// <summary>
    ///     Lays the picture out at its own size in DIPs, so 100% zoom really is 100% and the
    ///     bitmap's own DPI metadata can no longer change how big the window needs to be.
    /// </summary>
    private void ApplyNaturalSize()
    {
        if (viewPanelImage == null)
            return;

        if (_targetSize.Width > 0 && _targetSize.Height > 0)
        {
            viewPanelImage.Width = _targetSize.Width;
            viewPanelImage.Height = _targetSize.Height;
        }
        else
        {
            viewPanelImage.Width = double.NaN;
            viewPanelImage.Height = double.NaN;
        }
    }
    private double FitFactorFor(BitmapSource frame)
    {
        var width = Math.Max(1d, viewPanel.ActualWidth);
        var height = Math.Max(1d, viewPanel.ActualHeight);

        // frame.Width/Height are DIPs (pixels scaled by the image's own DPI), which is what
        // WPF lays out with. Using PixelWidth here made high-dpi pictures show up small.
        var imageWidth = Math.Max(1d, frame.Width);
        var imageHeight = Math.Max(1d, frame.Height);

        var factor = Math.Min(width / imageWidth, height / imageHeight);

        return Math.Min(Math.Max(factor, MinZoomFactor), MaxZoomFactor);
    }

    private static BitmapSource DecodeFrame(string path)
    {
        var frame = new BitmapImage();

        frame.BeginInit();
        frame.UriSource = new Uri(path, UriKind.Absolute);
        frame.CacheOption = BitmapCacheOption.OnLoad;
        frame.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        frame.EndInit();
        frame.Freeze();

        return frame;
    }

    /// <summary>
    ///     Formats that carry several frames of their own and therefore need AnimatedImage
    ///     rather than a single decoded bitmap.
    /// </summary>
    private static bool NeedsAnimationPipeline(string path)
    {
        var extension = Path.GetExtension(path)?.ToLowerInvariant();

        return extension is ".gif" or ".webp" or ".apng";
    }

    private void SuppressZoomOsdForAWhile()
    {
        _suppressZoomOsd = true;

        _zoomOsdReleaseTimer?.Stop();
        _zoomOsdReleaseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _zoomOsdReleaseTimer.Tick += (_, _) =>
        {
            if (_zoomOsdReleaseTimer != null)
                _zoomOsdReleaseTimer.Stop();

            _zoomOsdReleaseTimer = null;
            _suppressZoomOsd = false;
        };
        _zoomOsdReleaseTimer.Start();
    }
    public string FilePath { get; set; }

    /// <summary>
    /// ACDSee style hand tool: left drag pans the image, Ctrl + wheel still zooms.
    /// </summary>
    public bool HandTool
    {
        get => _handTool;
        private set
        {
            _handTool = value;
            _handToolEnabled = value;
            OnPropertyChanged();
            UpdateCursor();
        }
    }

    /// <summary>
    /// ACDSee style magnifier: a click switches between 100% and fit to window.
    /// </summary>
    public bool ZoomTool
    {
        get => _zoomTool;
        private set
        {
            _zoomTool = value;
            _zoomToolEnabled = value;
            OnPropertyChanged();
            UpdateCursor();
        }
    }

    /// <summary>
    /// The copy / meta / background buttons float over the picture. As soon as the window is
    /// maximized or fullscreen they stay invisible until the pointer enters their corner.
    /// </summary>
    private void UpdateOverlayButtons()
    {
        if (overlayButtonsHost == null)
            return;

        var maximized = Window.GetWindow(this)?.WindowState == WindowState.Maximized;
        var compact = maximized || ContextObject?.IsFullscreen == true;

        overlayButtonsHost.Opacity = compact && !overlayButtonsHost.IsMouseOver ? 0d : 1d;
    }

    private bool CanPan =>
        viewPanel != null && (viewPanel.ScrollableWidth > 0.5 || viewPanel.ScrollableHeight > 0.5);

    private void UpdateCursor()
    {
        if (viewPanel == null)
            return;

        if (_zoomTool)
        {
            // Magnifier while the picture fits, hand as soon as it overflows the viewport
            viewPanel.Cursor = CanPan ? ToolCursors.Hand : ToolCursors.Magnifier;
            return;
        }

        viewPanel.Cursor = _handTool || CanPan ? ToolCursors.Hand : Cursors.Arrow;
    }

    /// <summary>
    /// The picture is panned with the hand tool (or dragged straight away once it overflows),
    /// so scrollbars are never drawn: they only cover the edges of the picture. "Hidden" keeps
    /// scrolling itself working, it merely stops the bars from being rendered.
    /// </summary>
    private void UpdateScrollBarVisibility()
    {
        if (viewPanel == null)
            return;

        viewPanel.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
        viewPanel.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
    }

    private void ImagePanel_Loaded(object sender, RoutedEventArgs e)
    {
        _handTool = _handToolEnabled;
        _zoomTool = _zoomToolEnabled;
        UpdateCursor();
        UpdateOverlayButtons();
        UpdateScrollBarVisibility();

        // Remember where we start, so leaving fullscreen is detected even for a
        // panel that was created while the window was already fullscreen.
        _wasFullscreen = ContextObject?.IsFullscreen == true;

        // Restore the strip for the new panel: it stays open while browsing with the arrow keys.
        // Deferred on purpose - a cold open must show the picture before the folder listing and
        // the thumbnail decodes start, otherwise the whole window appears frozen for a moment.
        Dispatcher.BeginInvoke(new Action(ApplyThumbnailState), DispatcherPriority.Background);

        // Maximising the window must refit as well, tiny pictures included.
        var hostWindow = Window.GetWindow(this);

        if (hostWindow != null)
        {
            hostWindow.StateChanged += ImagePanel_HostWindowStateChanged;
            Unloaded += (_, _) => hostWindow.StateChanged -= ImagePanel_HostWindowStateChanged;
            Unloaded += (_, _) => _thumbnailCts?.Cancel();
        }

    }

    private void ImagePanel_HostWindowStateChanged(object sender, EventArgs e)
    {
        UpdateOverlayButtons();
        UpdateScrollBarVisibility();

        if (sender is not Window window || window.WindowState != WindowState.Maximized)
            return;

        ZoomToFit = true;
        DoZoomToFit();
    }
    private void ContextObject_CommandRequested(object sender, string command)
    {
        switch (command)
        {
            case "hand":
                HandTool = !HandTool;
                ShowOsd(HandTool ? "抓手工具 · 按住左键拖动画面" : "抓手工具已关闭");
                break;

            case "thumbnails":
                ToggleThumbnails();
                break;

            // Magnifier tool (Z): click the picture to switch between 100% and fit
            case "zoomtool":
                ZoomTool = !ZoomTool;
                ShowOsd(ZoomTool
                    ? "放大镜工具 · 单击画面切换 100% / 适应窗口"
                    : "放大镜工具已关闭");
                break;

            // Keyboard zoom: + / - (and the numpad keys)
            case "zoomin":
                ZoomStep(1.25d);
                break;

            case "zoomout":
                ZoomStep(0.8d);
                break;

            // Caption bar rotate buttons: images are rotated and saved, videos are not
            case "rotateleft":
                RotateImage(false);
                break;

            case "rotateright":
                RotateImage(true);
                break;
        }
    }

    private void ToggleThumbnails()
    {
        // Several panel instances can be alive (hidden ones used for measuring), and the
        // command is broadcast to all of them: only the panel on screen may react.
        if (!IsVisible)
            return;

        SetThumbnailsVisible(!_thumbnails);
        ShowOsd(_thumbnails ? "缩略图已展开 · T 收起" : "缩略图已收起");

    }

    private void SetThumbnailsVisible(bool visible)
    {
        _thumbnails = visible;
        _thumbnailsEnabled = visible;

        SettingHelper.Set("ShowFilmstrip", visible, "QuickLook.Plugin.ImageViewer");

        thumbnailBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

        if (ContextObject != null)
            ContextObject.FilmstripVisible = visible;

        if (!visible)
        {
            // Closing the strip gives the height back: keep the fit state, just redo the fit
            RefitAfterFilmstripChange();
            return;
        }

        EnsureThumbnails();
        SelectCurrentThumbnail();
        UpdateThumbScrollBar();

        // The strip now sits below the picture instead of on top of it, so the picture area just
        // got shorter: refit so nothing is cropped behind the strip.
        RefitAfterFilmstripChange();
    }

    private void HideThumbnails()
    {
        var wasOpen = _thumbnails;

        _thumbnails = false;
        thumbnailBar.Visibility = Visibility.Collapsed;

        // Nothing on screen needs the remaining decodes: release the disk for the picture itself
        _thumbnailCts?.Cancel();

        if (ContextObject != null)
            ContextObject.FilmstripVisible = false;

        // Closing the strip gives the picture its full height back
        if (wasOpen)
            RefitAfterFilmstripChange();
    }

    /// <summary>
    /// Refitting reads the viewport size. Right after the strip is shown or hidden the panel still
    /// reports its old height, so the first pass is only a fallback: the real one runs as soon as
    /// the viewport itself reports the new size, and again once layout has settled.
    /// </summary>
    private void RefitAfterFilmstripChange()
    {
        _refitPending = true;

        ForceRefit();

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_refitPending)
                return;

            _refitPending = false;
            ForceRefit();
        }), DispatcherPriority.Loaded);
    }

    private void ViewPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // The viewport knows its new height before anything queued at Loaded priority runs, and it
        // is the only number the fit factor cares about.
        if (!_refitPending)
            return;

        _refitPending = false;
        ForceRefit();
    }

    private void ForceRefit()
    {
        UpdateZoomToFitFactor();

        if (ContextObject?.IsFullscreen == true)
        {
            FitInsideFullscreen();
            return;
        }

        if (ZoomToFit)
            DoZoomToFit();
    }

    private void ApplyThumbnailState()
    {
        if (_thumbnailsEnabled)
            SetThumbnailsVisible(true);
        else
            HideThumbnails();
    }

    private const int ThumbnailDecodeParallelism = 4;
    private const int ThumbnailCacheLimit = 1200;

    /// <summary>
    /// Decoded thumbnails keyed by path. Every preview window is a fresh plugin instance, so
    /// without this the same folder is decoded again from scratch each time the user presses
    /// space; the stamp and the size keep stale entries from being reused after an edit.
    /// </summary>
    private static readonly Dictionary<string, (DateTime Stamp, long Length, BitmapSource Image)> ThumbnailCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly object ThumbnailCacheLock = new();

    private static bool TryGetCachedThumbnail(string path, out BitmapSource thumbnail)
    {
        thumbnail = null;

        FileInfo info;

        try
        {
            info = new FileInfo(path);

            if (!info.Exists)
                return false;
        }
        catch
        {
            return false;
        }

        lock (ThumbnailCacheLock)
        {
            if (!ThumbnailCache.TryGetValue(path, out var cached))
                return false;

            if (cached.Stamp != info.LastWriteTimeUtc || cached.Length != info.Length)
            {
                ThumbnailCache.Remove(path);
                return false;
            }

            thumbnail = cached.Image;
            return true;
        }
    }

    private static BitmapSource CreateThumbnailCached(string path)
    {
        if (TryGetCachedThumbnail(path, out var cached))
            return cached;

        var thumbnail = ThumbnailItem.CreateThumbnail(path);

        try
        {
            var info = new FileInfo(path);

            if (!info.Exists)
                return thumbnail;

            lock (ThumbnailCacheLock)
            {
                // A plain reset is enough: a folder is browsed in passes, not in one huge sweep
                if (ThumbnailCache.Count >= ThumbnailCacheLimit)
                    ThumbnailCache.Clear();

                ThumbnailCache[path] = (info.LastWriteTimeUtc, info.Length, thumbnail);
            }
        }
        catch
        {
            // Caching is an optimisation only
        }

        return thumbnail;
    }

    private bool _thumbnailListBuilding;

    private async void EnsureThumbnails()
    {
        if (_thumbnailItems.Count > 0 || _thumbnailListBuilding || string.IsNullOrEmpty(FilePath))
            return;

        var path = FilePath;

        _thumbnailListBuilding = true;

        try
        {
            // Listing a folder can stall on network shares or huge folders, so it runs off the
            // UI thread; the strip is already on screen and simply fills in a moment later.
            var paths = await Task.Run(() => ImageFolderHelper.GetSiblingImages(path));

            // The user already moved on: the next navigation rebuilds the strip from scratch
            if (!string.Equals(path, FilePath, StringComparison.OrdinalIgnoreCase))
                return;

            foreach (var sibling in paths)
                _thumbnailItems.Add(new ThumbnailItem(sibling));

            SelectCurrentThumbnail();
            UpdateThumbScrollBar();

            LoadThumbnailsAsync();
        }
        catch (Exception e)
        {
            ProcessHelper.WriteLog(e.ToString());
        }
        finally
        {
            _thumbnailListBuilding = false;
        }
    }

    private async void LoadThumbnailsAsync()
    {
        _thumbnailCts?.Cancel();
        _thumbnailCts?.Dispose();
        _thumbnailCts = new CancellationTokenSource();

        var token = _thumbnailCts.Token;

        // Fill the strip outward from the picture on screen, so the slots the user is looking at
        // come first instead of waiting behind the whole folder
        var anchor = IndexOfCurrentThumbnail();

        var ordered = _thumbnailItems
            .Select((item, index) => (item, distance: Math.Abs(index - anchor)))
            .OrderBy(pair => pair.distance)
            .Select(pair => pair.item)
            .ToList();

        // Anything already decoded in an earlier window is applied straight away
        var pending = new List<ThumbnailItem>(ordered.Count);

        foreach (var item in ordered)
        {
            if (token.IsCancellationRequested)
                return;

            if (TryGetCachedThumbnail(item.Path, out var cached))
                item.Thumbnail = cached;
            else
                pending.Add(item);
        }

        if (pending.Count == 0)
            return;

        // A few files at a time: a single stream leaves the strip blank for seconds, while
        // hundreds of parallel decodes would just fight over the disk
        using var gate = new SemaphoreSlim(ThumbnailDecodeParallelism);

        var jobs = pending.Select(async item =>
        {
            try
            {
                await gate.WaitAsync(token).ConfigureAwait(false);

                var thumb = await Task.Run(() => CreateThumbnailCached(item.Path), token)
                    .ConfigureAwait(false);

                if (token.IsCancellationRequested)
                    return;

                await Dispatcher.InvokeAsync(() =>
                {
                    if (!token.IsCancellationRequested)
                        item.Thumbnail = thumb;
                });
            }
            catch (OperationCanceledException)
            {
                // The strip was closed or the folder changed
            }
            catch (Exception)
            {
                // Unsupported or broken file: keep the empty slot instead of failing the strip
            }
            finally
            {
                try
                {
                    gate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Shutting down
                }
            }
        }).ToList();

        await Task.WhenAll(jobs);
    }

    private int IndexOfCurrentThumbnail()
    {
        for (var i = 0; i < _thumbnailItems.Count; i++)
        {
            if (string.Equals(_thumbnailItems[i].Path, FilePath, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return 0;
    }

    private void SelectCurrentThumbnail()
    {
        if (_thumbnailItems.Count == 0)
            return;

        var current = _thumbnailItems.FirstOrDefault(item =>
            string.Equals(item.Path, FilePath, StringComparison.OrdinalIgnoreCase));

        if (current == null)
            return;

        _suppressThumbnailSelection = true;
        thumbList.SelectedItem = current;
        _suppressThumbnailSelection = false;

        thumbList.ScrollIntoView(current);
    }

    private const double MinThumbScrollWidth = 110;

    private ScrollViewer _thumbScrollViewer;
    private bool _thumbScrollDragging;
    private double _thumbScrollGrabX;
    private double _thumbScrollGrabOffset;

    private ScrollViewer ThumbScrollViewer
    {
        get
        {
            if (_thumbScrollViewer == null)
                _thumbScrollViewer = FindScrollViewer(thumbList);

            return _thumbScrollViewer;
        }
    }

    private static ScrollViewer FindScrollViewer(DependencyObject root)
    {
        if (root == null)
            return null;

        var count = VisualTreeHelper.GetChildrenCount(root);

        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);

            if (child is ScrollViewer viewer)
                return viewer;

            var nested = FindScrollViewer(child);

            if (nested != null)
                return nested;
        }

        return null;
    }

    private void ThumbList_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        UpdateThumbScrollBar();
    }

    private void ThumbScrollTrack_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateThumbScrollBar();
    }

    /// <summary>
    /// The stock ScrollBar shrinks its thumb to a few pixels as soon as a folder holds a lot of
    /// files, which makes it nearly impossible to grab. This one keeps a comfortable minimum
    /// length while still showing which share of the folder is on screen.
    /// </summary>
    private void UpdateThumbScrollBar()
    {
        if (thumbScrollTrack == null || thumbScrollThumb == null)
            return;

        var viewer = ThumbScrollViewer;

        if (viewer == null || viewer.ScrollableWidth < 0.5 || viewer.ExtentWidth <= 0)
        {
            thumbScrollTrack.Visibility = Visibility.Collapsed;
            return;
        }

        thumbScrollTrack.Visibility = Visibility.Visible;

        var trackWidth = thumbScrollTrack.ActualWidth;

        if (trackWidth <= 0)
            return;

        var thumbWidth = Math.Min(trackWidth,
            Math.Max(MinThumbScrollWidth, trackWidth * viewer.ViewportWidth / viewer.ExtentWidth));

        var travel = Math.Max(0, trackWidth - thumbWidth);
        var share = viewer.ScrollableWidth <= 0 ? 0 : viewer.HorizontalOffset / viewer.ScrollableWidth;

        thumbScrollThumb.Width = thumbWidth;
        thumbScrollThumb.Margin = new Thickness(Math.Round(travel * share), 0, 0, 0);
    }

    private void ThumbScrollThumb_MouseEnter(object sender, MouseEventArgs e)
    {
        thumbScrollThumb.Background = _thumbScrollDragging
            ? new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF))
            : new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF));
    }

    private void ThumbScrollThumb_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_thumbScrollDragging)
            thumbScrollThumb.Background = new SolidColorBrush(Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF));
    }

    private void ThumbScrollThumb_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var viewer = ThumbScrollViewer;

        if (viewer == null)
            return;

        _thumbScrollDragging = true;
        _thumbScrollGrabX = e.GetPosition(thumbScrollTrack).X;
        _thumbScrollGrabOffset = viewer.HorizontalOffset;

        thumbScrollThumb.CaptureMouse();
        thumbScrollThumb.Background = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));

        e.Handled = true;
    }

    private void ThumbScrollThumb_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_thumbScrollDragging)
            return;

        var viewer = ThumbScrollViewer;

        if (viewer == null)
            return;

        var travel = thumbScrollTrack.ActualWidth - thumbScrollThumb.ActualWidth;

        if (travel <= 0)
            return;

        var delta = e.GetPosition(thumbScrollTrack).X - _thumbScrollGrabX;
        var offset = _thumbScrollGrabOffset + delta / travel * viewer.ScrollableWidth;

        viewer.ScrollToHorizontalOffset(Math.Min(Math.Max(offset, 0), viewer.ScrollableWidth));
    }

    private void ThumbScrollThumb_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        EndThumbScrollDrag();
        e.Handled = true;
    }

    private void ThumbScrollThumb_LostMouseCapture(object sender, MouseEventArgs e)
    {
        EndThumbScrollDrag();
    }

    private void EndThumbScrollDrag()
    {
        _thumbScrollDragging = false;

        if (thumbScrollThumb.IsMouseCaptured)
            thumbScrollThumb.ReleaseMouseCapture();

        thumbScrollThumb.Background = new SolidColorBrush(
            thumbScrollThumb.IsMouseOver
                ? Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)
                : Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF));
    }

    private void ThumbScrollTrack_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var viewer = ThumbScrollViewer;

        if (viewer == null || viewer.ScrollableWidth <= 0)
            return;

        var travel = thumbScrollTrack.ActualWidth - thumbScrollThumb.ActualWidth;

        if (travel <= 0)
            return;

        var x = e.GetPosition(thumbScrollTrack).X - thumbScrollThumb.ActualWidth / 2;
        var offset = x / travel * viewer.ScrollableWidth;

        viewer.ScrollToHorizontalOffset(Math.Min(Math.Max(offset, 0), viewer.ScrollableWidth));

        e.Handled = true;
    }

    private void ThumbList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressThumbnailSelection)
            return;

        if (thumbList.SelectedItem is not ThumbnailItem item)
            return;

        if (string.Equals(item.Path, FilePath, StringComparison.OrdinalIgnoreCase))
            return;

        var target = item.Path;
        // Never swap the plugin out from inside the ListBox event: the shell would unload
        // this very panel while it is still processing the click.
        Dispatcher.BeginInvoke(new Action(() => ContextObject?.RequestCommand("open:" + target)),
            System.Windows.Threading.DispatcherPriority.Background);
    }


    /// <summary>
    /// ACDSee style rotate: turn the picture 90 degrees and write the result straight back
    /// to the very same file, then show the new pixels without reloading the plugin.
    /// </summary>
    private async void RotateImage(bool clockwise)
    {
        // The command is broadcast to every live panel; only the visible one may rotate.
        if (!IsVisible)
            return;

        var path = FilePath;

        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return;

        if (!CanSaveRotation(path))
        {
            ShowOsd("该格式不支持直接保存旋转");
            return;
        }

        try
        {
            await Task.Run(() => SaveRotated(path, clockwise ? 90d : -90d));

            PresentFrame(DecodeFrame(path));

            if (ZoomToFit)
                DoZoomToFit();

            RefreshThumbnailAfterRotate(path);

            // The file on disk just changed: pick up the new modified time and dimensions
            Meta?.Refresh();
            ShowMeta();

            ShowOsd(clockwise ? "向右旋转 90° · 已保存" : "向左旋转 90° · 已保存");
        }
        catch (Exception e)
        {
            ShowOsd("旋转失败：" + e.Message);
        }
    }

    /// <summary>
    /// Formats we can re-encode losslessly enough to overwrite in place. Animated formats are
    /// deliberately excluded: the encoder would flatten them into a single frame.
    /// </summary>
    private static bool CanSaveRotation(string path)
    {
        var extension = Path.GetExtension(path)?.ToLowerInvariant();

        return extension is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".tif" or ".tiff";
    }

    private static void SaveRotated(string path, double angle)
    {
        var frame = new BitmapImage();

        frame.BeginInit();
        frame.UriSource = new Uri(path, UriKind.Absolute);
        frame.CacheOption = BitmapCacheOption.OnLoad;
        frame.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        frame.EndInit();
        frame.Freeze();

        var rotated = new TransformedBitmap(frame, new RotateTransform(angle));

        BitmapEncoder encoder = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 92 },
            ".bmp" => new BmpBitmapEncoder(),
            ".tif" or ".tiff" => new TiffBitmapEncoder(),
            _ => new PngBitmapEncoder()
        };

        encoder.Frames.Add(BitmapFrame.Create(rotated));

        // Write next to the original, then swap the files so a crash never leaves a broken image
        var temp = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty,
            Guid.NewGuid().ToString("N") + Path.GetExtension(path));

        using (var stream = File.Create(temp))
            encoder.Save(stream);

        if (File.Exists(path))
            File.Replace(temp, path, null);
        else
            File.Move(temp, path);
    }

    private void RefreshThumbnailAfterRotate(string path)
    {
        var item = _thumbnailItems?.FirstOrDefault(t =>
            string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase));

        if (item == null)
            return;

        try
        {
            lock (ThumbnailCacheLock)
                ThumbnailCache.Remove(path);

            item.Thumbnail = CreateThumbnailCached(path);
        }
        catch
        {
            // A stale thumbnail is harmless
        }
    }

    private void ShowOsd(string text)
    {
        if (osdBorder == null || string.IsNullOrEmpty(text))
            return;

        osdText.Text = text;

        var animation = new DoubleAnimationUsingKeyFrames();
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(1d, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.12))));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(1d, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.6))));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(0d, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.0))));

        osdBorder.BeginAnimation(OpacityProperty, animation);
    }
    private void FireZoomChangedEvent()
    {
        _lastZoomTime = DateTime.Now;

        Task.Delay(500).ContinueWith(t =>
        {
            if (DateTime.Now - _lastZoomTime < TimeSpan.FromSeconds(0.5))
                return;

            Debug.WriteLine($"FireZoomChangedEvent fired: {Thread.CurrentThread.ManagedThreadId}");
            Dispatcher.BeginInvoke(new Action(() => ZoomChanged?.Invoke(this, EventArgs.Empty)),
                DispatcherPriority.Background);
        });
    }

    [NotifyPropertyChangedInvocator]
    protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public void ScrollToTop()
    {
        viewPanel.ScrollToTop();
    }

    public void ScrollToBottom()
    {
        viewPanel.ScrollToBottom();
    }
}
