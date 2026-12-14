using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using WpfInput = System.Windows.Input;

namespace RefScrn.Services
{
    public class GlobalHotkeyService : IDisposable
    {
        private HwndSource _source;
        private int _currentId = 9000;
        private Dictionary<int, Action> _hotkeys = new Dictionary<int, Action>();
        private Window _window;

        public int Register(Window window, WpfInput.ModifierKeys modifiers, WpfInput.Key key, Action onTrigger)
        {
            if (window == null) return -1;
            
            if (_source == null)
            {
                _window = window;
                var helper = new WindowInteropHelper(window);
                _source = HwndSource.FromHwnd(helper.Handle);
                _source.AddHook(HwndHook);
            }

            int id = _currentId++;
            _hotkeys[id] = onTrigger;

            var helperCurrent = new WindowInteropHelper(_window);
            int vKey = WpfInput.KeyInterop.VirtualKeyFromKey(key);
            int mod = 0;
            if ((modifiers & WpfInput.ModifierKeys.Alt) == WpfInput.ModifierKeys.Alt) mod |= NativeMethods.MOD_ALT;
            if ((modifiers & WpfInput.ModifierKeys.Control) == WpfInput.ModifierKeys.Control) mod |= NativeMethods.MOD_CONTROL;
            if ((modifiers & WpfInput.ModifierKeys.Shift) == WpfInput.ModifierKeys.Shift) mod |= NativeMethods.MOD_SHIFT;
            if ((modifiers & WpfInput.ModifierKeys.Windows) == WpfInput.ModifierKeys.Windows) mod |= NativeMethods.MOD_WIN;

            if (!NativeMethods.RegisterHotKey(helperCurrent.Handle, id, mod, vKey))
            {
                int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                string errorMessage = error == 1409 ? "快捷键被占用 (Error 1409)" : $"注册失败: {error}";
                throw new Exception(errorMessage);
            }
            else
            {
                LogService.Info($"Hotkey registered successfully (ID:{id}): {modifiers}+{key}");
            }
            return id;
        }

        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (_hotkeys.ContainsKey(id))
                {
                    Console.WriteLine($"Hotkey received for ID {id}!");
                    _hotkeys[id]?.Invoke();
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        public void UnregisterAll()
        {
            if (_source != null && _window != null)
            {
                var helper = new WindowInteropHelper(_window);
                foreach (var id in _hotkeys.Keys)
                {
                    NativeMethods.UnregisterHotKey(helper.Handle, id);
                }
                _hotkeys.Clear();
                _source.RemoveHook(HwndHook);
                _source = null;
                _window = null;
            }
        }

        public void Dispose()
        {
            UnregisterAll();
        }
    }
}
