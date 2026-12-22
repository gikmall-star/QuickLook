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

using QuickLook.Common.Annotations;
using QuickLook.Common.Helpers;
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;

namespace QuickLook.Common.Plugin;

/// <summary>
/// A runtime object which allows interaction between this plugin and QuickLook.
/// </summary>
public class ContextObject : INotifyPropertyChanged
{
    private bool _canResize = true;
    private bool _fullWindowDragging;
    private bool _isBusy;
    private bool _isFullscreen;
    private string _title = string.Empty;
    private bool _titlebarAutoHide;
    private bool _filmstripVisible;
    private bool _titlebarBlurVisibility;
    private bool _titlebarColourVisibility = true;
    private bool _titlebarOverlap;
    private Themes _theme = Themes.None;
    private object _viewerContent;
    private string _colorProfileName = null;
    private bool _isBlocked;

    /// <summary>
    /// Get the instance of Viewer window.
    /// </summary>
    public object Source { get; set; }

    /// <summary>
    /// Get or set the title of Viewer window.
    /// </summary>
    public string Title
    {
        get => _title;
        set
        {
            _title = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Get or set the viewer content control.
    /// </summary>
    public object ViewerContent
    {
        get => _viewerContent;
        set
        {
            _viewerContent = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Show or hide the busy indicator icon.
    /// </summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            _isBusy = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Set the exact size you want.
    /// </summary>
    public Size PreferredSize { get; set; } = new Size { Width = 800, Height = 600 };

    /// <summary>
    /// Set whether user are allowed to resize the viewer window.
    /// </summary>
    public bool CanResize
    {
        get => _canResize;
        set
        {
            _canResize = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Set whether the full viewer window can be used for mouse dragging.
    /// </summary>
    public bool FullWindowDragging
    {
        get => _fullWindowDragging;
        set
        {
            _fullWindowDragging = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Set whether the viewer content is overlapped by the title bar
    /// </summary>
    /// <summary>
    /// Whether the viewer window is currently in fullscreen mode.
    /// </summary>
    public bool IsFullscreen
    {
        get => _isFullscreen;
        set
        {
            if (value == _isFullscreen) return;
            _isFullscreen = value;
            OnPropertyChanged();
        }
    }

    public bool TitlebarOverlap
    {
        get => _titlebarOverlap;
        set
        {
            _titlebarOverlap = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Set whether the title bar shows a blurred background
    /// </summary>
    public bool TitlebarBlurVisibility
    {
        get => _titlebarBlurVisibility;
        set
        {
            if (value == _titlebarBlurVisibility) return;
            _titlebarBlurVisibility = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Set whether the title bar shows a colour overlay
    /// </summary>
    public bool TitlebarColourVisibility
    {
        get => _titlebarColourVisibility;
        set
        {
            if (value == _titlebarColourVisibility) return;
            _titlebarColourVisibility = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Whether the image viewer is currently showing its thumbnail strip; the host
    /// uses it to light up the caption toggle.
    /// </summary>
    public bool FilmstripVisible
    {
        get => _filmstripVisible;
        set
        {
            if (value == _filmstripVisible) return;
            _filmstripVisible = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Should the titlebar hides itself after a short period of inactivity?
    /// </summary>
    public bool TitlebarAutoHide
    {
        get => _titlebarAutoHide;
        set
        {
            if (value == _titlebarAutoHide) return;
            _titlebarAutoHide = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Switch to dark theme?
    /// </summary>
    public Themes Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// The color profile of the monitor that will host the preview window
    /// </summary>
    public string ColorProfileName
    {
        get => _colorProfileName;
        set
        {
            _colorProfileName = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Get or set whether to block showing the preview window
    /// Display "blocked" in the preview window if true
    /// </summary>
    public bool IsBlocked
    {
        get => _isBlocked;
        set
        {
            _isBlocked = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Set the size of viewer window, scale or shrink to fit (to screen resolution).
    /// The window can take maximum (maxRatio*resolution) space.
    /// </summary>
    /// <param name="size">The desired size.</param>
    /// <param name="maxRatio">The maximum percent (over screen resolution) it can take.</param>
    public double SetPreferredSizeFit(Size size, double maxRatio)
    {
        if (maxRatio > 1)
            maxRatio = 1;

        var max = WindowHelper.GetCurrentDesktopSize();

        var widthRatio = max.Width * maxRatio / size.Width;
        var heightRatio = max.Height * maxRatio / size.Height;

        var ratio = Math.Min(widthRatio, heightRatio);
        if (ratio > 1) ratio = 1;

        PreferredSize = new Size { Width = size.Width * ratio, Height = size.Height * ratio };

        return ratio;
    }

    /// <summary>
    /// Raised when the host asks the viewer to run a command: "prev", "next",
    /// "hand", "thumbnails" or "open:<path>".
    /// </summary>
    public event EventHandler<string> CommandRequested;

    public void RequestCommand(string command)
    {
        if (string.IsNullOrEmpty(command))
            return;

        CommandRequested?.Invoke(this, command);
    }

    /// <summary>
    /// Raised when the viewer asks the host window to switch between fullscreen and
    /// the normal window, e.g. on a middle button click inside the preview.
    /// </summary>
    public event EventHandler ToggleFullscreenRequested;

    public void RequestToggleFullscreen()
    {
        ToggleFullscreenRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Asks the current viewer to switch to another file inside the same preview window,
    /// without tearing the plugin (and therefore the window content) down. Returns false
    /// when the plugin cannot do that and the host has to reload the preview instead.
    /// </summary>
    public Func<string, bool> NavigationHandler { get; set; }

    public bool RequestNavigation(string path)
    {
        if (string.IsNullOrEmpty(path) || NavigationHandler == null)
            return false;

        return NavigationHandler(path);
    }


    public void Reset()
    {
        Title = string.Empty;
        // set to False to prevent showing loading icon
        IsBusy = false;
        PreferredSize = new Size();
        CanResize = true;
        FullWindowDragging = false;
        IsFullscreen = false;

        Theme = Themes.None;
        TitlebarOverlap = false;
        TitlebarAutoHide = false;
        FilmstripVisible = false;
        TitlebarBlurVisibility = false;
        TitlebarColourVisibility = true;

        ViewerContent = null;

        ColorProfileName = null;
        IsBlocked = false;
    }

    [NotifyPropertyChangedInvocator]
    protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

