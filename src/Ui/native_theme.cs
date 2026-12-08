using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ResourceDashboard {
    public static class NativeWindowTheme {
        private sealed class AppliedTheme {
            public IntPtr Handle;
            public bool Dark;
        }
        private static readonly ConditionalWeakTable<object, AppliedTheme> Applied =
            new ConditionalWeakTable<object, AppliedTheme>();

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute,
            ref int value, int size);

        [DllImport("dwmapi.dll")]
        private static extern int DwmIsCompositionEnabled(out bool enabled);

        public static bool EnableRoundedFrame(IntPtr window) {
            bool composing;
            int round = 2; // DWMWCP_ROUND is supported on Windows 11.
            return DwmIsCompositionEnabled(out composing) == 0 && composing &&
                DwmSetWindowAttribute(window, 33, ref round, sizeof(int)) == 0;
        }

        public static void Apply(object window, IntPtr handle, bool dark) {
            if (handle == IntPtr.Zero) return;
            AppliedTheme previous;
            if (Applied.TryGetValue(window, out previous) &&
                previous.Handle == handle && previous.Dark == dark) return;
            int enabled = dark ? 1 : 0;
            int result = DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
            if (result != 0)
                result = DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
            if (result == 0) {
                Applied.Remove(window);
                Applied.Add(window, new AppliedTheme { Handle = handle, Dark = dark });
            }
        }
    }
}
