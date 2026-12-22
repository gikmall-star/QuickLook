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

using ImageMagick;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Xml;

namespace QuickLook.Plugin.ImageViewer;

public partial class MetaProvider
{
    private readonly SortedDictionary<string, (string, string)> _cache = []; // [key, [label, value]]

    private readonly string _path;

    public MetaProvider(string path)
    {
        _path = path;

        GetExif();
    }

    public SortedDictionary<string, (string, string)> GetExif()
    {
        if (_cache.Count != 0)
            return _cache;

        var exif = NativeMethods.GetExif(_path);
        if (string.IsNullOrEmpty(exif))
            return _cache;

        var xml = new XmlDocument();
        xml.LoadXml(exif);
        var iter = xml.SelectNodes("/Exif/child::node()")?.GetEnumerator();
        while (iter != null && iter.MoveNext())
        {
            if (iter.Current is not XmlNode node)
                continue;

            var key = node.Name;
            var label = node.Attributes?["Label"]?.InnerText;
            var value = node.InnerText;

            _cache[key] = (TranslateLabel(label), TranslateValue(key, value));
        }

        AddCaptureTime();

        AddFileModifiedTime();

        return _cache;
    }

    /// <summary>
    /// The capture time is the one row users look for first, and the native reader only reports
    /// the legacy "Image timestamp" tag. Photos from most cameras carry DateTimeOriginal in the
    /// Exif sub-IFD instead, so it is read through WIC and the ISO-ish text is normalised.
    /// </summary>
    private void AddCaptureTime()
    {
        const string key = "Exif.Image.DateTimeOriginal";

        var capture = string.Empty;

        if (_cache.TryGetValue(key, out var existing))
            capture = existing.Item2 ?? string.Empty;

        if (string.IsNullOrWhiteSpace(capture))
            capture = ReadCaptureTimeFromWic(_path) ?? string.Empty;

        if (string.IsNullOrWhiteSpace(capture))
            return;

        _cache[key] = ("拍摄时间", NormaliseExifDate(capture));
    }

