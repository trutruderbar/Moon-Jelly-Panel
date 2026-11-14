using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    sealed partial class MainForm
    {
        /// <summary>Track the panel's text fields independently from the embedded browser.</summary>
        void SetInputMode(bool on)
        {
            inputFocus.PanelText = on;
            ApplyInputMode(true);
        }

        void SetBrowserInputMode(bool on, object owner = null)
        {
            if (!on && owner != null && !ReferenceEquals(owner, browserTextOwner)) return;
            browserTextOwner = on ? owner : null;
            inputFocus.BrowserText = on;
            ApplyInputMode(true);
        }

        void SetBrowserKeyboardMode(bool on)
        {
            if (on && (yt == null || !yt.Visible || !yt.Enabled)) return;
            bool changed = inputFocus.BrowserKeyboard != on;
            inputFocus.BrowserKeyboard = on;
            ApplyInputMode(true);
            if (on && yt != null && yt.Visible && yt.Enabled && !yt.ContainsFocus) yt.Focus();
            if (changed) Log.Info("browser-keyboard: " + (on ? "on" : "off"));
            PostYtState();
        }

        void ReleaseBrowserInput()
        {
            bool keyboardChanged = inputFocus.BrowserKeyboard;
            inputFocus.ClearBrowser();
            browserTextOwner = null;
            ApplyInputMode(true);
            if (keyboardChanged) PostYtState();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            inputFocus.Clear();
            browserTextOwner = null;
            ApplyInputMode(false); // The user selected another window; never pull focus away from it.
            PostYtState();
        }

        void ApplyInputMode(bool restorePrevious)
        {
            bool on = inputFocus.Active;
            if (on == inputMode) return;
            inputMode = on;
            if (!noActivate) return;
            if (on)
            {
                prevForeground = Native.GetForegroundWindow();
                SetExStyle(false);
                Activate();
                Native.SetForegroundWindow(Handle);
            }
            else
            {
                SetExStyle(true);
                var p = prevForeground;
                prevForeground = IntPtr.Zero;
                if (restorePrevious && IsOwnWindow(Native.GetForegroundWindow()) && p != IntPtr.Zero && !IsOwnWindow(p) && Native.IsWindow(p)) Native.SetForegroundWindow(p);
            }
        }

        bool IsOwnWindow(IntPtr h)
        {
            int pid;
            Native.GetWindowThreadProcessId(h, out pid);
            return pid == Native.GetCurrentProcessId() || h == Handle;
        }

        /// <summary>Keystrokes must land in the app the user was working in, not in the panel.</summary>
        void FocusExternalForKeys()
        {
            var fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && !IsOwnWindow(fg)) return;
            if (lastExternal != IntPtr.Zero && Native.IsWindow(lastExternal))
            {
                ProcMonitor.Focus(lastExternal.ToInt64());
                System.Threading.Thread.Sleep(80);
            }
        }

        void ShowPanel()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            ApplyMode(mode, true);
            if (!noActivate) Activate();
        }

        void SetupTray()
        {
            tray = new NotifyIcon { Icon = Icon ?? SystemIcons.Application, Text = "Jelly Panel", Visible = true };
            var menu = new ContextMenuStrip();
            menu.Items.Add("顯示面板", null, (s, e) => ShowPanel());
            menu.Items.Add("切換全螢幕 / 視窗", null, (s, e) => ApplyMode(mode == "fullscreen" ? "window" : "fullscreen", true));
            menu.Items.Add("移到觸控螢幕", null, (s, e) => { if (touchScreen != null) MoveToScreen(touchScreen); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("結束", null, (s, e) => Close());
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowPanel(); };
        }
    }
}
