// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLook program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace QuickLook.Plugin.ImageViewer.Helpers;

/// <summary>
/// Enumerates the images of the folder that contains the previewed file.
/// Ordering matches Windows Explorer (natural, case-insensitive by file name).
/// </summary>
internal static class ImageFolderHelper
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string x, string y);

    private static readonly Comparison<string> ExplorerOrder = (a, b) =>
    {
        var result = StrCmpLogicalW(a ?? string.Empty, b ?? string.Empty);
        return result != 0 ? result : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".dib", ".gif", ".webp", ".ico", ".cur",
        ".tif", ".tiff", ".exr", ".heic", ".heif", ".avif", ".psd", ".psb", ".dds", ".tga", ".svg",
        ".jxl", ".jp2", ".j2k", ".hdr", ".raw", ".cr2", ".cr3", ".nef", ".arw", ".dng", ".orf",
        ".raf", ".rw2", ".pef", ".srw", ".x3f", ".3fr", ".erf", ".kdc", ".mos", ".mrw", ".nrw", ".sr2",
    };

    public static List<string> GetSiblingImages(string currentPath)
    {
        var result = new List<string>();

        if (string.IsNullOrEmpty(currentPath))
            return result;

        var folder = Path.GetDirectoryName(currentPath);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            return result;

        try
        {
            var names = Directory.EnumerateFiles(folder)
                .Where(f => ImageExtensions.Contains(Path.GetExtension(f) ?? string.Empty))
                .Select(Path.GetFileName)
                .ToList();

            names.Sort(ExplorerOrder);

            result.AddRange(names.Select(name => Path.Combine(folder, name)));
        }
        catch (Exception)
        {
            // Unreadable folder: leave the strip empty
        }

        return result;
    }
}
