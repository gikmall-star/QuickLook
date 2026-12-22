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
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace QuickLook.Helpers;

/// <summary>
///     Keeps input methods (Chinese/Japanese IMEs in particular) out of QuickLook.
///     An active IME turns single-key shortcuts such as F, T and H into text composition,
///     and its candidate window steals the foreground, so the shortcuts never reach us.
/// </summary>
internal static class InputMethodGuard
{
    private const int IACE_DEFAULT = 0x0010;
    private const uint KLF_ACTIVATE = 0x0001;
    private const uint KLF_SETFORPROCESS = 0x0100;
    private const int WM_INPUTLANGCHANGEREQUEST = 0x0050;
    private const int WM_IME_SETCONTEXT = 0x0281;
    private const int WM_IME_NOTIFY = 0x0282;

    private static bool _processDisabled;

    /// <summary>
    ///     Disables the IME for every thread of this process. Must be called before the first
    ///     window of the process is created, so it is invoked from App's static constructor.
    /// </summary>
    public static void DisableForProcess()
    {
        if (_processDisabled)
            return;

        try
        {
            // -1: all threads in the current process.
            _processDisabled = ImmDisableIME(-1);

            // The thread still inherits the desktop's (IME based) keyboard layout, which is
            // what lights up the language indicator and re-opens the IME. Switching the
            // process to a plain keyboard layout keeps the IME out for good.
            UseNonImeLayout();
        }
        catch
        {
            // Best effort only.
        }
    }

    /// <summary>
    ///     Detaches the IME context from a window (and its children) and keeps it detached.
    /// </summary>
    public static void DisableForWindow(Window window)
    {
        if (window == null)
            return;

        try
        {
            if (PresentationSource.FromVisual(window) is not HwndSource source)
                return;

            // Detach the input context from the window and every child window. IACE_DEFAULT
            // makes new children inherit the (missing) context as well.
            ImmAssociateContextEx(source.Handle, IntPtr.Zero, IACE_DEFAULT);

            // Anything that tries to re-attach the IME later is dropped here: the IME UI
            // messages, and the per-window keyboard layout requests coming from the taskbar
            // or from Shift / Ctrl+Space.
            source.AddHook(WndProc);

            // WPF's managed input pipeline must ignore the IME as well.

            // Windows re-applies the desktop layout to every new window, so redo it here.
            UseNonImeLayout();

            InputMethod.SetIsInputMethodEnabled(window, false);
        }
        catch
        {
            // Best effort only.
        }
    }

    private static void UseNonImeLayout()
    {
        try
        {
            // Prefer en-US when the layout is installed...
            var target = LoadKeyboardLayout("00000409", KLF_ACTIVATE);

            // ...otherwise fall back to any installed layout that is not an IME.
            if (target == IntPtr.Zero || ImmIsIME(target))
            {
                var count = GetKeyboardLayoutList(0, null);
                if (count > 0)
                {
                    var layouts = new IntPtr[count];
                    GetKeyboardLayoutList(count, layouts);

                    foreach (var layout in layouts)
                    {
                        if (ImmIsIME(layout))
                            continue;

                        target = layout;
                        break;
                    }
                }
            }

            if (target != IntPtr.Zero && !ImmIsIME(target))
                ActivateKeyboardLayout(target, KLF_SETFORPROCESS);
        }
        catch
        {
            // Best effort only.
        }
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_IME_SETCONTEXT:
            case WM_IME_NOTIFY:
            case WM_INPUTLANGCHANGEREQUEST:
                handled = true;
                return IntPtr.Zero;
        }

        return IntPtr.Zero;
    }

    [DllImport("imm32.dll")]
    private static extern bool ImmDisableIME(int idThread);

    [DllImport("imm32.dll")]
    private static extern bool ImmAssociateContextEx(IntPtr hWnd, IntPtr hIMC, int dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr ActivateKeyboardLayout(IntPtr hkl, uint flags);

    [DllImport("user32.dll")]
    private static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[] lpList);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint flags);

    [DllImport("imm32.dll")]
    private static extern bool ImmIsIME(IntPtr hkl);
}