    private static string ReadCaptureTimeFromWic(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);

            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None);

            if (decoder.Frames.Count == 0 || decoder.Frames[0].Metadata is not BitmapMetadata meta)
                return null;

            // 36867 = DateTimeOriginal, 36868 = DateTimeDigitized, 306 = DateTime
            foreach (var query in new[]
                     {
                         "/app1/ifd/exif/{ushort=36867}",
                         "/app1/ifd/exif/{ushort=36868}",
                         "/app1/ifd/{ushort=306}"
                     })
            {
                try
                {
                    if (meta.GetQuery(query) is string value && !string.IsNullOrWhiteSpace(value))
                        return value;
                }
                catch
                {
                    // Not every container has these paths
                }
            }
        }
        catch
        {
            // Corrupt or unsupported file: simply no capture time
        }

        return null;
    }

    /// <summary>
    /// EXIF stores dates as "2023:04:10 13:39:08"; everything else in the app uses dashes.
    /// </summary>
    private static string NormaliseExifDate(string value)
    {
        var text = value.Trim();

        if (text.Length >= 10 && text[4] == ':' && text[7] == ':')
            text = text.Substring(0, 4) + "-" + text.Substring(5, 2) + "-" + text.Substring(8);

        return text;
    }

    /// <summary>
    /// "Modified" is not an EXIF tag at all, but the panel is the only place where the user
    /// can see when the file itself last changed, so it is listed with the rest.
    /// </summary>
    private void AddFileModifiedTime()
    {
        try
        {
            var modified = File.GetLastWriteTime(_path);

            if (modified == DateTime.MinValue || modified.Year < 1900)
                return;

            _cache["_.Modified"] = ("修改时间", modified.ToString("yyyy-MM-dd HH:mm:ss"));
        }
        catch
        {
            // Files we cannot stat simply do not get the entry
        }
    }

    private static string TranslateLabel(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return label;

        return LabelTranslation.TryGetValue(label.Trim(), out var translated) ? translated : label;
    }

    /// <summary>
    /// exiv2 reports every value in English. The enumerated fields read like a foreign label to
    /// Chinese users, so they are turned over as well; numbers and units are left alone.
    /// </summary>
    private static string TranslateValue(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return value;

        var text = value.Trim();

        switch (key)
        {
            case "Exif.Image.Orientation":
                return text switch
                {
                    "top, left" => "左上（正常）",
                    "top, right" => "右上（水平镜像）",
                    "bottom, right" => "右下（旋转 180°）",
                    "bottom, left" => "左下（垂直镜像）",
                    "left, top" => "左上（顺时针 90° 后镜像）",
                    "right, top" => "右上（顺时针 90°）",
                    "right, bottom" => "右下（逆时针 90° 后镜像）",
                    "left, bottom" => "左下（逆时针 90°）",
                    _ => text
                };

            case "Exif.Photo.ExposureProgram":
                return text switch
                {
                    "Not defined" => "未定义",
                    "Manual" => "手动",
                    "Normal program" or "Program" => "程序自动",
                    "Aperture priority" => "光圈优先",
                    "Shutter priority" => "快门优先",
                    "Creative program" => "创意模式",
                    "Action program" => "运动模式",
                    "Portrait mode" => "人像模式",
                    "Landscape mode" => "风景模式",
                    "Auto" => "自动",
                    _ => text
                };

            case "Exif.Photo.MeteringMode":
                return text switch
                {
                    "Unknown" => "未知",
                    "Average" => "平均测光",
                    "Center weighted average" => "中央重点平均测光",
                    "Spot" => "点测光",
                    "Multi-spot" => "多点测光",
                    "Multi-segment" => "评价测光",
                    "Partial" => "局部测光",
                    "Other" => "其他",
                    _ => text
                };
        }

        return text switch
        {
            "Auto" => "自动",
            "Manual" => "手动",
            "Unknown" => "未知",
            "Not defined" => "未定义",
            _ => text
        };
    }

    private static readonly Dictionary<string, string> LabelTranslation = new()
    {
        ["MIME Type"] = "MIME 类型",
        ["Image Width"] = "图像宽度",
        ["Image Height"] = "图像高度",
        ["Camera make"] = "相机制造商",
        ["Camera model"] = "相机型号",
        ["Lens model"] = "镜头型号",
        ["Image timestamp"] = "拍摄时间",
        ["Exposure time"] = "曝光时间",
        ["Aperture"] = "光圈",
        ["Exposure bias"] = "曝光补偿",
        ["Flash"] = "闪光灯",
        ["Flash bias"] = "闪光补偿",
        ["Focal length"] = "焦距",
        ["Focal length (35 mm eq.)"] = "等效焦距（35mm）",
        ["Subject distance"] = "拍摄距离",
        ["ISO speed"] = "ISO 感光度",
        ["Exposure mode"] = "曝光模式",
        ["Metering mode"] = "测光模式",
        ["Macro mode"] = "微距模式",
        ["Image quality"] = "图像质量",
        ["White balance"] = "白平衡",
        ["Orientation"] = "方向"
    };

    /// <summary>
    /// Drops the cached rows so the next read picks up changes on disk (a rotate rewrites the
    /// file, which changes its modified time and its pixel size).
    /// </summary>
    public void Refresh()
    {
        _cache.Clear();
    }

    public byte[] GetThumbnail()
    {
        return NativeMethods.GetThumbnail(_path) ?? [];
    }

    public Size GetSize()
    {
        _cache.TryGetValue("_.Size.Width", out var w_);
        _cache.TryGetValue("_.Size.Height", out var h_);

        if (int.TryParse(w_.Item2, out var w) && int.TryParse(h_.Item2, out var h))
            return new Size(w, h);

        if (IsDicomFile(_path))
        {
            var dicomSize = TryGetDicomSize(_path);
            if (!dicomSize.IsEmpty)
                return dicomSize;
        }

        if (IsGfieFile(_path))
        {
            var gfieSize = TryGetGfieSize(_path);
            if (!gfieSize.IsEmpty)
                return gfieSize;
        }

        // fallback
        try
        {
            using var mi = new MagickImage();
            mi.Ping(_path);
            w = (int)mi.Width;
            h = (int)mi.Height;
        }
        catch
        {
            // There are always formats that MagickImage does not support
            // TODO: Use MediaInfo to detect it?
            return Size.Empty;
        }

        return w + h == 0 ? new Size(800, 600) : new Size(w, h);
    }

    public Orientation GetOrientation()
    {
        return (Orientation)NativeMethods.GetOrientation(_path);
    }
}

