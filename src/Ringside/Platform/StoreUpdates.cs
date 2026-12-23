using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Ringside.Platform;

/// <summary>
/// Asks Windows whether Microsoft Store has a newer Ringside for this computer. Windows answers from
/// the Store itself, so a version still in review, or not offered here yet, is never announced.
/// Ringside is one cross-platform build without Windows projections, so the few calls it needs
/// (windows.services.store.h) are made through their interface slots.
/// </summary>
internal static unsafe class StoreUpdates
{
    // IUnknown and IInspectable take slots 0 to 5; each interface's own methods start at 6.
    const int GetDefault = 6;            // IStoreContextStatics
    const int GetUpdatesAsync = 23;      // IStoreContext.GetAppAndOptionalStorePackageUpdatesAsync
    const int AsyncStatus = 7, AsyncError = 8, AsyncCancel = 9; // IAsyncInfo
    const int AsyncResults = 8;          // IAsyncOperation<T>
    const int ViewSize = 7;              // IVectorView<T>

    static readonly Guid Statics = new("9c06ee5f-15c0-4e72-9330-d6191cebd19c");
    static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046");
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Whether the Store has an update. Its answer lists the installed package, not the new one,
    /// so there is no version number to show.
    /// </summary>
    internal static Task<bool> AskAsync() => Task.Run(Ask);

    static bool Ask()
    {
        int init = RoInitialize(1);
        if (init != unchecked((int)0x80010106)) Check(init); // that one: the thread is set up already
        IntPtr statics = 0, context = 0, operation = 0, info = 0, view = 0;
        try
        {
            const string name = "Windows.Services.Store.StoreContext";
            Check(WindowsCreateString(name, name.Length, out var text));
            try
            {
                var iid = Statics;
                Check(RoGetActivationFactory(text, &iid, out statics));
            }
            finally { WindowsDeleteString(text); }
            context = Get(statics, GetDefault);
            operation = Get(context, GetUpdatesAsync);
            var async = AsyncInfo;
            Check(Marshal.QueryInterface(operation, in async, out info));

            var waited = Stopwatch.StartNew();
            int status;
            while ((status = GetInt(info, AsyncStatus)) == 0)
            {
                if (waited.Elapsed > Patience)
                {
                    ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(info, AsyncCancel))(info);
                    throw new TimeoutException("Microsoft Store did not answer");
                }
                Thread.Sleep(100);
            }
            if (status != 1) // completed
            {
                int error = GetInt(info, AsyncError);
                throw new COMException("Microsoft Store check failed", error < 0 ? error : unchecked((int)0x80004005));
            }

            view = Get(operation, AsyncResults);
            return GetInt(view, ViewSize) > 0;
        }
        finally
        {
            foreach (var p in new[] { view, info, operation, context, statics })
                if (p != 0) Marshal.Release(p);
        }
    }

    static IntPtr Slot(IntPtr instance, int slot) => (*(IntPtr**)instance)[slot];

    static IntPtr Get(IntPtr instance, int slot)
    {
        IntPtr result = 0;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(instance, slot))(instance, &result));
        return result != 0 ? result : throw new InvalidOperationException("Windows returned nothing");
    }

    static int GetInt(IntPtr instance, int slot)
    {
        int result = 0;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(instance, slot))(instance, &result));
        return result;
    }

    static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    [DllImport("combase.dll", ExactSpelling = true)] static extern int RoInitialize(int type);
    [DllImport("combase.dll", ExactSpelling = true)] static extern int RoGetActivationFactory(IntPtr name, Guid* iid, out IntPtr factory);
    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string text, int length, out IntPtr handle);
    [DllImport("combase.dll", ExactSpelling = true)] static extern int WindowsDeleteString(IntPtr handle);
}
