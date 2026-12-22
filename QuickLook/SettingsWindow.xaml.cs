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

using QuickLook.Common.Helpers;
using QuickLook.Helpers;
using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Wpf.Ui.Violeta.Controls;

namespace QuickLook;

/// <summary>
/// The ACDSee style settings panel the caption bar opens. Everything here is written straight
/// through to the same setting store the rest of the app reads, so a switch is never a guess.
/// </summary>
public partial class SettingsWindow : Window
{
    private const string ImageDomain = "QuickLook.Plugin.ImageViewer";
    private const string VideoDomain = "QuickLook.Plugin.VideoViewer";

    private bool _loading;

    public SettingsWindow()
    {
        InitializeComponent();

        LoadCurrentValues();
    }

    private void LoadCurrentValues()
    {
        _loading = true;

        try
        {
            try
            {
                toggleStartup.IsChecked = AutoStartupHelper.IsAutorun();
            }
            catch (Exception e)
            {
                Debug.WriteLine(e);
                toggleStartup.IsChecked = false;
            }

            toggleFilmstrip.IsChecked = SettingHelper.Get("ShowFilmstrip", false, ImageDomain);
            toggleTopmost.IsChecked = SettingHelper.Get("Topmost", false);
            toggleTaskbar.IsChecked = SettingHelper.Get("ShowInTaskbar", false);
            toggleCloseOnLostFocus.IsChecked = SettingHelper.Get("CloseOnLostFocus", false);
            toggleReload.IsChecked = SettingHelper.Get("ShowReload", false);
            toggleLoop.IsChecked = SettingHelper.Get("ShouldLoop", false, VideoDomain);
            toggleHardware.IsChecked = SettingHelper.Get("UseHardwareAcceleration", true, VideoDomain);

            textGpuInfo.Text = DescribeGpuRendering();
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>
    /// Reports what WPF actually got from the driver, so "is the GPU being used" is never a guess.
    /// </summary>
    private static string DescribeGpuRendering()
    {
        var tier = RenderCapability.Tier >> 16;

        var state = tier switch
        {
            0 => "软件渲染（系统没有给出可用的 GPU 加速级别）",
            1 => "部分硬件加速（Tier 1）",
            _ => "硬件加速（Tier 2，图片缩放和视频由 GPU 合成）",
        };

        return "GPU 渲染：" + state;
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not ToggleButton toggle || toggle.Tag is not string key)
            return;

        var on = toggle.IsChecked == true;

        try
        {
            switch (key)
            {
                case "startup":
                    if (on)
                        AutoStartupHelper.CreateAutorunShortcut();
                    else
                        AutoStartupHelper.RemoveAutorunShortcut();
                    break;

                case "filmstrip":
                    SettingHelper.Set("ShowFilmstrip", on, ImageDomain);
                    break;

                case "topmost":
                    SettingHelper.Set("Topmost", on);
                    break;

                case "taskbar":
                    SettingHelper.Set("ShowInTaskbar", on);
                    break;

                case "closeonlostfocus":
                    SettingHelper.Set("CloseOnLostFocus", on);
                    break;

                case "showreload":
                    SettingHelper.Set("ShowReload", on);
                    break;

                case "loop":
                    SettingHelper.Set("ShouldLoop", on, VideoDomain);
                    break;

                case "hardware":
                    SettingHelper.Set("UseHardwareAcceleration", on, VideoDomain);
                    break;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            Toast.Warning("设置没有保存成功：" + ex.Message);
            return;
        }

        ApplyToOpenViewers();
    }

    /// <summary>
    /// A few switches are visible right now: pushing them into the open preview windows makes the
    /// panel feel like it belongs to the viewer instead of a separate dialog.
    /// </summary>
    private static void ApplyToOpenViewers()
    {
        foreach (var viewer in Application.Current?.Windows.OfType<ViewerWindow>().ToArray() ?? [])
            viewer.ApplySettings();
    }

    private void Caption_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
            return;

        DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