file static class NativeMethods
{
    private static readonly bool Is64 = Environment.Is64BitProcess;

    public static string GetExif(string file)
    {
        try
        {
            var len = Is64 ? GetExif_64(file, null) : GetExif_32(file, null);
            if (len <= 0)
                return string.Empty;

            var sb = new StringBuilder(len + 1);
            var _ = Is64 ? GetExif_64(file, sb) : GetExif_32(file, sb);

            return sb.ToString();
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            return string.Empty;
        }
    }

    public static byte[] GetThumbnail(string file)
    {
        try
        {
            var len = Is64 ? GetThumbnail_64(file, null) : GetThumbnail_32(file, null);
            if (len <= 0)
                return null;

            var buffer = new byte[len];
            var _ = Is64 ? GetThumbnail_64(file, buffer) : GetThumbnail_32(file, buffer);

            return buffer;
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            return null;
        }
    }

    public static int GetOrientation(string file)
    {
        try
        {
            return Is64 ? GetOrientation_64(file) : GetOrientation_32(file);
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            return 0;
        }
    }

    [DllImport("exiv2-ql-32.dll", EntryPoint = "GetExif", CallingConvention = CallingConvention.Cdecl)]
    private static extern int GetExif_32([MarshalAs(UnmanagedType.LPWStr)] string file,
        [MarshalAs(UnmanagedType.LPStr)] StringBuilder sb);

    [DllImport("exiv2-ql-32.dll", EntryPoint = "GetThumbnail", CallingConvention = CallingConvention.Cdecl)]
    private static extern int GetThumbnail_32([MarshalAs(UnmanagedType.LPWStr)] string file,
        [MarshalAs(UnmanagedType.LPArray)] byte[] buffer);

    [DllImport("exiv2-ql-32.dll", EntryPoint = "GetOrientation", CallingConvention = CallingConvention.Cdecl)]
    private static extern int GetOrientation_32([MarshalAs(UnmanagedType.LPWStr)] string file);

    [DllImport("exiv2-ql-64.dll", EntryPoint = "GetExif", CallingConvention = CallingConvention.Cdecl)]
    private static extern int GetExif_64([MarshalAs(UnmanagedType.LPWStr)] string file,
        [MarshalAs(UnmanagedType.LPStr)] StringBuilder sb);

    [DllImport("exiv2-ql-64.dll", EntryPoint = "GetThumbnail", CallingConvention = CallingConvention.Cdecl)]
    private static extern int GetThumbnail_64([MarshalAs(UnmanagedType.LPWStr)] string file,
        [MarshalAs(UnmanagedType.LPArray)] byte[] buffer);

    [DllImport("exiv2-ql-64.dll", EntryPoint = "GetOrientation", CallingConvention = CallingConvention.Cdecl)]
    private static extern int GetOrientation_64([MarshalAs(UnmanagedType.LPWStr)] string file);
}

public enum Orientation
{
    Undefined = 0,
    TopLeft = 1,
    TopRight = 2,
    BottomRight = 3,
    BottomLeft = 4,
    LeftTop = 5,
    RightTop = 6,
    RightBottom = 7,
    LeftBottom = 8
}
