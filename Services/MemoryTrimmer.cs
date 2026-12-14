using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime;
using System.Threading;
using System.Threading.Tasks;

namespace RefScrn.Services
{
    public static class MemoryTrimmer
    {
        private static readonly object _sync = new object();
        private static CancellationTokenSource _cts;

        public static void ScheduleTrim(int delayMs = 600)
        {
            CancellationToken token;
            lock (_sync)
            {
                _cts?.Cancel();
                _cts?.Dispose();
                _cts = new CancellationTokenSource();
                token = _cts.Token;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delayMs, token);
                    if (token.IsCancellationRequested) return;

                    bool overlayOpen = false;
                    try
                    {
                        var app = System.Windows.Application.Current;
                        if (app?.Dispatcher != null && !app.Dispatcher.HasShutdownStarted)
                        {
                            overlayOpen = app.Dispatcher.Invoke(() =>
                                app.Windows.OfType<OverlayWindow>().Any());
                        }
                    }
                    catch
                    {
                        return;
                    }

                    if (overlayOpen || token.IsCancellationRequested) return;

                    GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                    GC.WaitForPendingFinalizers();
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

                    using var proc = Process.GetCurrentProcess();
                    NativeMethods.SetProcessWorkingSetSize(proc.Handle, new IntPtr(-1), new IntPtr(-1));
                }
                catch
                {
                }
            }, token);
        }
    }
}
