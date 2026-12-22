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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace QuickLook.Helpers;

/// <summary>
/// Navigates between the files of the folder that contains the previewed file.
/// Ordering matches Windows Explorer (natural, case-insensitive by file name).
/// </summary>
internal static class FileNavigationHelper
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string x, string y);

    private static readonly Comparison<string> ExplorerOrder = (a, b) =>
    {
        var result = StrCmpLogicalW(a ?? string.Empty, b ?? string.Empty);
        return result != 0 ? result : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    };

    /// <summary>
    /// Returns the path of the previous (delta = -1) or next (delta = 1) previewable
    /// file in the same folder, wrapping around at both ends.
    /// </summary>
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".dib", ".gif", ".webp", ".ico", ".cur",
        ".tif", ".tiff", ".exr", ".heic", ".heif", ".avif", ".psd", ".psb", ".dds", ".tga", ".svg",
        ".jxl", ".jp2", ".j2k", ".hdr", ".raw", ".cr2", ".cr3", ".nef", ".arw", ".dng", ".orf",
        ".raf", ".rw2", ".pef", ".srw", ".x3f", ".3fr", ".erf", ".kdc", ".mos", ".mrw", ".nrw", ".sr2",
    };

    /// <summary>
    /// Files of the same kind as the current one: images browse other images,
    /// everything else stays within its own extension.
    /// </summary>
    private static HashSet<string> BuildAllowedExtensions(string currentExtension)
    {
        if (string.IsNullOrEmpty(currentExtension))
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase) { string.Empty };

        return ImageExtensions.Contains(currentExtension)
            ? ImageExtensions
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase) { currentExtension };
    }

    public static string GetSiblingPath(string currentPath, int delta)
    {
        if (string.IsNullOrEmpty(currentPath) || delta == 0)
            return null;

        var folder = Path.GetDirectoryName(currentPath);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            return null;

        var currentExtension = Path.GetExtension(currentPath) ?? string.Empty;
        var allowedExtensions = BuildAllowedExtensions(currentExtension);

        List<string> siblings;
        try
        {
            siblings = Directory.EnumerateFiles(folder)
                .Where(ExtensionFilterHelper.IsExtensionAllowed)
                .Where(f => allowedExtensions.Contains(Path.GetExtension(f) ?? string.Empty))
                .Select(Path.GetFileName)
                .ToList();
        }
        catch (Exception)
        {
            return null;
        }

        if (siblings.Count == 0)
            return null;

        siblings.Sort(ExplorerOrder);

        var currentName = Path.GetFileName(currentPath);
        var index = siblings.FindIndex(name => string.Equals(name, currentName, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            return null;

        var next = index + delta;
        if (next < 0)
            next = siblings.Count - 1;
        else if (next >= siblings.Count)
            next = 0;

        return Path.Combine(folder, siblings[next]);
    }
}

